using Microsoft.DurableTask;

namespace Workshop;

public sealed record OrderRequest(string OrderId);
public sealed record Decision(string ProposalId, bool Approve);

public static class OrderWorkflow
{
    public static async Task<string> BasicsAsync(TaskOrchestrationContext context, OrderRequest request)
    {
        await context.CallActivityAsync<string>("Validate", request);
        var price = context.CallActivityAsync<string>("Price", request);
        var delivery = context.CallActivityAsync<string>("Delivery", request);
        var results = await Task.WhenAll(price, delivery);
        var proposalId = $"basic-{request.OrderId}";
        context.SetCustomStatus(new { phase = "AwaitingApproval", proposalId, results });
        using var timerCancellation = new CancellationTokenSource();
        var decision = context.WaitForExternalEvent<Decision>("decision");
        var timeout = context.CreateTimer(context.CurrentUtcDateTime.AddMinutes(3), timerCancellation.Token);
        var winner = await Task.WhenAny(decision, timeout);
        if (winner != decision)
        {
            return "CancelledOrTimedOut";
        }
        timerCancellation.Cancel();
        var answer = await decision;
        return answer.ProposalId != proposalId ? "ProposalMismatch" :
            answer.Approve ? "Approved (no inventory effects in basics)" : "Declined";
    }

}
