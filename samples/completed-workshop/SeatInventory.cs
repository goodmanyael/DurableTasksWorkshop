using Workshop;

namespace ConferenceTravel;

// Generic SQLite transactions are shared; only this adapter knows the instructor trip contract.
public sealed class SeatInventory(string path, TimeProvider? clock = null, InventoryPolicy? policy = null)
{
    private readonly Inventory store = new(path, clock, policy, "conference-pass", 45_000);
    public int Available() => store.Available();
    public string Evidence() => store.Evidence();
    public string ReservationEvidence(string tripId, string reservationId) => store.ReservationEvidence(tripId, reservationId);
    public void RecordCall(string role, int count, string prompt, string response) => store.RecordModelCall(role, count, prompt, response);

    public SeatResult HoldSeat(TripRequest trip)
    {
        var result = store.Reserve(new OrderRequest(trip.TripId, "conference-pass", trip.Passes));
        return new(result.Status, result.Proposal is { } p ? ToPass(p) : null);
    }

    public TripOutcome ConfirmSeat(SeatConfirmation approval)
    {
        var result = store.Confirm(new Confirmation(ToStorage(approval.Proposal),
            new Decision(approval.Decision.ProposalId, approval.Decision.Approve)));
        return new(result.Status, result.ProposalId);
    }

    public TripOutcome ReleaseSeat(PassProposal pass)
    {
        var result = store.Release(ToStorage(pass));
        return new(result.Status, result.ProposalId);
    }

    private static PassProposal ToPass(Proposal p) => new(p.OrderId, p.ProposalId, p.ReservationId,
        p.Quantity, p.UnitPriceCents, 134_000 + p.Quantity * p.UnitPriceCents, p.HoldExpiresAt, p.PriceValidUntil);
    private static Proposal ToStorage(PassProposal p)
    {
        if (p.BudgetCents != 134_000 + p.Passes * p.PassPriceCents)
            throw new InvalidOperationException("Immutable trip budget does not match the pass proposal.");
        return new(p.TripId, $"quote:{p.TripId}:v1", p.ReservationId, "conference-pass", p.Passes,
            p.PassPriceCents, p.PriceValidUntil, p.HoldExpiresAt, p.ProposalId);
    }
}
