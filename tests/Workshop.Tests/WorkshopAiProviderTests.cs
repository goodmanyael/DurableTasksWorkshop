using GitHub.Copilot;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.GitHub.Copilot;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Workshop.Tests;

public sealed class WorkshopAiProviderTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("scripted")]
    public async Task DefaultUsesScriptedClientAndKeepsEvidence(string? value)
    {
        var directory = Path.Combine(".workshop", "provider-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var inventory = new Inventory(Path.Combine(directory, "inventory.db"));
            var provider = new WorkshopAiProvider(value);
            var agent = provider.CreateAgent("Support", "Draft only.",
                () => new ScriptedChatClient("Support", inventory),
                (_, _, _, _) => throw new InvalidOperationException("Scripted client already records evidence."));
            var response = await agent.RunAsync("My order is 42.");
            Assert.IsType<ChatClientAgent>(agent);
            Assert.Contains("synthetic", response.Text);
            Assert.Contains("My order is 42.", inventory.Evidence());
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task CopilotCreationUsesHostOwnedSingletonAndRecordingWrapperWithoutStartingRuntime()
    {
        var provider = new WorkshopAiProvider("copilot", "selected-model");
        var services = new ServiceCollection();
        provider.AddServices(services);
        await using var container = services.BuildServiceProvider();
        var client = container.GetRequiredService<CopilotClient>();
        Assert.Same(client, container.GetRequiredService<CopilotClient>());
        var agent = provider.CreateAgent("Policy", "Draft only.",
            () => throw new InvalidOperationException("Must not create a scripted client."),
            (_, _, _, _) => { }, client);
        var wrapper = Assert.IsType<EvidenceRecordingAgent>(agent);
        Assert.IsType<GitHubCopilotAgent>(wrapper.GetService(typeof(GitHubCopilotAgent)));
        Assert.Equal("Policy", wrapper.Name);
        Assert.Equal("selected-model", provider.Model);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecordingWrapperPreservesResponseAndRecordsOneCallPerTurn(bool streaming)
    {
        var calls = new List<(string Name, int Turns, string Prompt, string Response)>();
        var agent = new EvidenceRecordingAgent(new RespondingClient().AsAIAgent(name: "Support"),
            (name, turns, prompt, response) => calls.Add((name, turns, prompt, response)));
        ChatMessage[] messages =
        [
            new(ChatRole.System, "Draft only."),
            new(ChatRole.User, "First"),
            new(ChatRole.Assistant, "Earlier draft"),
            new(ChatRole.User, "Last")
        ];
        var response = "";
        if (streaming)
        {
            await foreach (var update in agent.RunStreamingAsync(messages)) response += update.Text;
        }
        else
        {
            response = (await agent.RunAsync(messages)).Text;
        }
        Assert.Equal("Draft response", response);
        Assert.Equal(("Support", 2, "Last", response), Assert.Single(calls));
    }

    [Theory]
    [InlineData("copliot")]
    [InlineData("azure")]
    public void UnknownProviderFailsFast(string value)
    {
        var exception = Assert.Throws<ArgumentException>(() => new WorkshopAiProvider(value));
        Assert.Contains("WORKSHOP_AI_PROVIDER", exception.Message);
        Assert.Contains("'scripted' or 'copilot'", exception.Message);
    }

    private sealed class RespondingClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Draft response")));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield return new(ChatRole.Assistant, "Draft ");
            yield return new(ChatRole.Assistant, "response");
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
