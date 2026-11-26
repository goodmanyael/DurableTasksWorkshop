using ConferenceTravel;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddOpenApi();
var app = builder.Build();
app.MapDefaultEndpoints();
app.MapOpenApi();
app.MapScalarApiReference(options =>
    options.DisableTelemetry().DisableAgent().HideDeveloperTools().HideClientButton().DisableDefaultFonts());
app.MapGet("/", () => Results.Redirect("/scalar/v1")).ExcludeFromDescription();
app.MapPost("/race", async () =>
{
    var directory = Path.Combine(Environment.GetEnvironmentVariable("WORKSHOP_STATE_DIR")
        ?? Path.Combine(".workshop", "stock-sample"), Guid.NewGuid().ToString("N"));
    var inventory = new SeatInventory(Path.Combine(directory, "conference-passes.db"));
    var checks = new List<string>();

    void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
        checks.Add(message);
    }

    var first = inventory.HoldSeat(new TripRequest("team-allocation", Passes: 2)).Proposal!;
    Check(inventory.ConfirmSeat(new SeatConfirmation(first, new ManagerDecision(first.ProposalId, true))).Status == "Confirmed",
        "team allocation consumes two of three conference passes");
    Check(inventory.Available() == 1, "one conference pass remains");

    var attempts = await Task.WhenAll(Enumerable.Range(0, 12).Select(index =>
        Task.Run(() => inventory.HoldSeat(new TripRequest($"engineer-{index}")))));
    Check(attempts.Count(result => result.Status == "Reserved") == 1, "one of twelve engineers holds the last pass");
    Check(attempts.Count(result => result.Status == "OutOfStock") == 11, "eleven engineers cannot obtain a hold");
    Check(inventory.Available() == 0, "inventory is not oversold");

    var winner = attempts.Single(result => result.Status == "Reserved").Proposal!;
    var retry = inventory.HoldSeat(new TripRequest(winner.TripId));
    Check(retry.Proposal == winner && retry.Status == "Reserved", "reserve retry reuses the exact reservation");

    var confirmation = new SeatConfirmation(winner, new ManagerDecision(winner.ProposalId, true));
    var confirmed = inventory.ConfirmSeat(confirmation);
    Check(confirmed.Status == "Confirmed", "human decision confirms the exact immutable proposal");
    Check(inventory.ConfirmSeat(confirmation) == confirmed, "confirmation retry returns its recorded outcome");
    Check(inventory.Available() == 0, "retries do not consume additional stock");
    return Results.Ok(new
    {
        checks,
        evidenceDirectory = Path.GetFullPath(directory),
        boundary = "Inventory-local transaction; not DTS recovery or a distributed ACID transaction."
    });
});
await app.RunAsync();
