using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace Workshop;

// A synthetic provider, not an LLM. The durable extension invokes it at its entity boundary.
public sealed class ScriptedChatClient(string name, Inventory inventory) : IChatClient
{
    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var users = messages.Where(message => message.Role == ChatRole.User).ToList();
        var prompt = users.LastOrDefault()?.Text ?? "";
        var response = name switch
        {
            "Policy" => "Policy expert: verify the order and explain the published return policy; do not promise a refund.",
            "Tone" => "Tone expert: acknowledge the inconvenience, stay concise, and ask for an order reference.",
            _ => $"Support draft (synthetic; user turns={users.Count}; first={users.FirstOrDefault()?.Text}): " +
                 "I can help review this request. This is a draft only; no message has been sent and no action has been taken."
        };
        inventory.RecordModelCall(name, users.Count, prompt, response);
        Console.WriteLine($"MODEL agent={name} userTurns={users.Count}");
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, response)));
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        yield return new ChatResponseUpdate(ChatRole.Assistant, response.Text);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }
}
