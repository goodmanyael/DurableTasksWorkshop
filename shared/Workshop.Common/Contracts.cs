namespace Workshop;

public sealed record OrderRequest(string OrderId, string Sku = "widget", int Quantity = 1, bool Starter = false);

public sealed record Proposal(
    string OrderId,
    string QuoteId,
    string ReservationId,
    string Sku,
    int Quantity,
    long UnitPriceCents,
    DateTimeOffset PriceValidUntil,
    DateTimeOffset HoldExpiresAt,
    string ProposalId);

public sealed record ReservationResult(string Status, Proposal? Proposal);
public sealed record Decision(string ProposalId, bool Approve);
public sealed record Confirmation(Proposal Proposal, Decision Decision);
public sealed record Outcome(string Status, string? ProposalId = null);
public sealed record ChatRequest(string SessionKey, string Message);
public sealed record TriageRequest(string TicketId, string Text, bool Starter = false);
public sealed record InventoryPolicy(TimeSpan HoldDuration, TimeSpan PriceValidity)
{
    public static InventoryPolicy Default { get; } = new(TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(10));
}
