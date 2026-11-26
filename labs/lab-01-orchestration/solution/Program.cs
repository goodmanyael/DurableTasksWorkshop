using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Client.AzureManaged;
using Microsoft.DurableTask.Worker;
using Microsoft.DurableTask.Worker.AzureManaged;
using Scalar.AspNetCore;
using Workshop;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddOpenApi();
builder.Services.AddSingleton<NaiveOrders>();

var connection = Environment.GetEnvironmentVariable("DTS_CONNECTION")
    ?? builder.Configuration["DurableTask:ConnectionString"];
if (string.IsNullOrWhiteSpace(connection))
{
    throw new InvalidOperationException("Set DurableTask:ConnectionString in appsettings.json or DTS_CONNECTION.");
}

builder.Services.AddDurableTaskWorker(worker =>
{
    worker.UseDurableTaskScheduler(connection);
    worker.AddTasks(registry =>
    {
        registry.AddOrchestratorFunc<OrderRequest, string>("Basics", OrderWorkflow.BasicsAsync);
        registry.AddActivityFunc<OrderRequest, string>("Validate", (_, request) =>
            Task.FromResult(OrderActivities.Validate(request.OrderId)));
        registry.AddActivityFunc<OrderRequest, string>("Price", (_, request) =>
            Task.FromResult(OrderActivities.Price(request.OrderId)));
        registry.AddActivityFunc<OrderRequest, string>("Delivery", (_, request) =>
            Task.FromResult(OrderActivities.Delivery(request.OrderId)));
    });
});
builder.Services.AddDurableTaskClient(client => client.UseDurableTaskScheduler(connection));

var app = builder.Build();
app.MapDefaultEndpoints();
app.MapOpenApi();
app.MapScalarApiReference(options =>
    options.DisableTelemetry().DisableAgent().HideDeveloperTools().HideClientButton().DisableDefaultFonts());
app.MapGet("/", () => Results.Redirect("/scalar/v1")).ExcludeFromDescription();
Lab1Api.MapNaiveEndpoints(app);

app.MapPost("/orders/{orderId}", async (string orderId, DurableTaskClient client, CancellationToken token) =>
{
    var instanceId = await client.ScheduleNewOrchestrationInstanceAsync("Basics", new OrderRequest(orderId),
        new StartOrchestrationOptions { InstanceId = $"basics-{orderId}" }, token);
    return Results.Accepted($"/orders/{Uri.EscapeDataString(instanceId)}", new { instanceId });
});
app.MapGet("/orders/{instanceId}", async (string instanceId, DurableTaskClient client, CancellationToken token) =>
{
    var instance = await client.GetInstanceAsync(instanceId, true, token);
    return instance is null ? Results.NotFound() : Results.Ok(new
    {
        instance.InstanceId,
        RuntimeStatus = instance.RuntimeStatus.ToString(),
        instance.SerializedCustomStatus,
        instance.SerializedOutput,
        instance.FailureDetails
    });
});
app.MapGet("/orders/{instanceId}/history", async (string instanceId, DurableTaskClient client, CancellationToken token) =>
{
    var history = await client.GetOrchestrationHistoryAsync(instanceId, token);
    var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
    return Results.Ok(history.Select(item => JsonSerializer.SerializeToElement(item, item.GetType(), options)));
});
app.MapPost("/orders/{instanceId}/decision", async (
    string instanceId, Decision decision, DurableTaskClient client, CancellationToken token) =>
{
    if (string.IsNullOrWhiteSpace(decision.ProposalId))
    {
        return Results.BadRequest("Proposal ID is required.");
    }
    await client.RaiseEventAsync(instanceId, "decision", decision, token);
    return Results.Accepted();
});

await app.RunAsync();
