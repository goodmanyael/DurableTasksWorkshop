# Durable Tasks Workshop

**Before you start:** We assume you have forked the workshop repository and cloned **your fork**, so you can commit and push your lab changes to your own repository. Work from that clone's repository root. If your account cannot fork this private repository, ask the instructor for access before class.

Private work in progress for **Durable Agents and Durable Agent Workflows in .NET**, an AI NEXT hands-on course.

**Instructor / learner separation:** project [ConferenceTrip & PassBooking demos](samples/README.md), not the students' answers. Learners practice **WidgetOrder** in .NET Labs 1–5 and TS Labs 1–2: OrderWorkflow, Validate/Price/Delivery, widget reservations and Support/Policy/Tone stay unchanged.

**Optional preview track:** [two TypeScript labs](labs/typescript/README.md) and a [ConferenceTrip recovery demo](samples/typescript-order-recovery/README.md), using real Durable Task JS SDKs 0.4.0 / Node 22+. These are outside the core timetable; scripted specialist activities are not a MAF TypeScript durable-agent entity integration.

**One course, 180 minutes, delivered twice.** Instructor: lose a ConferenceTrip manager wait, then make it durable. Students transfer the primitives to WidgetOrder. Add atomic pass/widget holds, durable sessions and specialist coordination afterward. The local examples need no paid model endpoint or Azure subscription.

## Start here

| Material | Purpose |
|---|---|
| [Lab folders](labs/README.md) | Five timed labs, each with independently buildable `start` and `solution` projects |
| [Runnable samples](samples/README.md) | Distinct ConferenceTrip, conference pass race and TS travel demonstrations |
| [HTML slide deck](presentations/durable-agents.html) | Offline slides; arrows navigate, N toggles speaker notes |
| [Preflight](docs/preflight.md) | Prepare the machine before class; understand local state boundaries |
| [Learner course](docs/course.md) | Timed tasks, checkpoints and visible success criteria |
| [Concept primers](docs/concepts.md) | Replay, inventory consistency and safe AI boundaries |
| [Implementation guide](docs/implementation.md) | Exact commands, code locations and runtime configuration |
| [Instructor guide](docs/instructor.md) | Speaker notes, facilitation and recovery fallbacks |
| [Sources and provenance](docs/sources.md) | Official references, compatibility and reuse boundaries |

The implementation guide distinguishes executable labs from conceptual production guidance. A scripted provider exercises the agent integration without claiming to measure model quality.

**Recommended startup:** each starter, solution and sample has a [local AppHost](labs/README.md#run-with-aspire-recommended) with its own dashboard actions. From the repository root in a fresh PowerShell 7 terminal:

```powershell
aspire start --apphost labs\lab-01-orchestration\start\AppHost\AppHost.csproj --isolated
```

Or launch that local AppHost project in your IDE. Open **worker → Actions** for simple HTTP calls, or the worker endpoint for Scalar. Inspect returned status and history; the `dts-emulator` dashboard also shows orchestration history.

The 180 minutes include 110 lab minutes and a 10-minute break. Lab 1 starts with a web API but no Durable Task SDK: learners add the SDK, write local JSON and bootstrap the worker and client, then convert the naive workflow to DTS. Labs 2–5 retain prepared hosting. Lab 1/2 estimates have no inventory effects; reservation safety and durable AI sessions come later. Every starter compiles; use its matching `solution\AppHost` for a checkpoint.

## Repository layout

```text
labs/
  lab-01-orchestration/       README.md + start/ + solution/
  lab-02-recovery/            README.md + start/ + solution/
  lab-03-stock-consistency/   README.md + start/ + solution/
  lab-04-durable-agents/      README.md + start/ + solution/
  lab-05-agent-workflows/     README.md + start/ + solution/
samples/
  completed-workshop/         Independent ConferenceTrip / PassBooking worker
  order-stock-consistency/    Conference pass race + durable trip scenario (legacy path)
  source-generator/           Class-based tasks + Durable Task source generator
  typescript-order-recovery/  Independent TS TripWorkflow (legacy path)
shared/
  Workshop.Common/           Contracts, inventory and scripted provider
  Hosting/                   Learner-only linked registration (Labs 2–5); samples own travel startup
  AppHost/                   Typed dashboard action helpers (compiled into each local AppHost)
  Workshop.AppHost.props      Shared Aspire 13.6.5 build settings
presentations/
  durable-agents.html         Self-contained, no CDN dependency
docs/                        Course, concepts, instructor and CLI guide
scripts/                     Emulator, integration and package checks
tests/Workshop.Tests/        Inventory invariants
DurableAgentsWorkshop.slnx    All 31 projects, including 17 local AppHosts
```

From the repository root, restore/build using the configured, machine-approved package sources:

```powershell
dotnet restore DurableAgentsWorkshop.slnx --locked-mode
dotnet build DurableAgentsWorkshop.slnx --no-restore
dotnet test tests\Workshop.Tests\Workshop.Tests.csproj --no-restore
.\scripts\Test-PackageVersions.ps1
.\scripts\Test-Labs.ps1
```

Start with [Lab 1's local Aspire setup](labs/lab-01-orchestration/README.md#setup). Dashboard actions run the scenarios against the host's worker and private emulator. On a shared machine, use [private settings](labs/README.md#sharing-a-machine): different instance IDs do not isolate workers on one hub. Validation uses a separate private hub, never a learner's pending history. Run `Test-Labs.ps1` on unmodified starters; after your edits, use tests and each lab's observations.

## The promise we do and do not make

DTS history can reconstruct workflow progress after a **worker** stops. Activities can execute again if their result was not recorded. Business idempotency belongs to the inventory/tool owner; a durable orchestration is not an ACID transaction spanning its activities.

An inventory hold must be obtained atomically, have an expiry, and be validated and consumed atomically at confirmation. Checking stock twice is not a reservation. Approval authorizes an exact immutable proposal, not whatever a model produces next.

The local emulator is not a production persistence guarantee. Keep it running during worker-restart exercises, and keep the inventory store intact. Read the [known limitations](docs/instructor.md#known-limitations-and-production-discussion) before teaching recovery.

## License

[MIT](LICENSE)
