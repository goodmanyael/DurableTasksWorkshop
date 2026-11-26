using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Client.AzureManaged;
using Microsoft.DurableTask.Worker;
using Microsoft.DurableTask.Worker.AzureManaged;
using Scalar.AspNetCore;
using TripSourceGenerator;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddOpenApi();

var connection = Environment.GetEnvironmentVariable("DTS_CONNECTION")
    ?? builder.Configuration["DurableTask:ConnectionString"];
if (string.IsNullOrWhiteSpace(connection))
{
    throw new InvalidOperationException("Set DurableTask:ConnectionString in appsettings.json or DTS_CONNECTION.");
}

builder.Services.AddDurableTaskWorker(worker =>
{
    worker.UseDurableTaskScheduler(connection);
    // Generated: registers every [DurableTask] class in this project. No string names, no per-task lines.
    worker.AddTasks(registry => registry.AddAllGeneratedTasks());
});
builder.Services.AddDurableTaskClient(client => client.UseDurableTaskScheduler(connection));

var app = builder.Build();
app.MapDefaultEndpoints();
app.MapOpenApi();
app.MapScalarApiReference(options =>
    options.DisableTelemetry().DisableAgent().HideDeveloperTools().HideClientButton().DisableDefaultFonts());
app.MapGet("/", () => Results.Redirect("/scalar/v1")).ExcludeFromDescription();

app.MapPost("/trips/{tripId}", async (string tripId, TripDetails details, DurableTaskClient client) =>
{
    // Generated: typed input, orchestration name comes from [DurableTask(nameof(EstimateTrip))].
    var instanceId = await client.ScheduleNewEstimateTripInstanceAsync(
        new TripRequest(tripId, details.Destination, details.Nights),
        new StartOrchestrationOptions { InstanceId = $"trip-{tripId}" });
    return Results.Accepted($"/trips/{Uri.EscapeDataString(instanceId)}", new { instanceId });
});

app.MapGet("/trips/{instanceId}", async (string instanceId, DurableTaskClient client, CancellationToken token) =>
{
    var instance = await client.GetInstanceAsync(instanceId, true, token);
    if (instance is null)
    {
        return Results.NotFound();
    }
    return Results.Ok(new
    {
        instance.InstanceId,
        RuntimeStatus = instance.RuntimeStatus.ToString(),
        Estimate = instance.RuntimeStatus == OrchestrationRuntimeStatus.Completed
            ? instance.ReadOutputAs<TripEstimate>()
            : null,
        instance.FailureDetails
    });
});

await app.RunAsync();
