using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace ConferenceTravel;

public sealed class TravelChatClient(string role, SeatInventory seats) : IChatClient
{
    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var users = messages.Where(m => m.Role == ChatRole.User).ToArray();
        var prompt = users.LastOrDefault()?.Text ?? "";
        var response = role switch
        {
            "Compliance" => "Compliance expert: check travel authorization and visa constraints before rebooking; no automatic booking.",
            "Finance" => "Finance expert: compare the replacement fare against the approved budget; no payout or approval.",
            _ => $"TravelConcierge synthetic draft (user turns={users.Length}; first={users.FirstOrDefault()?.Text}): " +
                "Your airport and meal note remain as supplied. The conference pass and budget proposal are immutable. " +
                "Manager approval is required; no booking, inventory mutation or payout has been performed."
        };
        seats.RecordCall(role, users.Length, prompt, response);
        Console.WriteLine($"MODEL agent={role} userTurns={users.Length}");
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, response)));
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        yield return new ChatResponseUpdate(ChatRole.Assistant, response.Text);
    }
    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    public void Dispose() { }
}
