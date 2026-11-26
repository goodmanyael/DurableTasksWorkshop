using Microsoft.Agents.AI.DurableTask;
using Microsoft.DurableTask;

namespace Workshop;

public static class OrderWorkflow
{
    private static readonly TaskOptions Retry = TaskOptions.FromRetryPolicy(
        new RetryPolicy(3, TimeSpan.FromSeconds(2)));

    public static async Task<Outcome> OrderAsync(TaskOrchestrationContext context, OrderRequest request) =>
        await RunOrderAsync(context, request, useAgent: false);

    public static async Task<Outcome> OrderAiAsync(TaskOrchestrationContext context, OrderRequest request) =>
        await RunOrderAsync(context, request, useAgent: true);

    private static async Task<Outcome> RunOrderAsync(TaskOrchestrationContext context, OrderRequest request, bool useAgent)
    {
        Proposal? proposal = null;
        var confirmed = false;
        try
        {
            var reservation = await ReserveAsync(context, useAgent ? request with { Starter = false } : request, Retry);
            proposal = reservation.Proposal;
            if (reservation.Status != "Reserved" || proposal is null)
            {
                return new Outcome(reservation.Status, proposal?.ProposalId);
            }
            string? draft = null;
            if (useAgent)
            {
                draft = await AgentTurnAsync(context,
                    $"Explain, without changing, this immutable inventory proposal: {System.Text.Json.JsonSerializer.Serialize(proposal)}",
                    request.Starter);
            }
            context.SetCustomStatus(new { phase = "AwaitingApproval", proposal, draft });
            var deadline = proposal.HoldExpiresAt < proposal.PriceValidUntil ? proposal.HoldExpiresAt : proposal.PriceValidUntil;
            var decision = await WaitAsync(context, deadline.UtcDateTime);
            if (decision is null)
            {
                return new Outcome("CancelledOrTimedOut", proposal.ProposalId);
            }
            var result = await context.CallActivityAsync<Outcome>("Confirm", new Confirmation(proposal, decision), Retry);
            confirmed = result.Status == "Confirmed";
            return result;
        }
        finally
        {
            if (proposal is not null && !confirmed)
            {
                await context.CallActivityAsync<Outcome>("Release", proposal, Retry);
            }
        }
    }

    public static async Task<string> TriageAsync(TaskOrchestrationContext context, TriageRequest request)
    {
        var experts = await ExpertsAsync(context, request);
        var draft = await AgentTurnAsync(context,
            $"Ticket {request.TicketId}: {request.Text}\nExpert findings:\n{string.Join("\n", experts)}", false);
        context.SetCustomStatus(new { phase = "DraftReady", ticketId = request.TicketId, experts, draft });
        // Drafting only: no email, refund, inventory mutation, or autonomous action.
        return draft;
    }

    private static async Task<Decision?> WaitAsync(TaskOrchestrationContext context, DateTime deadline)
    {
        using var timerCancellation = new CancellationTokenSource();
        var decision = context.WaitForExternalEvent<Decision>("decision");
        var cancelled = context.WaitForExternalEvent<string>("cancel");
        var timeout = context.CreateTimer(deadline, timerCancellation.Token);
        var winner = await Task.WhenAny(decision, cancelled, timeout);
        if (winner != timeout)
        {
            timerCancellation.Cancel();
        }
        return winner == decision ? await decision : null;
    }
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
        var cancelled = context.WaitForExternalEvent<string>("cancel");
        var timeout = context.CreateTimer(ApprovalDeadline(context), timerCancellation.Token);
        var winner = await Task.WhenAny(decision, cancelled, timeout);
        if (winner != timeout)
        {
            timerCancellation.Cancel();
        }
        if (winner != decision)
        {
            return "CancelledOrTimedOut";
        }
        var answer = await decision;
        return answer.ProposalId != proposalId ? "ProposalMismatch" :
            answer.Approve ? "Approved (no inventory effects in basics)" : "Declined";
    }

    public static DateTime ApprovalDeadline(TaskOrchestrationContext context)
    {
        // TODO: Derive a three-minute deadline from the orchestration's replay-safe clock.
        throw new NotImplementedException("Lab 2: implement a deterministic approval deadline.");
    }

    public static Task<ReservationResult> ReserveAsync(
        TaskOrchestrationContext context, OrderRequest request, TaskOptions options) =>
        context.CallActivityAsync<ReservationResult>("Reserve", request, options);

    public static async Task<string> AgentTurnAsync(TaskOrchestrationContext context, string prompt, bool starter)
    {
        var agent = context.GetAgent("Support");
        var session = await agent.CreateSessionAsync();
        return (await agent.RunAsync(prompt, session)).Text;
    }

    public static async Task<string[]> ExpertsAsync(TaskOrchestrationContext context, TriageRequest request)
    {
        async Task<string> RunExpertAsync(string name)
        {
            var agent = context.GetAgent(name);
            var session = await agent.CreateSessionAsync();
            return (await agent.RunAsync(request.Text, session)).Text;
        }
        return await Task.WhenAll(RunExpertAsync("Policy"), RunExpertAsync("Tone"));
    }

    public static async Task<int> RunNaiveAsync(string orderId)
    {
        Console.WriteLine($"NAIVE order={orderId} pid={Environment.ProcessId}; state exists only in this process.");
        var validated = await ValidateAsync(orderId);
        var price = await PriceAsync(validated);
        var delivery = await DeliveryAsync(validated);
        Console.WriteLine($"NAIVE AwaitingApproval order={orderId} price={price} delivery={delivery}");
        Console.WriteLine("Type approve or decline here. Stopping this process loses the order; there is no saved instance to query.");
        var decision = await Console.In.ReadLineAsync();
        if (decision is not ("approve" or "decline"))
        {
            Console.WriteLine("NAIVE state lost without a decision. Rerunning starts Validate, Price and Delivery again.");
            return 2;
        }
        Console.WriteLine(decision == "approve" ? "Approved (no inventory effects in basics)" : "Declined");
        return 0;
    }

    private static Task<string> ValidateAsync(string orderId)
    {
        Console.WriteLine($"NAIVE step=1 Validate order={orderId}");
        return Task.FromResult(orderId);
    }

    private static Task<string> PriceAsync(string orderId)
    {
        Console.WriteLine($"NAIVE step=2 Price order={orderId}");
        return Task.FromResult("125.00 USD");
    }

    private static Task<string> DeliveryAsync(string orderId)
    {
        Console.WriteLine($"NAIVE step=3 Delivery order={orderId}");
        return Task.FromResult("3 business days");
    }
}
