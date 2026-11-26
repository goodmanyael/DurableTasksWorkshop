# Preflight: complete before class

The classroom uses local sample data and a scripted AI provider. You do not need an Azure subscription or paid model service, but you do need .NET and a working local scheduler/emulator.

## Machine checklist

The [optional TypeScript track](../labs/typescript/README.md) needs Node 22.13+, one `npm ci` in its shared workspace and a TypeScript build. It is not a prerequisite for the .NET course.

- Use the SDK selected by `global.json` (.NET 10.0.403 or a compatible 10.0.4xx patch) and the pinned package versions in the [implementation guide](implementation.md).
- Have Git, PowerShell 7 (`pwsh`) and Docker running Linux containers for the local DTS emulator. The scripts use `Invoke-WebRequest -NoProxy` from PowerShell 7; Windows PowerShell 5.1 is not the supported script host. Ensure the container engine is running before class.
- Recommended: follow [Lab 1 step 1](../labs/lab-01-orchestration/README.md#1-lose-an-in-memory-order). Use the Aspire CLI (`aspire start --apphost <local-project> --isolated`) or launch that project in your IDE. The starter API supports the naive action; its durable endpoint returns package/bootstrap guidance until you complete Lab 1.
- Obtain the private course files through the instructor-provided access path. Do not assume a public repository exists.
- Run the restore, build and tests below, then test the naive action (or a durable order using Lab 1's solution). Preserve the starter without Durable Task packages for the hands-on installation exercise. If a prerequisite fails, bring its output to the instructor.
- Download the emulator image before class when permitted; your machine may require an approved container-image mirror.
- No port configuration is needed with Aspire. For manual startup, choose unused local ports. Do not stop another user's process to free a port.
- Aspire assigns private ports/hub/state. Manual defaults use 18080 for gRPC and 18082 for the dashboard; on a shared machine use [private settings](../labs/README.md#sharing-a-machine). Run integration checks with a separate hub/database, not your active lab's settings. Different IDs alone do not isolate workers on one queue.
- Allow the entire 180 minutes, including the break at minutes 75–85.

## Restore packages before class

At the repository root:

```powershell
dotnet restore DurableAgentsWorkshop.slnx --locked-mode
dotnet build DurableAgentsWorkshop.slnx --no-restore
dotnet test DurableAgentsWorkshop.slnx --no-restore
```

Use the checkout's configured, machine-approved package sources. If authentication fails, bring the error to the instructor rather than changing registries. The retained source configuration may require access specific to your environment; setup on an unaffiliated clean machine has not been verified. SDK and container-image access are separate prerequisites. No npm installation is needed for the core .NET labs.

Root restore prepares the AppHosts, solutions, Labs 2–5 and the Lab 1 starter's
web API dependencies. It does **not** add the Durable Task SDK to that starter.
Learners run two explicit `dotnet add` commands during Lab 1, then write its
local configuration/bootstrap.

## Keep these identities and state locations

| Value | Why you need it |
|---|---|
| Scheduler endpoint and task hub | The restarted worker/client must reconnect to the same execution history |
| Orchestration instance ID | Query and signal existing work instead of starting another workflow |
| Durable agent session ID | Continue the supported session rather than creating a replacement conversation |
| Business operation key | Deduplicate the same external effect after an uncertain result |
| Reservation/proposal IDs and deadlines | Inspect exactly what approval authorizes and when it expires |
| Inventory database/state path | Business state must survive the worker restart independently of process memory |

Use one private lab directory per learner and synthetic identifiers. Do not share stores between unrelated classroom runs. Follow the guide's reset instructions only after all of your own instances have finished; never erase state while demonstrating recovery.

## Pre-class pass criteria

You can restore/build, run tests, start the local scheduler and complete an order and scripted AI run. You can identify your worker before stopping it.

If setup is blocked, use the [instructor's alternatives](instructor.md#fallbacks-without-false-success): follow a partner's running instance or walk through the prepared code. Return to your own recovery run when setup is working.
