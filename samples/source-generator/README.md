# Durable Task source generator — instructor sample

The same ConferenceTrip estimate as the other demos (eligibility → flight + hotel in parallel),
written with **class-based tasks** and the
[`Microsoft.DurableTask.Generators`](https://github.com/microsoft/durabletask-dotnet) source generator.
The generator reads your `[DurableTask]` classes at compile time and writes typed extension methods,
so you never type an orchestration or activity name as a string.

| Without the generator (Lab 1 style) | With the generator (this sample) |
|---|---|
| `registry.AddOrchestratorFunc<OrderRequest, string>("Basics", ...)` once per task | `registry.AddAllGeneratedTasks()` |
| `client.ScheduleNewOrchestrationInstanceAsync("Basics", input, options)` | `client.ScheduleNewEstimateTripInstanceAsync(input, options)` |
| `context.CallActivityAsync<decimal>("EstimateFlight", input)` | `context.CallEstimateFlightAsync(input)` |
| A typo or wrong input type fails **at runtime** | A typo or wrong input type fails **at compile time** |

## Run it

```powershell
aspire start --apphost samples\source-generator\AppHost\AppHost.csproj --isolated
```

In the Aspire dashboard, on **worker → Actions**:

1. **Start trip estimate** — Seattle, 3 nights.
2. **Inspect trip estimate** — `Completed`, flight 680 + hotel 660 = 1340.
3. **Start ineligible trip (30 nights)**.
4. **Inspect ineligible trip** — `eligible: false`; the estimate activities never ran.

Open the **worker** HTTP endpoint for Scalar (`POST /trips/{tripId}` with a JSON body such as
`{ "destination": "Paris", "nights": 2 }`, then `GET /trips/trip-{tripId}`).
**Structured logs** show the `ILogger` messages from each activity, and **Traces** show
HTTP → `EstimateTrip` → `CheckEligibility` → `EstimateFlight` / `EstimateHotel`.
The **dts-emulator → dashboard** endpoint shows the same orchestration history as every other lab.

Stop it with `aspire stop --apphost samples\source-generator\AppHost\AppHost.csproj`.

## Use the generator in your own project — step by step

### 1. Add the package

```powershell
dotnet add package Microsoft.DurableTask.Generators --version 1.0.0
```

It is compile-time only, so mark it private (see [TripSourceGenerator.csproj](TripSourceGenerator.csproj)):

```xml
<PackageReference Include="Microsoft.DurableTask.Generators" Version="1.0.0" PrivateAssets="all" />
```

You still need the normal runtime packages (`Microsoft.DurableTask.Worker.AzureManaged` and
`Microsoft.DurableTask.Client.AzureManaged`).

### 2. Write each task as a class and mark it with `[DurableTask]`

Orchestrators derive from `TaskOrchestrator<TInput, TOutput>`; activities derive from
`TaskActivity<TInput, TOutput>`. See [TripTasks.cs](TripTasks.cs):

```csharp
[DurableTask(nameof(EstimateFlight))]
public sealed class EstimateFlight(ILogger<EstimateFlight> logger) : TaskActivity<TripRequest, decimal>
{
    public override Task<decimal> RunAsync(TaskActivityContext context, TripRequest input)
    {
        ...
    }
}
```

- The string in `[DurableTask("...")]` is the name stored in orchestration history.
  `nameof(...)` keeps it equal to the class name.
- Activity classes are created through dependency injection, so the constructor can ask for
  `ILogger<T>`, `HttpClient`, repositories and other registered services.
- Orchestrator rules do not change: keep `RunAsync` deterministic and do I/O only in activities.

### 3. Register every task with one line

```csharp
builder.Services.AddDurableTaskWorker(worker =>
{
    worker.UseDurableTaskScheduler(connection);
    worker.AddTasks(registry => registry.AddAllGeneratedTasks());
});
```

A new `[DurableTask]` class is registered automatically the next time you build.

### 4. Call the generated, typed methods

From an API endpoint (the client) — see [Program.cs](Program.cs):

```csharp
var instanceId = await client.ScheduleNewEstimateTripInstanceAsync(
    new TripRequest(tripId, details.Destination, details.Nights),
    new StartOrchestrationOptions { InstanceId = $"trip-{tripId}" });
```

From inside an orchestrator:

```csharp
var eligible = await context.CallCheckEligibilityAsync(input);
var flight = context.CallEstimateFlightAsync(input);
var hotel = context.CallEstimateHotelAsync(input);
await Task.WhenAll(flight, hotel);
```

The return types (`bool`, `decimal`) come from the activity's `TOutput`, so no `<T>` is needed.
For an orchestrator, the generator also emits `context.Call<Name>Async(...)` to run it as a sub-orchestration.

The generated methods live in the `Microsoft.DurableTask` namespace, so keep
`using Microsoft.DurableTask;` in files that call them.

## See the generated code

Any of these works:

- **Visual Studio:** Solution Explorer → `TripSourceGenerator` → **Dependencies → Analyzers →
  Microsoft.DurableTask.Generators → DurableTaskSourceGenerator → GeneratedDurableTaskExtensions.cs**.
- **VS / VS Code / Rider:** put the cursor on `CallEstimateFlightAsync` and press **F12** (Go to Definition).
- **On disk:** this project sets `<EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>`, so after
  `dotnet build` open
  `obj\Debug\net10.0\generated\Microsoft.DurableTask.Generators\Microsoft.DurableTask.Generators.DurableTaskSourceGenerator\GeneratedDurableTaskExtensions.cs`.

It is plain C#; for example:

```csharp
public static Task<decimal> CallEstimateFlightAsync(this TaskOrchestrationContext ctx, TripSourceGenerator.TripRequest input, TaskOptions? options = null)
{
    return ctx.CallActivityAsync<decimal>("EstimateFlight", input, options);
}

internal static DurableTaskRegistry AddAllGeneratedTasks(this DurableTaskRegistry builder)
{
    builder.AddOrchestrator<TripSourceGenerator.EstimateTrip>();
    builder.AddActivity<TripSourceGenerator.CheckEligibility>();
    builder.AddActivity<TripSourceGenerator.EstimateFlight>();
    builder.AddActivity<TripSourceGenerator.EstimateHotel>();
    return builder;
}
```

## Try it live (2 minutes)

1. In [TripTasks.cs](TripTasks.cs), add a new activity:

   ```csharp
   [DurableTask(nameof(EstimateTaxi))]
   public sealed class EstimateTaxi : TaskActivity<TripRequest, decimal>
   {
       public override Task<decimal> RunAsync(TaskActivityContext context, TripRequest input)
       {
           return Task.FromResult(45m);
       }
   }
   ```

2. Type `context.CallEstimateTaxi` inside `EstimateTrip.RunAsync` — IntelliSense offers
   `CallEstimateTaxiAsync` immediately, before any build. Add it to the total.
3. Pass the wrong argument (for example a `string`): the editor shows a compile error instead of a
   runtime deserialization failure.
4. Use **worker → Rebuild** in the Aspire dashboard and run the actions again. You did not touch
   `Program.cs`; `AddAllGeneratedTasks()` picked up the new activity.

## Things to know

- **Renaming changes history names.** If you rename a class while instances are in flight and use
  `nameof`, the registered name changes and those instances can no longer find the old task.
  For long-running workflows, use a fixed string, e.g. `[DurableTask("EstimateFlight")]`.
- `AddAllGeneratedTasks()` is `internal`: it registers the tasks of the project that contains them.
  Put tasks and the worker registration in the same project (as here).
- The generator only sees **class-based** tasks. Lambda registrations such as
  `AddActivityFunc(...)` still work alongside it but get no generated methods.
- Package `1.0.0` is the stable release used here; `2.x` previews add Azure Functions detection
  (`DurableTaskGeneratorProjectType`) and are not needed for a Durable Task Scheduler worker.
