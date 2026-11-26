# Hands-on labs

Work from your own fork and clone. The five .NET labs take 110 minutes within the
180-minute course. The [TypeScript preview track](typescript/README.md) is optional.

| Lab | Time | Implement / observe |
|---|---:|---|
| [01 — Orchestration](lab-01-orchestration/README.md) | 25 min | SDK bootstrap, activities, fan-out and approval |
| [02 — Recovery](lab-02-recovery/README.md) | 20 min | Replay-safe deadline and worker restart |
| [03 — Stock consistency](lab-03-stock-consistency/README.md) | 20 min | Atomic reservation, exact approval and retry |
| [04 — Durable agents](lab-04-durable-agents/README.md) | 25 min | Durable session and recorded synthetic response |
| [05 — Agent workflows](lab-05-agent-workflows/README.md) | 20 min | Policy/Tone fan-out and Support draft |

Each lab has `start` and `solution` projects. Lab 1's starter is an HTTP API
without Durable Task dependencies; learners add the SDK and bootstrap. Labs 2–5
reuse prepared hosting and each has one unfinished workflow method. An untouched
starter fails honestly at its exercise; a solution is a working checkpoint.

## Before every lab

Complete [preflight](../docs/preflight.md). Keep the whole checkout because the
AppHosts and later projects use `shared`. Finish or cancel pending work before
switching labs. Use fresh business IDs for new operations, but the **same instance
ID** when recovering a pending operation.

<a id="run-with-aspire-optional-one-command-startup"></a>

## Run with Aspire (recommended)

From the repository root in a PowerShell 7 terminal:

```powershell
aspire start --apphost labs\lab-01-orchestration\start\AppHost\AppHost.csproj --isolated
```

Each starter, solution and sample has its own local AppHost. Its `AppHost\Program.cs`
contains the complete emulator setup, worker configuration and HTTP dashboard
actions; no shared Configure method hides the resource graph. It starts a private
emulator and an HTTP API/worker; wait until both are healthy. Open `worker` →
**Actions** for individual HTTP calls. Open its HTTP endpoint for Scalar, where you
can inspect and call the API with your own IDs. Action results show in the dashboard;
worker logs contain activity execution. The emulator's **dashboard** endpoint shows
DTS history. Scalar's assets are served locally, and its optional telemetry and
AI assistant are disabled for the workshop.

All .NET APIs call `AddServiceDefaults()` from `shared/Workshop.ServiceDefaults`.
The TypeScript hosts preload the equivalent Node OpenTelemetry configuration.
After calling an API, open Aspire **Structured logs** and **Traces** and select
`worker`. Durable Task SDK spans connect HTTP requests, orchestrations and activities;
structured SDK logs include instance IDs and correlate with those spans.
Health probes are excluded from traces. `Console.WriteLine` / `console.log` output
still belongs to **Console logs**, not **Structured logs**.

Dashboard-generated example IDs are fixed for the lifetime of that AppHost. Use
Scalar and a fresh ID for a second operation. A `202 Accepted` response means an
event or orchestration was dispatched, **not** that the business outcome succeeded;
poll status and inspect the output.

For code edits, finish pending work, save the edit and use worker **Rebuild**. For
recovery, do **not** rebuild or change code: stop/start **only worker** while the
AppHost and emulator remain running. The API is down while worker is stopped, but
the emulator dashboard remains available. Stopping the whole AppHost stops its
memory-backed emulator and may lose history.

The instructor pass-race AppHost also exposes `stock-consistency-demo` → **Run
twelve-engineer race**. Its result checks an inventory-local transaction, not DTS
recovery or a distributed ACID transaction.

<a id="parallel-learners-and-rehearsals"></a>

## Sharing a machine

Aspire allocates distinct ports, and each AppHost creates its own task hub and
state directory under `.workshop`. It supplies the worker's `DTS_CONNECTION`,
`WORKSHOP_STATE_DIR` and `WORKSHOP_DB` automatically. No external environment
variables are needed or read by the AppHost.

Keep the AppHost and emulator running throughout worker recovery so the restarted
worker uses the same hub and database. Starting a new AppHost creates a new run,
not a continuation of the old one. Different instance IDs alone do not isolate
workers consuming the same hub.

For **manual startup without Aspire**, choose unused emulator ports and a private
task hub with `scripts\Start-Emulator.ps1`, then set the worker's connection and
state paths as shown below. Do not stop another person's processes or containers.
After finishing your instances, stop only your own AppHost with
`aspire stop --apphost <your-AppHost-project>`.

## Manual API startup (optional)

If not using Aspire, start your own emulator using
`scripts\Start-Emulator.ps1`; see [preflight](../docs/preflight.md). Set the exact
private connection and state path in the API terminal:

```powershell
$env:DTS_CONNECTION = 'Endpoint=http://localhost:18080;TaskHub=default;Authentication=None'
$env:WORKSHOP_STATE_DIR = Join-Path (Get-Location).Path '.workshop\learner'
$env:ASPNETCORE_URLS = 'http://localhost:5000'
dotnet labs\lab-02-recovery\solution\bin\Debug\net10.0\Workshop.dll
```

Build the selected project first and choose an unused HTTP port. Open that address
for Scalar. Use the same connection and state paths when restarting the API. The
above is a Lab 2 solution example; select the appropriate DLL for your lab. Do not
run a second worker on the same hub.

<a id="dashboard-network-error"></a>

## If you get stuck

- **501 in Lab 1:** add the Durable Task packages and bootstrap as instructed.
- **NotImplementedException in Labs 2–5:** complete the indicated TODO, rebuild
  the worker and start a fresh operation.
- **Pending:** check worker and emulator health, the task hub and the instance's
  failure details. Do not attach a competing worker to the same hub.
- **CancelledOrTimedOut:** inspect that instance and use a new ID for a new attempt.
  Do not silently approve a replacement proposal.
- **OutOfStock:** confirmed orders consume stock. Do not delete the database while
  histories still reference it; follow the [instructor fallback](../docs/instructor.md#fallbacks-without-false-success).
- **Emulator dashboard network error:** check Docker and your exact container. Do
  not stop or remove unrelated containers. An emulator restart is not the worker-only
  recovery this workshop demonstrates.

## Validate

Run on the unmodified starters with a **separate private hub** and fresh state:

```powershell
dotnet build DurableAgentsWorkshop.slnx --no-restore
dotnet test tests\Workshop.Tests\Workshop.Tests.csproj --no-restore
.\scripts\Test-Labs.ps1
```

The validator checks starter failures and solution behavior. Its private allocation
must never be a learner's pending hub. After editing a starter, use the lab's own
checkpoint instead.

## Optional senior challenge lane

Outside the timed course, investigate expiry during worker downtime, replay-safe
versioning, and failure after an inventory commit but before the activity result is
recorded. Distinguish observed evidence from assumptions about production systems.
