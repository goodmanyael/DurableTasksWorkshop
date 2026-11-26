# Sources, provenance and compatibility

## Optional TypeScript preview evidence (2026-11-23)

The [optional track](../labs/typescript/README.md) uses `@microsoft/durabletask-js` and `@microsoft/durabletask-js-azuremanaged` **0.4.0**, both requiring Node 22+. The shared example requires **22.13+** for experimental built-in SQLite without a flag; validation used Node **22.23.5**. Install once with `npm ci` in `labs\typescript`, using its committed lock and configured package source.

API evidence came from those freshly installed package declarations/runtime and the official [Durable Task JS repository](https://github.com/microsoft/durabletask-js). The published 0.4.0 executor checks `Symbol.asyncIterator`; its `TOrchestrator` declaration still says `Generator`. The prepared runtime uses actual async generator scheduling with a narrow, documented registration type bridge, not a fake Durable engine. The CLI formats numeric SDK status enums as strings. Installed signatures establish managed connection-string builders, named orchestrator/activity registration, `callActivity`, `whenAll`, `whenAny`, timer cancellation, external events, history and retry policy.

The existing Aspire 13.6.5 model uses documented [`AddExecutable`](https://aspire.dev/reference/api/csharp/aspire.hosting/executableresourcebuilderextensions/methods/#addexecutable); no new integration package was added. All example code/outputs are authored synthetic material. Scripted specialist activity rows are not MAF TypeScript durable-agent sessions. SQLite idempotency is a one-machine example, not a general exactly-once model-service claim.

## Official durability and consistency references

Verified by retrieving the official pages on 2026-11-10:

| Reference | Course use |
|---|---|
| [Durable orchestrations: reliability](https://learn.microsoft.com/en-us/azure/durable-task/common/durable-task-orchestrations#reliability) | Event history, deterministic replay and reuse of recorded activity results |
| [Programming model: activities](https://learn.microsoft.com/en-us/azure/durable-task/common/programming-model-overview#activities) | At-least-once activity execution; idempotency when effects precede result recording |
| [Saga: potential data anomalies](https://learn.microsoft.com/en-us/azure/architecture/patterns/saga#potential-data-anomalies-in-sagas) | Local transactions do not imply isolation across services; semantic/business countermeasures |
| [Agent Framework Durable Extension](https://learn.microsoft.com/en-us/agent-framework/hosting/durable-extension) | Self-hosted `ConfigureDurableAgents`, imperative orchestration versus graph-based workflows, deployment compatibility and durable session boundaries |

The retrieved orchestration page was last updated 2026-08-14, the programming-model page 2026-10-13 and the saga page 2026-11-07. Page timestamps do not prove package compatibility. Package/API versions and actual command results belong in [implementation](implementation.md).

## Package policy

Restore the committed .NET package versions using the checkout's configured package sources:

```powershell
dotnet restore DurableAgentsWorkshop.slnx --locked-mode
```

Use pinned, verified package versions rather than an unqualified "latest." Record preview status and SDK requirements explicitly. Do not label a package/runtime combination supported merely because a different example compiled.

`scripts\Test-PackageVersions.ps1` checks the pinned runtime/test package versions against the configured package service. Source-branch documentation may describe APIs not yet present in a published package; use the tested versions here rather than assuming all current documentation applies.
