# Optional TypeScript preview track

These two labs and the completed ConferenceTrip example are outside the core
three-hour workshop. They use the Durable Task JavaScript SDK, not a simulated
scheduler. The example's specialists are scripted activities, not durable Agent
Framework sessions.

| Material | Focus |
|---|---|
| [Lab 1](lab-01-orchestration/README.md) | Orchestration, activities and approval |
| [Lab 2](lab-02-recovery/README.md) | Replay-safe deadline and worker recovery |
| [Completed example](../../samples/typescript-order-recovery/README.md) | Conference pass inventory and scripted travel drafts |

## Compatibility and one shared install

Use Node.js **22.13 or later**. The pinned Durable Task JS SDK is preview 0.4.0;
`node:sqlite` may display an experimental warning. From the repository root:

```powershell
node --version
Set-Location labs\typescript
npm ci
npm run check
npm run build
npm test
Set-Location ..\..
dotnet build DurableAgentsWorkshop.slnx --no-restore
```

The committed npm configuration uses the Microsoft package proxy. Install once in
`labs\typescript`; the build covers both labs and the sample. After editing a
workflow, stop its worker, run `npm run check` and `npm run build`, then start it
again. Aspire does not build the TypeScript for you.

## Aspire and the API

From the repository root; the AppHost supplies its own connection automatically:

```powershell
aspire start --apphost labs\typescript\lab-01-orchestration\start\AppHost\AppHost.csproj --isolated
```

Wait for the emulator and worker to be healthy. Open the worker's HTTP endpoint for
Scalar, or use its numbered HTTP actions. The untouched Lab 1 starter serves the
naive API but returns `501` when a durable order is started until the exercise is
implemented. Use unique IDs for separate orders.

Each AppHost preloads `shared/telemetry.ts` (compiled to JavaScript) before Express
and the Durable Task SDK and supplies the dashboard OTLP endpoint automatically.
Use Aspire **Structured logs** for SDK events and their instance IDs, and **Traces**
for HTTP requests, orchestrations and activities. Health probes are excluded.
For manual startup with a standalone OTLP collector, set `OTEL_EXPORTER_OTLP_ENDPOINT`
to its gRPC endpoint and preload the compiled telemetry module with Node's `--import`
option before the workflow entry point. Without a collector, console logging remains
available and no telemetry is exported.

For recovery, stop/start only `worker`, leaving the AppHost and `dts-emulator`
running. Restarting the local emulator loses its in-memory history. Stop the AppHost
after finishing all pending work.

## API pattern

The TypeScript order API exposes `POST /naive/orders/{id}`,
`GET /naive/orders/{id}`, `POST /orders/{id}`, `GET /orders/{id}`,
`GET /orders/{id}/history` and `POST /orders/{id}/decision`. Scalar displays
example request bodies. Copy the exact `proposalKey` from the status into the
decision; a dispatched event is not a completed business outcome.

The SDK uses async generators (`async function*`, `yield`, `yield*`) in this preview
release. Its type declaration still describes synchronous generators, so the runtime
uses a narrow registration cast. Do not put wall-clock time, network calls, file
access or ordinary asynchronous work directly in the orchestrator. Use durable
activities, events, timers and `ctx.currentUtcDateTime`.
