using Microsoft.Agents.AI.DurableTask;
using Microsoft.DurableTask;
using System.Collections.Concurrent;
using System.Globalization;

namespace ConferenceTravel;

public sealed record TripRequest(string TripId, int Passes = 1);
public sealed record ManagerDecision(string ProposalId, bool Approve);
public sealed record TravelException(string TicketId, string Text);
public sealed record PassProposal(string TripId, string ProposalId, string ReservationId,
    int Passes, long PassPriceCents, long BudgetCents,
    DateTimeOffset HoldExpiresAt, DateTimeOffset PriceValidUntil);
public sealed record SeatResult(string Status, PassProposal? Proposal);
public sealed record SeatConfirmation(PassProposal Proposal, ManagerDecision Decision);
public sealed record TripOutcome(string Status, string? ProposalId = null);

public sealed record FlightQuote(long PriceCents)
{
    public string Display => FormatUsd(PriceCents);

    public static string FormatUsd(long cents)
    {
        return $"{(cents / 100m).ToString("C", CultureInfo.GetCultureInfo("en-US"))} USD";
    }
}

public sealed record HotelQuote(int Nights, long NightlyPriceCents)
{
    public long TotalCents => checked(Nights * NightlyPriceCents);
    public string Display => $"{Nights} nights @ ${(NightlyPriceCents / 100m).ToString("0.##", CultureInfo.InvariantCulture)}/night";
}

public static class TripActivities
{
    public static string CheckEligibility(TripRequest trip)
    {
        if (trip.Passes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(trip), "At least one conference pass is required.");
        }
        return "Eligible employee for conference travel";
    }

    public static FlightQuote FlightEstimate(TripRequest trip)
    {
        return new FlightQuote(68_000);
    }

    public static HotelQuote HotelEstimate(TripRequest trip)
    {
        return new HotelQuote(3, 22_000);
    }
}

public sealed record NaiveTrip(string TripId, string Eligibility, string Flight, string Hotel,
    long BudgetCents, string Status);

public sealed class NaiveTrips
{
    private readonly ConcurrentDictionary<string, NaiveTrip> trips = new();

    public NaiveTrip Start(string tripId)
    {
        if (string.IsNullOrWhiteSpace(tripId))
        {
            throw new ArgumentException("Trip ID is required.", nameof(tripId));
        }
        var trip = new TripRequest(tripId);
        var eligibility = TripActivities.CheckEligibility(trip);
        var flight = TripActivities.FlightEstimate(trip);
        var hotel = TripActivities.HotelEstimate(trip);
        var result = new NaiveTrip(tripId, eligibility, flight.Display, hotel.Display,
            checked(flight.PriceCents + hotel.TotalCents), "AwaitingApproval");
        if (!trips.TryAdd(tripId, result))
        {
            throw new InvalidOperationException("The naive trip already exists in this process.");
        }
        Console.WriteLine($"NAIVE trip={tripId} pid={Environment.ProcessId}; CheckEligibility, FlightEstimate and HotelEstimate completed; awaiting approval in memory.");
        return result;
    }

    public NaiveTrip? Get(string tripId)
    {
        return trips.GetValueOrDefault(tripId);
    }

    public bool Decide(string tripId, bool approve)
    {
        while (trips.TryGetValue(tripId, out var current))
        {
            if (current.Status != "AwaitingApproval")
            {
                return false;
            }
            if (trips.TryUpdate(tripId, current with { Status = approve ? "Approved" : "Declined" }, current))
            {
                return true;
            }
        }
        return false;
    }
}

public static class TripWorkflow
{
    private static readonly TaskOptions Retry = TaskOptions.FromRetryPolicy(
        new RetryPolicy(3, TimeSpan.FromSeconds(2)));

    public static async Task<string> TripBasics(TaskOrchestrationContext context, TripRequest trip)
    {
        await context.CallActivityAsync<string>("CheckEligibility", trip);
        var flight = context.CallActivityAsync<string>("FlightEstimate", trip);
        var hotel = context.CallActivityAsync<string>("HotelEstimate", trip);
        var estimates = await Task.WhenAll(flight, hotel);
        var proposalId = $"trip-budget-{trip.TripId}";
        context.SetCustomStatus(new { phase = "AwaitingApproval", proposalId, estimates, budgetCents = 134_000 });
        var decision = await ManagerApproval(context, context.CurrentUtcDateTime.AddMinutes(3));
        return decision is null ? "CancelledOrTimedOut" :
            decision.ProposalId != proposalId ? "ProposalMismatch" :
            decision.Approve ? "Approved (no inventory effects in basics)" : "Declined";
    }

    public static Task<TripOutcome> PassBooking(TaskOrchestrationContext context, TripRequest trip) =>
        Book(context, trip, explain: false);

    public static Task<TripOutcome> TripWithConcierge(TaskOrchestrationContext context, TripRequest trip) =>
        Book(context, trip, explain: true);

    private static async Task<TripOutcome> Book(TaskOrchestrationContext context, TripRequest trip, bool explain)
    {
        PassProposal? proposal = null;
        var confirmed = false;
        try
        {
            var hold = await context.CallActivityAsync<SeatResult>("HoldSeat", trip, Retry);
            proposal = hold.Proposal;
            if (hold.Status != "Reserved" || proposal is null)
                return new TripOutcome(hold.Status);
            var draft = explain ? await Concierge(context,
                $"Explain this immutable conference pass and budget proposal without mutation or approval: {System.Text.Json.JsonSerializer.Serialize(proposal)}") : null;
            context.SetCustomStatus(new { phase = "AwaitingApproval", proposal, draft });
            var deadline = proposal.HoldExpiresAt < proposal.PriceValidUntil ? proposal.HoldExpiresAt : proposal.PriceValidUntil;
            var decision = await ManagerApproval(context, deadline.UtcDateTime);
            if (decision is null) return new TripOutcome("CancelledOrTimedOut", proposal.ProposalId);
            var result = await context.CallActivityAsync<TripOutcome>("ConfirmSeat",
                new SeatConfirmation(proposal, decision), Retry);
            confirmed = result.Status == "Confirmed";
            return result;
        }
        finally
        {
            if (proposal is not null && !confirmed)
                await context.CallActivityAsync<TripOutcome>("ReleaseSeat", proposal, Retry);
        }
    }

    internal static async Task<ManagerDecision?> ManagerApproval(TaskOrchestrationContext context, DateTime deadline)
    {
        using var cancellation = new CancellationTokenSource();
        var approval = context.WaitForExternalEvent<ManagerDecision>("decision");
        var cancel = context.WaitForExternalEvent<string>("cancel");
        var timer = context.CreateTimer(deadline, cancellation.Token);
        var winner = await Task.WhenAny(approval, cancel, timer);
        if (winner != timer) cancellation.Cancel();
        return winner == approval ? await approval : null;
    }

    public static async Task<string> RebookingException(TaskOrchestrationContext context, TravelException ticket)
    {
        async Task<string> Expert(string role)
        {
            var agent = context.GetAgent(role);
            var session = await agent.CreateSessionAsync();
            return (await agent.RunAsync(ticket.Text, session)).Text;
        }
        var experts = await Task.WhenAll(Expert("Compliance"), Expert("Finance"));
        var draft = await Concierge(context,
            $"Cancelled flight rebooking exception {ticket.TicketId}: {ticket.Text}\n{string.Join("\n", experts)}");
        context.SetCustomStatus(new { phase = "DraftReady", ticketId = ticket.TicketId, experts, draft });
        return draft;
    }

    private static async Task<string> Concierge(TaskOrchestrationContext context, string prompt)
    {
        var agent = context.GetAgent("TravelConcierge");
        var session = await agent.CreateSessionAsync();
        return (await agent.RunAsync(prompt, session)).Text;
    }

}
