# Runnable implementation and interfaces

## Story separation

Instructor code is **ConferenceTrip & PassBooking**, physically owned by
[TripWorkflow.cs](../samples/completed-workshop/TripWorkflow.cs) and
[local Program.cs](../samples/completed-workshop/Program.cs).
Learner code remains **WidgetOrder** in .NET Labs 1–5 / TS Labs 1–2.
Never project the learner solutions as concept demonstrations.
Lab 1 begins without Durable Task packages and teaches two SDK packages, local configuration and bootstrap;
Labs 2–5 keep prepared `shared\Hosting\Program.cs`. The sample explicitly removes that linked
startup and uses independent typed travel registrations. SeatInventory reuses only generic
SQLite primitives, with conference-pass stock and travel prices; it does not alias OrderWorkflow.

## Setup

Assume participants forked the repository and cloned their fork. Work at that clone's root,
in PowerShell 7, using machine-approved package sources and committed locks:

```powershell
dotnet restore DurableAgentsWorkshop.slnx --locked-mode
dotnet build DurableAgentsWorkshop.slnx --no-restore
dotnet test --no-restore
.\scripts\Test-PackageVersions.ps1
aspire start --apphost samples\completed-workshop\AppHost\AppHost.csproj --isolated
```

Or launch this local AppHost in your IDE. Use **worker → Actions** for the introductory
demo, the worker HTTP endpoint for Scalar, and **dts-emulator → dashboard** for history.
Host-generated private hub, ports, state and database are shared by the API and worker.
For students use [their lab's local AppHost](../labs/README.md#run-with-aspire-recommended),
not the instructor sample. [Preflight](preflight.md) lists pinned packages and prerequisites.
No paid model endpoint or Azure subscription is needed.

## Choose your AI provider (Offline Scripted or GitHub Copilot)

The shared [provider factory](../shared/Workshop.Common/WorkshopAiProvider.cs) registers
Support/Policy/Tone in Labs 2–5 and TravelConcierge/Compliance/Finance in the completed
sample. The default `scripted` uses existing deterministic chat clients, offline.
For live agents, [install Copilot CLI](preflight.md#6-optional-install-and-authenticate-github-copilot-cli),
verify `copilot --version` and `gh auth status`, and complete Copilot CLI sign-in.
Your existing GitHub Copilot license is used; no Foundry or Azure subscription is needed.

```powershell
$env:WORKSHOP_AI_PROVIDER = 'copilot'
# Optional: $env:WORKSHOP_COPILOT_MODEL = '<available-model-id>'
aspire start --apphost samples\completed-workshop\AppHost\AppHost.csproj --isolated
```

Set `$env:WORKSHOP_AI_PROVIDER = 'scripted'` to return offline. Unset/empty selects scripted;
unknown values throw `ArgumentException`. Lab 4/5 and sample AppHosts forward both variables.
Restart the AppHost after changing settings and use fresh session/instance IDs when switching.

The pinned `Microsoft.Agents.AI.GitHub.Copilot` **1.23.0** uses `GitHub.Copilot.SDK` **1.0.14**.
One host-owned `CopilotClient` is disposed with the host. A `DelegatingAIAgent` records
successful non-streaming and streaming turns in the same inventory evidence stores.
These agents only draft from prompt context: an empty `AvailableTools` allowlist disables
CLI tools, and `OnPermissionRequest` immediately rejects every permission request.
The adapter preserves both restrictions when creating or resuming Copilot sessions.
The inner Copilot agent persists its session ID; durable registrations therefore use
`DurableAgentHistoryReplayMode.CurrentRequestOnly` with provider key `workshop.copilot.v1`.
Keep Copilot runtime state across worker restarts; deleting that state cannot be repaired
from DTS alone. Evidence counts user messages in the current request, not Copilot's full
runtime history. Interrupted calls may repeat before checkpointing.

Live mode sends prompts/replies to Copilot and stores local evidence: use synthetic data.
It changes draft wording, not business inventory or exact human approval requirements.
Automated scripted text/turn-count checks must run with `WORKSHOP_AI_PROVIDER=scripted`.

## Ordinary orchestration first

The naive API shows CheckEligibility → FlightEstimate (`$680.00 USD`) →
HotelEstimate (`3 nights @ $220/night`) and holds the manager wait in memory.
Restarting worker loses it; restarting the same trip repeats the methods without a DTS
instance. Both versions use the same synthetic activity implementations.

The durable API runs TripBasics: eligibility first, then `Task.WhenAll` schedules both estimates
before either finishes. The immutable budget status has proposal ID `trip-budget-<tripId>`.
Manager approval/cancellation races a durable timer at `context.CurrentUtcDateTime.AddMinutes(3)`.
This act has **no inventory effects**. Runtime Completed may mean declined, mismatch or timeout.

Start the trip, **Stop/Start only worker**, then approve the same instance and proposal.
Compare its activity schedules in history before and after the restart.
Do this promptly; the three-minute live observation is shorter than the teaching block.
Do not edit pending code, restart emulator or delete SQLite to simulate worker recovery.

## Atomic inventory and exact human approval

The inventory API uses actual HoldSeat/ConfirmSeat/ReleaseSeat activities, not student
Reserve/Confirm/Release orchestration code.
The pass store starts with **three conference passes at 45,000 cents each**.
Flight + hotel budget is 134,000 cents; a one-pass immutable proposal totals 179,000 cents.
The manager authorizes this exact pass/budget proposal, never a later agent reply.

SQLite immediate transactions atomically reserve available quantity, save the proposal,
and save an idempotent result. Confirm compares complete stored contents and manager proposal
identity, checks approval, active hold and both deadlines. Release is idempotent on decline,
mismatch, cooperative cancellation, timeout or workflow failure. Expiry is reclaimed on the
next store operation, not a background sweeper. A dead worker cannot compensate promptly.

Generic storage keys are `reserve:<tripId>:v1`, `confirm:<tripId>:v1`, `release:<tripId>:v1`,
bound to immutable fingerprints. Hold retry reuses the same reservation without decrementing
again; expired/released holds do not recreate availability promises. A deliberate new attempt
requires a new ID, proposal and approval. Hold duration (three minutes) and price validity
(ten minutes) are distinct; fake-clock tests also use shorter price validity.

For a manual retry demonstration, configure `WORKSHOP_FAIL_AFTER_COMMIT=reserve:<tripId>`
before starting the worker, then start that fresh inventory trip. Inspect history and
reservation evidence, cancel it, and verify release and restored stock. This is
inventory-owned atomicity, not global ACID or exactly-once provider/tool execution.

The [pass race](../samples/order-stock-consistency/README.md) allocates two passes to a team,
then twelve engineers concurrently compete for the LAST pass; exactly one succeeds.

## Durable travel agents

`POST /chat/{sessionKey}` records “I am flying from TLV with dietary restriction vegetarian”.
Stop/Start only worker; post “What airport and meal note did I give you?” to the same key.
The same durable TravelConcierge session retains both user messages.
The local `sessions\<key>.json` stores an opaque address, not the conversation.

Starting a trip with `stage=ai` uses the extension's `context.GetAgent("TravelConcierge")` boundary to explain
the immutable pass/budget proposal; it neither mutates nor approves it. Stop/Start worker,
then cancel the same instance and compare evidence to check for extra provider calls on
replay of the recorded explanation. If it already timed out, inspect its original outcome
and stock rather than creating a replacement.

`POST /exceptions/{ticketId}` schedules Compliance and Finance concurrently with separate durable sessions,
joins their findings, then invokes TravelConcierge for a cancelled-flight rebooking exception.
Terminal custom status is **DraftReady**, evidence delta is three calls, inventory is unchanged.
No automatic booking, message, payout or approval. A second exception can compare fixed templates.
These are genuine durable-agent calls with a synthetic provider, not model-quality evaluation.
An uncheckpointed provider call may repeat. Student Support/Policy/Tone behavior stays intact.

## Instructor API

Follow the [instructor sample guide](../samples/completed-workshop/README.md) for the
Scalar routes and dashboard commands. The HTTP API and durable worker run in the same
process. Stop only that worker for recovery; keep the emulator and its history alive.
Use unique business/session IDs and inspect the terminal outcome: HTTP dispatch success
is not workflow completion. Never force-terminate expecting `finally` cleanup.

## Repeatable validation and cleanup

```powershell
dotnet restore --locked-mode
dotnet build --no-restore
dotnet test --no-restore
npm --prefix labs\typescript run check
npm --prefix labs\typescript run build
npm --prefix labs\typescript test
.\scripts\Test-PackageVersions.ps1
.\scripts\Test-Labs.ps1
.\scripts\Test-TypeScriptLabs.ps1
```

The .NET integration validator uses the Lab 5 **WidgetOrder** solution as its baseline,
then validates all untouched starters/solutions. It never uses ConferenceTrip as a surrogate
for student acceptance. TS validation tests unchanged WidgetOrder Labs 1–2, then separately
tests ConferenceTrip pass retry/recovery/decline/expiry.
Use separate fresh validation hubs/state, never pending classroom histories.
Live sample dashboard commands are additional evidence, not replaced by unit tests.

Finish/cancel outstanding work and retain evidence. Stop only your owned AppHost:

```powershell
aspire stop --apphost samples\completed-workshop\AppHost\AppHost.csproj
```

Manual path: stop only your worker, then remove only your named emulator after recovery work.
Do not point old DTS histories at fresh empty business databases. Repeat delivery with a new
private allocation. The emulator's in-memory history survives worker replacement, not emulator
restart. Production identity, authorization, persistence, versioning, retention and monitoring
remain explicit discussion topics, not certified classroom guarantees.
