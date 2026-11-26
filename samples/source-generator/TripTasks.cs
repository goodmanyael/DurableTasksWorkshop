using Microsoft.DurableTask;

namespace TripSourceGenerator;

public sealed record TripRequest(string TripId, string Destination, int Nights);

public sealed record TripDetails(string Destination, int Nights);

public sealed record TripEstimate(string TripId, bool Eligible, decimal Flight, decimal Hotel, decimal Total);

// [DurableTask] tells the source generator to:
//   1. register this class in AddAllGeneratedTasks()
//   2. emit client.ScheduleNewEstimateTripInstanceAsync(...) and context.CallEstimateTripAsync(...)
// nameof(...) keeps the registered name and the class name in sync when you rename.
[DurableTask(nameof(EstimateTrip))]
public sealed class EstimateTrip : TaskOrchestrator<TripRequest, TripEstimate>
{
    public override async Task<TripEstimate> RunAsync(TaskOrchestrationContext context, TripRequest input)
    {
        var eligible = await context.CallCheckEligibilityAsync(input);
        if (!eligible)
        {
            return new TripEstimate(input.TripId, false, 0, 0, 0);
        }

        var flight = context.CallEstimateFlightAsync(input);
        var hotel = context.CallEstimateHotelAsync(input);
        await Task.WhenAll(flight, hotel);

        return new TripEstimate(input.TripId, true, flight.Result, hotel.Result, flight.Result + hotel.Result);
    }
}

// Class-based activities are created through dependency injection, so constructors can take services.
[DurableTask(nameof(CheckEligibility))]
public sealed class CheckEligibility(ILogger<CheckEligibility> logger) : TaskActivity<TripRequest, bool>
{
    public override Task<bool> RunAsync(TaskActivityContext context, TripRequest input)
    {
        var eligible = input.Nights is > 0 and <= 14;
        logger.LogInformation("Trip {TripId} eligible={Eligible}", input.TripId, eligible);
        return Task.FromResult(eligible);
    }
}

[DurableTask(nameof(EstimateFlight))]
public sealed class EstimateFlight(ILogger<EstimateFlight> logger) : TaskActivity<TripRequest, decimal>
{
    public override Task<decimal> RunAsync(TaskActivityContext context, TripRequest input)
    {
        var price = input.Destination.Equals("Seattle", StringComparison.OrdinalIgnoreCase) ? 680m : 900m;
        logger.LogInformation("Trip {TripId} flight to {Destination} = {Price}", input.TripId, input.Destination, price);
        return Task.FromResult(price);
    }
}

[DurableTask(nameof(EstimateHotel))]
public sealed class EstimateHotel(ILogger<EstimateHotel> logger) : TaskActivity<TripRequest, decimal>
{
    public override Task<decimal> RunAsync(TaskActivityContext context, TripRequest input)
    {
        var price = input.Nights * 220m;
        logger.LogInformation("Trip {TripId} hotel {Nights} nights = {Price}", input.TripId, input.Nights, price);
        return Task.FromResult(price);
    }
}
