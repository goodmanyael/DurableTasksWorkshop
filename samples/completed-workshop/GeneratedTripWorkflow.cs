using Microsoft.DurableTask;

namespace ConferenceTravel;

// Side-by-side with TripWorkflow.TripBasics: same workflow, written with the
// Microsoft.DurableTask.Generators source generator. The [DurableTask] classes are
// registered by registry.AddAllGeneratedTasks() and get typed Call...Async and
// ScheduleNew...InstanceAsync extension methods. TripBasics still calls the same
// activities by string name, so both styles run in the same worker.

[DurableTask(nameof(TripBasicsGenerated))]
public sealed class TripBasicsGenerated : TaskOrchestrator<TripRequest, string>
{
    public override async Task<string> RunAsync(TaskOrchestrationContext context, TripRequest trip)
    {
        await context.CallCheckEligibilityAsync(trip);
        var flight = context.CallFlightEstimateAsync(trip);
        var hotel = context.CallHotelEstimateAsync(trip);
        var estimates = await Task.WhenAll(flight, hotel);
        var proposalId = $"trip-budget-{trip.TripId}";
        context.SetCustomStatus(new { phase = "AwaitingApproval", proposalId, estimates, budgetCents = 134_000 });
        var decision = await TripWorkflow.ManagerApproval(context, context.CurrentUtcDateTime.AddMinutes(3));
        if (decision is null)
        {
            return "CancelledOrTimedOut";
        }
        if (decision.ProposalId != proposalId)
        {
            return "ProposalMismatch";
        }
        return decision.Approve ? "Approved (no inventory effects in basics)" : "Declined";
    }
}

[DurableTask(nameof(CheckEligibility))]
public sealed class CheckEligibility : TaskActivity<TripRequest, string>
{
    public override Task<string> RunAsync(TaskActivityContext context, TripRequest trip)
    {
        Console.WriteLine($"ACTIVITY CheckEligibility trip={trip.TripId}");
        return Task.FromResult(TripActivities.CheckEligibility(trip));
    }
}

[DurableTask(nameof(FlightEstimate))]
public sealed class FlightEstimate : TaskActivity<TripRequest, string>
{
    public override Task<string> RunAsync(TaskActivityContext context, TripRequest trip)
    {
        Console.WriteLine($"ACTIVITY FlightEstimate trip={trip.TripId}");
        return Task.FromResult(TripActivities.FlightEstimate(trip).Display);
    }
}

[DurableTask(nameof(HotelEstimate))]
public sealed class HotelEstimate : TaskActivity<TripRequest, string>
{
    public override Task<string> RunAsync(TaskActivityContext context, TripRequest trip)
    {
        Console.WriteLine($"ACTIVITY HotelEstimate trip={trip.TripId}");
        return Task.FromResult(TripActivities.HotelEstimate(trip).Display);
    }
}
