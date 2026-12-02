using System.Runtime.CompilerServices;
using System.Text;
using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.DurableTask;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace Workshop;

public sealed class WorkshopAiProvider
{
    public string Name { get; }
    public string? Model { get; }

    public WorkshopAiProvider(string? provider, string? model = null)
    {
        Name = string.IsNullOrWhiteSpace(provider) ? "scripted" : provider.Trim().ToLowerInvariant();
        if (Name is not ("scripted" or "copilot"))
        {
            throw new ArgumentException(
                $"Unknown WORKSHOP_AI_PROVIDER '{provider}'. Choose 'scripted' or 'copilot'.", nameof(provider));
        }
        Model = string.IsNullOrWhiteSpace(model) ? null : model.Trim();
    }

    public static WorkshopAiProvider FromEnvironment() => new(
        Environment.GetEnvironmentVariable("WORKSHOP_AI_PROVIDER"),
        Environment.GetEnvironmentVariable("WORKSHOP_COPILOT_MODEL"));

    public void AddServices(IServiceCollection services)
    {
        if (Name == "copilot")
        {
            // Let the host create and asynchronously dispose the shared runtime client.
            services.AddSingleton<CopilotClient>(_ => new CopilotClient());
        }
    }

    public AIAgent CreateAgent(string role, string instructions, Func<IChatClient> scriptedClient,
        Action<string, int, string, string> recordCall, CopilotClient? copilotClient = null)
    {
        if (Name == "scripted")
        {
            return scriptedClient().AsAIAgent(instructions: instructions, name: role);
        }
        ArgumentNullException.ThrowIfNull(copilotClient);
        var config = new SessionConfig
        {
            Model = Model,
            SystemMessage = new SystemMessageConfig { Content = instructions },
            AvailableTools = [],
            // Drafting agents never need host tools or an interactive approval prompt.
#pragma warning disable GHCP001 // The pinned SDK's permission decision API is experimental.
            OnPermissionRequest = static (_, _) =>
                Task.FromResult(PermissionDecision.Reject("Workshop agents are drafting-only."))
#pragma warning restore GHCP001
        };
        return new EvidenceRecordingAgent(copilotClient.AsAIAgent(config, name: role), recordCall);
    }

    public void AddAgent(DurableAgentsOptions options, string role, string instructions,
        Func<IChatClient> scriptedClient, Action<string, int, string, string> recordCall)
    {
        options.AddAIAgentFactory(role,
            services => CreateAgent(role, instructions, scriptedClient, recordCall,
                Name == "copilot" ? services.GetRequiredService<CopilotClient>() : null),
            timeToLive: null,
            configureHistory: history =>
            {
                if (Name == "copilot")
                {
                    history.ReplayMode = DurableAgentHistoryReplayMode.CurrentRequestOnly;
                    history.ProviderKey = new("workshop.copilot.v1");
                }
            });
    }
}

public sealed class EvidenceRecordingAgent(
    AIAgent innerAgent, Action<string, int, string, string> recordCall) : DelegatingAIAgent(innerAgent)
{
    protected override async Task<AgentResponse> RunCoreAsync(IEnumerable<ChatMessage> messages,
        AgentSession? session, AgentRunOptions? options, CancellationToken cancellationToken)
    {
        var input = messages.ToArray();
        var response = await InnerAgent.RunAsync(input, session, options, cancellationToken);
        Record(input, response.Text);
        return response;
    }

    protected override async IAsyncEnumerable<AgentResponseUpdate> RunCoreStreamingAsync(
        IEnumerable<ChatMessage> messages, AgentSession? session, AgentRunOptions? options,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var input = messages.ToArray();
        var text = new StringBuilder();
        await foreach (var update in InnerAgent.RunStreamingAsync(input, session, options, cancellationToken))
        {
            text.Append(update.Text);
            yield return update;
        }
        Record(input, text.ToString());
    }

    private void Record(ChatMessage[] messages, string response)
    {
        var users = messages.Where(message => message.Role == ChatRole.User).ToArray();
        recordCall(Name ?? "Copilot", users.Length, users.LastOrDefault()?.Text ?? "", response);
        Console.WriteLine($"MODEL agent={Name} userTurns={users.Length}");
    }
}
