using ConferenceTravel;
using Microsoft.Extensions.AI;
using Workshop;
using Xunit;

namespace Workshop.Tests;

public sealed class TravelTests : IDisposable
{
    private readonly string directory = Path.Combine(".workshop", "tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void NaiveTripCalculatesBudgetAndWaitsForDecision()
    {
        var trips = new NaiveTrips();
        var trip = trips.Start("trip-test");
        Assert.Equal("$680.00 USD", trip.Flight);
        Assert.Equal("3 nights @ $220/night", trip.Hotel);
        Assert.Equal(134_000, trip.BudgetCents);
        Assert.Equal("AwaitingApproval", trip.Status);
        Assert.True(trips.Decide("trip-test", true));
        Assert.Equal("Approved", trips.Get("trip-test")?.Status);
        Assert.False(trips.Decide("trip-test", false));
    }

    [Fact]
    public void NaiveTripsAreLostWhenTheProcessRestarts()
    {
        var original = new NaiveTrips();
        original.Start("trip-test");
        var restarted = new NaiveTrips();
        Assert.Null(restarted.Get("trip-test"));
        Assert.False(restarted.Decide("trip-test", true));
        Assert.Equal("AwaitingApproval", restarted.Start("trip-test").Status);
    }

    [Fact]
    public void TripActivitiesValidatePassesAndCalculateHotelTotal()
    {
        var trip = new TripRequest("trip-test");
        var flight = TripActivities.FlightEstimate(trip);
        var hotel = TripActivities.HotelEstimate(trip);
        Assert.Equal(134_000, flight.PriceCents + hotel.TotalCents);
        Assert.Throws<ArgumentOutOfRangeException>(() => TripActivities.CheckEligibility(trip with { Passes = 0 }));
    }

    [Fact]
    public void TripBudgetIsImmutableAndSeatRetryDoesNotAllocateTwice()
    {
        var seats = new SeatInventory(Path.Combine(directory, "passes.db"));
        var trip = new TripRequest("trip-budget");
        var proposal = seats.HoldSeat(trip).Proposal!;
        Assert.Equal(proposal, seats.HoldSeat(trip).Proposal);
        Assert.Equal(2, seats.Available());
        Assert.Throws<InvalidOperationException>(() => seats.ConfirmSeat(new SeatConfirmation(
            proposal with { BudgetCents = proposal.BudgetCents + 1 }, new ManagerDecision(proposal.ProposalId, true))));
        Assert.Equal("ProposalMismatch", seats.ConfirmSeat(new SeatConfirmation(proposal,
            new ManagerDecision("wrong", true))).Status);
        seats.ReleaseSeat(proposal);
        Assert.Equal(3, seats.Available());
        Assert.Equal("Released", seats.HoldSeat(trip).Status);
    }

    [Fact]
    public void PassPriceExpiryDoesNotImplyHoldExpiry()
    {
        var clock = new TravelClock();
        var seats = new SeatInventory(Path.Combine(directory, "passes.db"), clock,
            new InventoryPolicy(TimeSpan.FromMinutes(3), TimeSpan.FromSeconds(10)));
        var proposal = seats.HoldSeat(new TripRequest("expired-price")).Proposal!;
        clock.Now = clock.Now.AddSeconds(11);
        Assert.Equal(2, seats.Available());
        Assert.Equal("PriceExpired", seats.ConfirmSeat(new SeatConfirmation(proposal,
            new ManagerDecision(proposal.ProposalId, true))).Status);
        seats.ReleaseSeat(proposal);
        Assert.Equal(3, seats.Available());
    }

    [Fact]
    public async Task TravelProviderUsesSuppliedConversationWithoutChangingStudentTemplates()
    {
        var seats = new SeatInventory(Path.Combine(directory, "passes.db"));
        using var provider = new TravelChatClient("TravelConcierge", seats);
        var response = await provider.GetResponseAsync([
            new ChatMessage(ChatRole.User, "I am flying from TLV with dietary restriction vegetarian"),
            new ChatMessage(ChatRole.Assistant, "Noted"),
            new ChatMessage(ChatRole.User, "What airport and meal note did I give you?")
        ]);
        Assert.Contains("TLV", response.Text);
        Assert.Contains("vegetarian", response.Text);
        Assert.Equal(3, seats.Available());
        using var evidence = System.Text.Json.JsonDocument.Parse(seats.Evidence());
        Assert.Equal(2, evidence.RootElement[0].GetProperty("userMessages").GetInt32());
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }

    private sealed class TravelClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 23, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

}
