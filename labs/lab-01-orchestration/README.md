# Lab 1 — Build your first Durable Task application

**Time:** 25 minutes: naive loss (5), packages/configuration/workflow/bootstrap (8),
durable approval and history (12). Work from your fork's repository root after
[preflight](../../docs/preflight.md).

The starter is an ASP.NET Core API with OpenAPI and Scalar already installed. It does
**not** contain the Durable Task SDK or worker/client registration: you add those.
It references `Workshop.ServiceDefaults` so HTTP traces and structured logs are
exported to Aspire from the start; this does not supply the Durable Task bootstrap.
The naive API and the durable activities share the synthetic Validate, Price and Delivery
methods in [Api.cs](Api.cs). No inventory is reserved or purchased.

<a id="setup"></a>

## 1. Lose an in-memory order

Start this lab's AppHost:

```powershell
aspire start --apphost labs\lab-01-orchestration\start\AppHost\AppHost.csproj --isolated
```

In the Aspire dashboard select **worker → Actions → 1. Start naive order** and
**2. Inspect naive order**. The order is waiting for approval in the API process.
Stop and start **only worker**, then inspect again: the 404 is expected because the
order existed only in memory. Start it again to repeat Validate, Price and Delivery.
Keep the emulator and AppHost running.

The **3. Start durable order** action returns 501 until you implement this exercise.
Opening the worker HTTP endpoint takes you to Scalar, where the naive endpoints can
also be called directly.

## 2. Add Durable Task packages and configuration

Stop worker before changing/building code; keep the AppHost and emulator running.
From the repository root:

```powershell
dotnet add labs\lab-01-orchestration\start\Lab01.Start.csproj package Microsoft.DurableTask.Worker.AzureManaged --version 1.28.0
dotnet add labs\lab-01-orchestration\start\Lab01.Start.csproj package Microsoft.DurableTask.Client.AzureManaged --version 1.28.0
```

The worker executes activities and orchestrations; the client starts instances,
reads their status and sends events. The Web SDK already provides hosting and JSON
configuration. Use your machine-approved package source.

Replace the empty `start/appsettings.json` with:

```json
{
  "DurableTask": {
    "ConnectionString": "Endpoint=http://localhost:18080;TaskHub=default;Authentication=None"
  }
}
```

That connection is for a manual local emulator. Aspire injects its own private
`DTS_CONNECTION`, which takes precedence. `Authentication=None` is not production
configuration.

## 3. Implement the orchestration

Replace `start/OrderWorkflow.cs` with:

```csharp
using Microsoft.DurableTask;

namespace Workshop;

public sealed record OrderRequest(string OrderId);
public sealed record Decision(string ProposalId, bool Approve);

public static class OrderWorkflow
{
    public static async Task<string> BasicsAsync(TaskOrchestrationContext context, OrderRequest request)
    {
        await context.CallActivityAsync<string>("Validate", request);
        var price = context.CallActivityAsync<string>("Price", request);
        var delivery = context.CallActivityAsync<string>("Delivery", request);
        var results = await Task.WhenAll(price, delivery);
        var proposalId = $"basic-{request.OrderId}";
        context.SetCustomStatus(new { phase = "AwaitingApproval", proposalId, results });
        using var timerCancellation = new CancellationTokenSource();
        var decision = context.WaitForExternalEvent<Decision>("decision");
        var timeout = context.CreateTimer(context.CurrentUtcDateTime.AddMinutes(3), timerCancellation.Token);
        var winner = await Task.WhenAny(decision, timeout);
        if (winner != decision)
        {
            return "CancelledOrTimedOut";
        }
        timerCancellation.Cancel();
        var answer = await decision;
        return answer.ProposalId != proposalId ? "ProposalMismatch" :
            answer.Approve ? "Approved (no inventory effects in basics)" : "Declined";
    }
}
```

Validate completes first; Price and Delivery are scheduled before either is awaited.
The exact proposal ID is visible in custom status. Use the replay-safe
`CurrentUtcDateTime` for the deadline, not the wall clock, and cancel the losing timer.
The orchestration coordinates activities; it does not read the console or perform I/O.

## 4. Register the worker and HTTP endpoints

Replace `start/Program.cs` with:

```csharp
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
```

Rebuild and start worker in Aspire. The API and worker run in the same process;
HTTP requests use the registered client to communicate with the scheduler.

## 5. Observe durable recovery

Select **3. Start durable order**, then **4. Inspect durable order** until custom
status says `AwaitingApproval`. Stop and start only worker. Inspect the same order,
then select **5. Approve durable order** and inspect its completed business output.
The three-minute deadline keeps the live demonstration short.

Open the worker URL and call `GET /orders/{instanceId}/history` in Scalar. There should
be one Validate, one Price and one Delivery schedule; restarting the worker does not
schedule them again. A Completed runtime status alone does not mean Approved: inspect
the output and distinguish decline, mismatch and timeout.

If you are stuck, launch the [solution AppHost](solution/AppHost/AppHost.csproj) with a
fresh private emulator allocation. Do not mix pending histories with changed code.
Stop your AppHost when finished:

```powershell
aspire stop --apphost labs\lab-01-orchestration\start\AppHost\AppHost.csproj
```
