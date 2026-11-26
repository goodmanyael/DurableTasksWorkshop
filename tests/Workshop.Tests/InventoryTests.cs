using Workshop;
using Xunit;

namespace Workshop.Tests;

public sealed class InventoryTests : IDisposable
{
    private readonly string directory = Path.Combine(".workshop", "tests", Guid.NewGuid().ToString("N"));
    private readonly ManualClock clock = new();
    private readonly Inventory inventory;

    public InventoryTests()
    {
        inventory = new Inventory(Path.Combine(directory, "inventory.db"), clock);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReserveCommitInjectionRetriesOneBusinessEffectAndReleasesStock(bool manual)
    {
        const string id = "retry-order";
        var requestDirectory = Path.Combine(directory, "dashboard");
        Directory.CreateDirectory(requestDirectory);
        if (!manual)
        {
            File.WriteAllText(Path.Combine(requestDirectory, "reserve-retry-request.json"),
                System.Text.Json.JsonSerializer.Serialize(id));
        }
        var proposal = inventory.Reserve(new OrderRequest(id)).Proposal!;
        Assert.Throws<IOException>(() => CommitFailureInjection.AfterCommit(
            "reserve", id, directory, manual ? $"reserve:{id}" : null));
        Assert.Equal(proposal, inventory.Reserve(new OrderRequest(id)).Proposal);
        CommitFailureInjection.AfterCommit("reserve", id, directory, manual ? $"reserve:{id}" : null);
        CommitFailureInjection.AfterCommit("reserve", "unrelated", directory, null);
        CommitFailureInjection.AfterCommit("confirm", id, directory, null);
        Assert.Equal(2, inventory.Available());
        using var evidence = System.Text.Json.JsonDocument.Parse(inventory.ReservationEvidence(id, proposal.ReservationId));
        Assert.Equal(1, evidence.RootElement.GetProperty("reserveOperations").GetInt32());
        Assert.Equal(1, evidence.RootElement.GetProperty("reservations").GetInt32());
        Assert.Equal("Active", evidence.RootElement.GetProperty("state").GetString());
        inventory.Release(proposal);
        Assert.Equal(3, inventory.Available());
        using var released = System.Text.Json.JsonDocument.Parse(inventory.ReservationEvidence(id, proposal.ReservationId));
        Assert.Equal("Released", released.RootElement.GetProperty("state").GetString());
    }

    [Fact]
    public async Task ConcurrentOrdersCannotSellTheLastItemTwice()
    {
        var first = inventory.Reserve(new OrderRequest("two-items", Quantity: 2)).Proposal!;
        Assert.Equal("Confirmed", inventory.Confirm(new Confirmation(first, new Decision(first.ProposalId, true))).Status);
        Assert.Equal(1, inventory.Available());
        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(index =>
            Task.Run(() => inventory.Reserve(new OrderRequest($"race-{index}")))));
        Assert.Single(results, result => result.Status == "Reserved");
        Assert.Equal(11, results.Count(result => result.Status == "OutOfStock"));
        Assert.Equal(0, inventory.Available());
    }

    [Fact]
    public void ExpiredHoldIsReclaimedAndCannotBeConfirmedOrReReserved()
    {
        var order = new OrderRequest("expiry", Quantity: 3);
        var proposal = inventory.Reserve(order).Proposal!;
        clock.Advance(TimeSpan.FromMinutes(3));
        Assert.Equal(3, inventory.Available());
        Assert.Equal("Expired", inventory.Reserve(order).Status);
        Assert.Equal("HoldUnavailable", inventory.Confirm(new Confirmation(proposal, new Decision(proposal.ProposalId, true))).Status);
        Assert.Equal(3, inventory.Available());
    }

    [Fact]
    public void CancelReleaseIsIdempotentAndSurvivesNewInventoryInstance()
    {
        var proposal = inventory.Reserve(new OrderRequest("cancel")).Proposal!;
        Assert.Equal(2, inventory.Available());
        Assert.Equal("Released", inventory.Release(proposal).Status);
        var reopened = new Inventory(Path.Combine(directory, "inventory.db"), clock);
        Assert.Equal("Released", reopened.Release(proposal).Status);
        Assert.Equal(3, reopened.Available());
        Assert.Equal("HoldUnavailable", reopened.Confirm(new Confirmation(proposal, new Decision(proposal.ProposalId, true))).Status);
    }

    [Fact]
    public void RetryAfterSuccessfulSideEffectReturnsOriginalResultWithoutTakingMoreStock()
    {
        var request = new OrderRequest("retry", Quantity: 2);
        var proposal = inventory.Reserve(request).Proposal!;
        var reopened = new Inventory(Path.Combine(directory, "inventory.db"), clock);
        Assert.Equal(proposal, reopened.Reserve(request).Proposal);
        Assert.Equal(1, reopened.Available());
        var confirmation = new Confirmation(proposal, new Decision(proposal.ProposalId, true));
        Assert.Equal(reopened.Confirm(confirmation), reopened.Confirm(confirmation));
        Assert.Equal("AlreadyFinal", reopened.Release(proposal).Status);
        Assert.Equal(1, reopened.Available());
    }

    [Fact]
    public void ReusedBusinessKeyRejectsChangedRequest()
    {
        inventory.Reserve(new OrderRequest("same-key"));
        var error = Assert.Throws<InvalidOperationException>(() => inventory.Reserve(new OrderRequest("same-key", Quantity: 2)));
        Assert.Contains("different request", error.Message);
        Assert.Equal(2, inventory.Available());
    }

    [Fact]
    public void ApprovalMustBindTheExactImmutableProposal()
    {
        var proposal = inventory.Reserve(new OrderRequest("proposal")).Proposal!;
        var forged = proposal with { UnitPriceCents = 1 };
        Assert.Equal("ProposalMismatch", inventory.Confirm(new Confirmation(forged, new Decision(proposal.ProposalId, true))).Status);
        Assert.Throws<InvalidOperationException>(() =>
            inventory.Confirm(new Confirmation(proposal, new Decision(proposal.ProposalId, true))));
        inventory.Release(proposal);
        Assert.Equal(3, inventory.Available());
    }

    [Fact]
    public void DifferentApprovalIdAndDeclineCannotCommit()
    {
        var mismatch = inventory.Reserve(new OrderRequest("wrong-approval")).Proposal!;
        Assert.Equal("ProposalMismatch", inventory.Confirm(new Confirmation(mismatch, new Decision("another-proposal", true))).Status);
        inventory.Release(mismatch);
        var declined = inventory.Reserve(new OrderRequest("declined")).Proposal!;
        Assert.Equal("Declined", inventory.Confirm(new Confirmation(declined, new Decision(declined.ProposalId, false))).Status);
        inventory.Release(declined);
        Assert.Equal(3, inventory.Available());
    }

    [Fact]
    public void ExpiryAndReleaseNeverDoubleCreditStock()
    {
        var proposal = inventory.Reserve(new OrderRequest("expired-release")).Proposal!;
        clock.Advance(TimeSpan.FromMinutes(4));
        inventory.Release(proposal);
        inventory.Release(proposal);
        Assert.Equal(3, inventory.Available());
    }

    [Fact]
    public void InvalidQuantitiesAndIdsCannotMutateStock()
    {
        Assert.Throws<ArgumentException>(() => inventory.Reserve(new OrderRequest("invalid", Quantity: 0)));
        Assert.Throws<ArgumentException>(() => inventory.Reserve(new OrderRequest("../escape")));
        Assert.Equal(3, inventory.Available());
    }

    [Fact]
    public void PriceValidityIsSeparateFromStockHoldValidity()
    {
        var shorterPrice = new Inventory(Path.Combine(directory, "price.db"), clock,
            new InventoryPolicy(TimeSpan.FromMinutes(12), TimeSpan.FromMinutes(10)));
        var proposal = shorterPrice.Reserve(new OrderRequest("price-expiry")).Proposal!;
        clock.Advance(TimeSpan.FromMinutes(10));
        Assert.True(clock.GetUtcNow() < proposal.HoldExpiresAt);
        Assert.Equal("PriceExpired", shorterPrice.Confirm(new Confirmation(proposal, new Decision(proposal.ProposalId, true))).Status);
        shorterPrice.Release(proposal);
        Assert.Equal(3, shorterPrice.Available());
    }

    [Fact]
    public void ChangedReleaseRequestCannotReuseAnOperationKey()
    {
        var proposal = inventory.Reserve(new OrderRequest("release-key")).Proposal!;
        inventory.Release(proposal);
        Assert.Throws<InvalidOperationException>(() => inventory.Release(proposal with { Quantity = 2 }));
        Assert.Equal(3, inventory.Available());
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(directory, recursive: true);
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan duration) => now += duration;
    }
}
