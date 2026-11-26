# Instructor and speaker guide

## Course framing

Deliver the same 180-minute course twice, with **distinct stories**. Project ConferenceTrip &
PassBooking from samples; students implement WidgetOrder in their labs. Do not show the exact
lab solution while teaching a primer. Begin with a lost manager wait, then add durable travel
estimates, pass safety and travel agents; learners transfer those concepts to widgets.

## Five instructor acts — ConferenceTrip only

Launch `samples\completed-workshop\AppHost\AppHost.csproj` via Aspire/IDE, not a lab solution.
Use worker Actions and Scalar, and the emulator dashboard for history. The code is actual
TripWorkflow and travel activity registrations, independent of student OrderWorkflow.

| Act / primer | Projector story / commands | Evidence / student transfer |
|---|---|---|
| 1 · 10–20 | Start and inspect the naive trip in worker Actions, restart worker, and inspect it again; then start a durable trip | Eligibility then concurrent estimates; learners build Validate/Price/Delivery and install SDK/bootstrap |
| 2 · 45–55 | Inspect the durable trip; Stop/Start worker; approve the same trip | Same trip, immutable budget, replay-safe 3-minute deadline and three schedules; learners recover WidgetOrder |
| 3 · 85–95 | Three passes; team takes two; twelve engineers race for LAST pass in pass-race AppHost; use Scalar for hold/approve/cancel/mismatch | Atomic HoldSeat/ConfirmSeat/ReleaseSeat; one winner, expiry vs price; learners reserve widgets |
| 4 · 115–125 | TravelConcierge: TLV / vegetarian, restart worker, recall; explain immutable pass/budget then restart/cancel | Durable session and zero extra calls on recorded-result replay; learners implement Support turn |
| 5 · brief intro before 150–170 | Compliance + Finance → TravelConcierge for cancelled-flight rebooking | DraftReady / three recorded calls / no booking or payout; learners implement Policy/Tone → Support |

The [TS ConferenceTrip](../samples/typescript-order-recovery/README.md) is optional:
real JS orchestration and travel activities, explicitly not durable MAF sessions.
Keep core 21-slide / 180-minute / 110-lab-minute timetable unchanged.

The source agenda covers more failure scenarios than a beginner can implement from scratch in three hours. Use prepared inventory infrastructure and checkpoints; reserve the four failure windows as teaching lenses, not four additional applications.

The reference workshops contribute the format: short primers, timed tasks, visible outcomes, takeaway questions and speaker notes. Open [the self-contained HTML deck](../presentations/durable-agents.html) directly in a browser: arrows/PageUp/PageDown navigate, Home/End jump, **N** toggles speaker notes, **A** shows all slides, and Theme switches light/dark. The jump selector and buttons also work; print renders all slides. No CDN or network service is needed to present.

## Folder-based teaching checkpoints

Use the [lab index](../labs/README.md). Each lab has local `start\AppHost` and `solution\AppHost` projects. Aspire starts that folder's HTTP API/worker and private emulator; use **worker → Actions** for individual calls and Scalar to inspect status, history and exact approvals. Keep one worker per hub and finish pending work before switching code/folders.

| Lab | Starter task | Prepared checkpoint |
|---|---|---|
| 1 | Naive process loss → full durable order | `lab-01-solution` |
| 2 | Replay-safe three-minute deadline (before recovery) | `labs\lab-02-recovery\solution\Lab02.Solution.csproj` |
| 3 | Reserve activity with retry options | `labs\lab-03-stock-consistency\solution\Lab03.Solution.csproj` |
| 4 | Durable Support turn | `labs\lab-04-durable-agents\solution\Lab04.Solution.csproj` |
| 5 | Policy/Tone durable fan-out | `labs\lab-05-agent-workflows\solution\Lab05.Solution.csproj` |

Lab 1 spends 5 minutes on naive process loss, 8 on installing two Durable Task packages and writing local JSON/workflow/Program.cs bootstrap, and 12 on decisions/history. The starter includes OpenAPI and Scalar but not the Durable Task SDK. Labs 2–5 retain prepared hosting so this is taught once. Lab 2's deadline edit precedes worker-only recovery. The [completed sample](../samples/completed-workshop/README.md) and [pass consistency reference](../samples/order-stock-consistency/README.md) are instructor travel demos, not lab checkpoints.

## Preparation and facilitation

Try the labs on the machines and container platform you will teach with. Run [validation](implementation.md#repeatable-validation-and-cleanup) on a separate private hub, never a learner's queue. Aspire allocates learner ports/hub/state by default; for shared-machine overrides use [private settings](../labs/README.md#sharing-a-machine). Different IDs/databases alone do not isolate workers. Record the worker PID and approval deadlines before demonstrating recovery.

Keep completed examples ready and create pending approvals immediately before demonstrating them (the wait is only three minutes). Start with fresh business identities for the live class. Never show real customer data or put secrets in command history.

Explain Labs 2/4's capture/restart commands **before** dispatching the timed case. The Lab 4 eleven-minute block includes preparation/debrief, not an eleven-minute hold. Announce a short live run; if it expires, use its explicit timeout/cleanup path and label the observation honestly. Do not edit the deadline beneath pending history. Offer the [optional senior challenge lane](../labs/README.md#optional-senior-challenge-lane) outside the core timetable; do not make result-gap injection or full SQL internals required for beginners.

Choose a visible timer. At every checkpoint, ask learners to report both a runtime observation and a business invariant. At most five minutes of a lab should be lost to a single machine's environment issue; switch to pairing or prepared code and troubleshoot in the break.

## Speaker notes by segment

| Time | Say/do | Check understanding |
|---|---|---|
| 00:00 | "An agent remembering messages is not the same as a workflow safely continuing." Draw worker/history/business-state boxes. | Where does each kind of state live? |
| 00:10 | Introduce client, worker, orchestration and activity without mentioning an LLM API. | Who schedules versus executes? |
| 00:20 | Lab 1: trace and implement ordinary coordination. Keep inventory internals prepared. | A terminal runtime status is not necessarily a successful purchase. |
| 00:45 | Replay re-executes control flow and reuses recorded successful results. Explain the side-effect-before-recording window separately. | Does replay always rerun an activity? No. |
| 00:55 | Lab 2: verify basics waiting, stop only this worker, keep the emulator alive, restart and signal the same instance. | Three scheduled activities before and after; basics has no inventory effects. |
| 01:15 | Break. Leave scheduler and business state alone. | Any timed hold may expire during the break; use a fresh operation afterward. |
| 01:25 | Draw two buyers between a stock check and quote. Move the guarantee into an atomic inventory operation. | Why is a recheck insufficient? |
| 01:35 | Lab 3: run bounded race/expiry/retry checks; inspect prepared atomicity. | What atomically stores the effect and idempotency outcome? |
| 01:55 | Introduce durable agent session versus workflow; show the actual durable execution boundary. | A persisted chat transcript alone is not workflow durability. |
| 02:05 | Lab 4: use the scripted provider first. Let learners see fixed proposals and session identities. | Which result is recorded, and which side effect could still repeat? |
| 02:30 | Lab 5: Policy/Tone fan-out followed by Support synthesis. The result is a string draft, not an action or typed proposal. | Can learners identify imperative durable coordination and its three provider calls? |
| 02:50 | Compare evidence, limitations and production gaps; take questions. | Which claim was tested, documented or merely discussed? |

## Failure windows: do not conflate them

| Window | Teaching point | What to show |
|---|---|---|
| After model result recorded | Replay should consume the recorded output at the supported boundary | Session/history/result evidence from the implemented path |
| After tool side effect, before result recorded | Re-execution is possible; business key must deduplicate | Retry/injection check plus tool/store state |
| During approval wait | The worker need not remain alive during a durable wait | Same instance and proposal after worker restart |
| During worker replacement | Pending instances require replay-compatible code/configuration | Restart the same worker version; incompatible edits need a separate versioning strategy |

Only demonstrate windows that the implementation/evidence actually supports. Explain a missing scenario as a production exercise, not a successful classroom run.

## Stock-consistency talk track

"A successful `CheckStock` activity records an observation, not a lock. Another buyer can consume the stock afterward. Replay reusing that observation is expected; replay did not create the race. Rechecking gives another observation, not atomicity. Our inventory service must reserve atomically and confirm the same unexpired reservation atomically."

Distinguish hold expiry from price expiry. Approval must bind both the chosen proposal and its applicable validity. If it expires, the correct answer is not to mutate the approved proposal; create a new valid offer and obtain new approval.

Compensation is best effort. A worker cannot execute cleanup while dead. Inventory-side expiry enforces safety even when the orchestrator cannot release promptly. Cancellation through a cooperative workflow event differs from forcefully terminating an instance; do not claim forced termination necessarily runs cleanup.

<a id="fallbacks-without-false-success"></a>

## If setup or a lab is blocked

| Blocker | Classroom action |
|---|---|
| Package access unavailable | Keep the error for troubleshooting and follow a partner's prepared machine until your restore works. |
| Container engine or image blocked | Use the instructor's tested scheduler or pair with a running machine. An in-memory substitute cannot demonstrate DTS recovery. |
| Learner code behind schedule | Choose the lab's solution profile, then run the same observation with a fresh instance. |
| Reservation expired | Observe the rejection and start a new business attempt with a new offer and approval. |
| Model access unavailable | Use the course's scripted provider; it demonstrates integration, not model quality. |
| Runtime path has not been tested | Teach the working core and postpone that demonstration. Build/unit checks alone cannot establish worker recovery. |

Do not silently remove the ordinary orchestration labs to make room for AI. If discussion runs long, use the second AI exercise's prepared checkpoint and preserve its observation rather than extending beyond 180 minutes.

## Known limitations and production discussion

- Local scheduler/emulator history is not a production persistence guarantee. The recovery experiment restarts the worker, not the emulator.
- Synthetic inventory is a teaching service, not a production commerce platform. Its atomicity is scoped to its actual storage/transaction boundary, not the entire workflow.
- Scripted AI output demonstrates scheduling and session integration, not model reasoning quality, nondeterministic-model behavior or a commercial provider's idempotency guarantees.
- Local approval commands are not a secure production approval service. Add authenticated identity, authorization, validation and auditing at the service boundary.
- A model/provider can still incur an uncertain call before its result is checkpointed. Avoid "the model is called exactly once" claims.
- A local test cannot certify a distributed production deployment, arbitrary upgrades or regional disaster recovery.
- Protect/redact inputs and history; define retention, access control and prompt/tool boundaries before handling real data.
- Introduce versioned orchestration names or supported versioning when control flow changes incompatibly. Do not edit pending-work control flow or prompts in place and assume replay compatibility.
- Production DTS provisioning, identities, scaling and telemetry are discussion topics in this course, not unverified deployment labs.

## Run the same course a second time

Finish/cancel outstanding instances and save any history you want to keep. With Aspire, stop the local AppHost and start that folder's AppHost again for a new private allocation; dashboard actions generate fresh IDs. Emulator history from the first delivery may be lost. If you supplied overrides, choose new unused names, ports and both state/database paths.

For manual startup, stop/remove only your classroom emulator and choose new paths in both terminals:

**Worker AND Client — working directory: repository root**

```powershell
$env:WORKSHOP_STATE_DIR = Join-Path (Get-Location).Path '.workshop\delivery-2'
$env:WORKSHOP_DB = Join-Path $env:WORKSHOP_STATE_DIR 'inventory.db'
if (Test-Path $env:WORKSHOP_STATE_DIR)
{
    throw 'Choose a fresh delivery state directory and database; preserve delivery-one evidence.'
}
```

Changing only `WORKSHOP_STATE_DIR` does not override an existing `WORKSHOP_DB`. Use fresh business/session IDs. Do not point old scheduler histories at an empty inventory store. `Test-Labs.ps1` cannot reset the classroom for you; use its own private validation hub and fresh validation state/database, never the learner hub. Stopping a worker does not drain that hub's pending histories.
