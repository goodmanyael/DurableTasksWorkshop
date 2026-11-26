# Durable Agents and Durable Agent Workflows in .NET

**AI NEXT | 180 minutes | beginner-to-AI | one course delivered twice**

After the core course, [optional TypeScript preview labs and example](../labs/typescript/README.md) explore the real Durable Task JS SDK 0.4.0 on Node 22+. These do not replace any timed .NET lab or add to the 180/110-minute allocation; scripted TS activities are not MAF durable-agent sessions.

Two distinct stories teach the same primitives. The instructor projects **ConferenceTrip & PassBooking** from [samples](../samples/README.md): eligibility, flight/hotel estimates, manager approval, conference passes and TravelConcierge/Compliance/Finance. Students build **WidgetOrder** in [five lab folders](../labs/README.md): OrderWorkflow, Validate/Price/Delivery, widget reservations and Support/Policy/Tone. Do not project the matching lab solution as a primer. Lab 1's genuine package/config/bootstrap exercise is preserved; Labs 2–5 retain prepared infrastructure.

## Outcomes

By the end, you can explain recorded history and deterministic replay; restart a worker without starting the business operation again; distinguish a durable agent session from a workflow; bind approval to immutable data; and identify where atomicity and idempotency must be implemented.

Prepare using [preflight](preflight.md), then follow each linked lab. The offline [HTML deck](../presentations/durable-agents.html) supports the primers (arrows navigate; N shows notes). Each lab has local `start\AppHost` and `solution\AppHost` projects. Use **worker → Actions** for simple HTTP requests, the worker endpoint for Scalar, and the emulator dashboard for history. If time is short, launch the solution's local host and still perform the observations. [Samples](../samples/README.md) provide completed references. Finish pending work before changing folders.

Use this page to follow the agenda. Each lab contains its setup, code edit, HTTP actions, expected results and checkpoint.

## Timetable

| Elapsed | Minutes | Format | Topic |
|---|---:|---|---|
| 00:00-00:10 | 10 | Setup and framing | Preflight, state boundaries and the failure question |
| 00:10-00:20 | 10 | Primer | Orchestrators, activities and clients without AI |
| 00:20-00:45 | 25 | Lab 1 | Ordinary order orchestration |
| 00:45-00:55 | 10 | Primer | DTS history, replay and worker ownership |
| 00:55-01:15 | 20 | Lab 2 | Restart the worker during a durable wait |
| 01:15-01:25 | 10 | Break | Keep the emulator running |
| 01:25-01:35 | 10 | Primer | Stock checks are not reservations |
| 01:35-01:55 | 20 | Lab 3 | Reservation, expiry and immutable approval |
| 01:55-02:05 | 10 | Primer | Durable sessions and the AI execution boundary |
| 02:05-02:30 | 25 | Lab 4 | Durable agent session and recorded AI result |
| 02:30-02:50 | 20 | Lab 5 | Second bounded AI workflow exercise |
| 02:50-03:00 | 10 | Discussion | Evidence, limitations and production checklist |
| **Total** | **180** | | **110 minutes of dedicated labs; 10-minute break** |

## Opening: map the state (10 minutes)

Draw three boxes: client/worker, scheduler history, inventory/tool state. Place conversation history and approval data in their owning boxes. Ask: "If this process dies after the tool succeeds, who knows what happened?"

Use synthetic inputs only. Save the instance ID and business operation ID for every run. Do not use a screenshot of a green status as your only evidence; inspect the business outcome too.

## Lab 1: ordinary orchestration first (25 minutes)

Start with an ASP.NET Core API without the Durable Task SDK, then install packages and build a full durable workflow. Machine/tool access and the separate AppHost are prepared before class; learner-owned NuGets, local JSON configuration and Program.cs bootstrap are part of Lab 1.

**Workspace:** [lab-01-orchestration](../labs/lab-01-orchestration/README.md), `start` → `solution`.

**Primer:** [orchestrations and activities](concepts.md#1-ordinary-orchestration-before-ai).

1. In five minutes, start and inspect the naive order, restart only the worker, then inspect and start the same ID again. Its in-memory state disappears and Validate, Price and Delivery repeat.
2. In eight minutes, run the two documented `dotnet add` commands, write local `appsettings.json`, add `BasicsAsync` and its local contracts in `start/OrderWorkflow.cs`, and replace local `start/Program.cs` with the API/client/worker bootstrap. The guide provides exact copyable blocks: activities, estimate fan-out, immutable proposal status, decision event and replay-safe timer.
3. Rebuild only worker, leaving the emulator running. Start and inspect a durable order using Actions; copy its proposal ID and submit approval in Scalar. Inspect the result and history.
4. Decline a second fresh order. Both complete, but their business results differ. These estimates do not validate a real purchase or reserve inventory.
5. Use the final twelve-minute block to compare your scheduling prediction with DTS History and read both outputs. Detailed schedule correlation and code-change discussions are optional; the fixed responses are not a speed benchmark.

**Visible success:** you have installed and configured the SDK yourself, registered worker/client against the same scheduler, scheduled activities, joined them with `Task.WhenAll`, and inspected exact status/result/three-activity history. No stock or AI dependencies are needed in Lab 1. Labs 2–5 retain their prepared shared bootstrap so installation happens once. Ordinary async also supports parallelism; the extra value is recorded results and compatible replay, tested across a worker restart in Lab 2.

**Checkpoint:** launch Lab 1's `solution\AppHost\AppHost.csproj` and use its numbered actions. Do not add a model call.

**Exit question:** which component schedules work, which executes your C#, and what would an ordinary in-memory `Task.WhenAll` not retain after process loss?

## Lab 2: restart only the worker (20 minutes)

**Workspace:** [lab-02-recovery](../labs/lab-02-recovery/README.md), `start` → `solution`. First learn why the SDK's `context.CurrentUtcDateTime` is replay-safe and implement `ApprovalDeadline` using the lab's contextual code; then change no code during the recovery observation.

**Primer:** [history and replay](concepts.md#2-history-replay-and-dts).

1. Use the rebuilt Lab 2 starter or its solution AppHost. Start a durable order and verify `AwaitingApproval` before stopping anything. Capture its instance and proposal IDs and history's three activity schedules. This ordinary stage has no reservation.
2. Stop only the worker you started. Leave the DTS emulator and inventory store intact. Do not stop a shared process by name.
3. Inspect the emulator dashboard while the API is down. Restart the same compatible worker, using the same scheduler endpoint/task hub and inventory location.
4. Send the guide's approval event for that instance and exact proposal before its deadline. Query to a terminal outcome.
5. Compare history and inventory state. Explain which completed results were reused and which work remained to execute.

**Visible success:** the same basics instance completes after restart; history still has only three activity schedules; output is `Approved (no inventory effects in basics)`. Inventory confirmation is introduced in Lab 3.

**Checkpoint:** launch Lab 2's `solution\AppHost\AppHost.csproj` before creating a recovery instance. Use its start, inspect, history and approve actions; if the three-minute wait expires, inspect the timeout and try a fresh order.

**Exit question:** what evidence would be missing if you had restarted the emulator too?

## Lab 3: the last item belongs to only one buyer (20 minutes)

**Workspace:** [lab-03-stock-consistency](../labs/lab-03-stock-consistency/README.md), `start` → `solution`. [Runnable stock reference](../samples/order-stock-consistency/README.md).

**Primer:** [inventory consistency](concepts.md#3-inventory-consistency-is-a-business-contract).

1. Sketch the unsafe sequence `ValidateOrder -> CheckStock -> ObtainQuote`. Insert a second buyer between the check and use. Explain why another check still leaves a gap.
2. Find the prepared inventory-owned reserve-if-available operation. Identify its atomic boundary, business operation key, reservation ID and expiry. Treat the internals as prepared infrastructure, not a database-building task.
3. Complete `start/OrderWorkflow.cs` → `OrderWorkflow.ReserveAsync`, use worker **Rebuild**, then follow the lab's inventory actions and Scalar approval. The separate [race sample](../samples/order-stock-consistency/README.md) demonstrates twelve requests competing for the last pass.
4. Run the guide's cancellation/release HTTP case and inspect the clock-controlled expiry unit test. The test advances a fake clock; do not spend lab time waiting for a real hold to expire.
5. Read the prepared same-key retry and changed-request tests. If time remains, use the lab's **optional** side-effect-before-result injection; it is not additional required work in the 20-minute slot.
6. Attempt approval of a different proposal. Verify that it does not authorize the current one.

**Visible success:** competing buyers do not oversell; expired approval cannot consume a hold; release does not restock twice; reserve retries reuse the same reservation without taking more stock and report `Expired` or `Released` after those transitions; confirm/release retries return their recorded outcomes; a changed request cannot reuse the same identity.

**Checkpoint:** launch Lab 3's `solution\AppHost\AppHost.csproj`, use its inventory actions and run the prepared inventory tests. Focus on the invariants rather than writing a new store.

**Exit question:** can a valid price quote outlive an inventory hold? Answer using this application's explicit policy, not an assumed framework guarantee.

## Lab 4: add a durable agent, not a direct model call (25 minutes)

**Workspace:** [lab-04-durable-agents](../labs/lab-04-durable-agents/README.md), `start` → `solution`.

**Primer:** [sessions versus workflows](concepts.md#4-ordinary-agent-durable-session-or-orchestration).

1. Run the scripted provider path from the guide. No model-service credentials are required. Locate where its result crosses a durable scheduling boundary.
2. Complete `AgentTurnAsync` in this lab's `start/OrderWorkflow.cs`, use worker **Rebuild**, then click **Start AI Order** to exercise the TODO (chat alone does not). Compare its scheduling boundary with Lab 1. Do not call an HTTP client or nondurable agent directly from replayed control flow.
3. Start or continue the guide's durable agent session. Save its identity separately from the order instance ID and business operation key.
4. Inspect the proposal before approval: item/action, quantity, price, reservation identity and validity must be fixed. A friendly agent reply is not authorization.
5. Follow the guide's session recovery demonstration: send the first `chat`, restart only the worker, then reuse the same session key for the second `chat`. Inspect the recalled information. Also restart while an AI order is awaiting approval: compare provider evidence to verify its recorded explanation does not cause another provider invocation. Distinguish a recorded result from a call retried before checkpointing.

**Visible success:** the real durable-agent integration runs locally with the scripted provider, produces an inspectable result, and uses the same durable session when continued. You can point to the model execution boundary and explain what the framework, rather than ordinary process memory, retains.

**Checkpoint:** launch Lab 4's `solution\AppHost\AppHost.csproj` and use its chat/AI actions. If runtime setup is blocked, inspect the code with a partner whose run works; a local message list is not a durable session.

**Exit question:** why does a durable conversation not automatically make every tool side effect idempotent?

## Lab 5: transfer the pattern to a second AI decision (20 minutes)

**Workspace:** [lab-05-agent-workflows](../labs/lab-05-agent-workflows/README.md), `start` → `solution`.

Use the guide's second dashboard ticket action. Reuse the shared SDK worker bootstrap, scheduler and scripted-provider approach rather than deploying another service.

1. Identify `TriageRequest`, Policy and Tone specialist strings, and Support's final string draft. Predict where sequential work or fan-out/fan-in belongs. This is imperative durable orchestration, not a graph-based Agent Framework workflow.
2. Complete the exercise's starter task. Schedule nondeterministic work behind the durable boundary and combine recorded outputs deterministically.
3. Run the scripted scenario and inspect history, the final draft and `evidence`. Verify Policy and Tone each run once before Support synthesizes. Change the synthetic ticket and observe that the provider uses fixed templates, not input-dependent model reasoning or conditional routing.
4. Identify the boundary: triage drafts only and performs no external action. Contrast it with `OrderAI`, where only an exact proposal approval can authorize inventory confirmation.
5. Explain what you would add before connecting a real external system: authenticated authorization, stable operation identity, provider-side idempotency or reconciliation, bounded retries and observability.

**Visible success:** a second AI-assisted workflow completes with a synthetic string draft and exactly three provider calls, with no paid model access. You can explain how specialist coordination differs from a durable conversation.

**Checkpoint:** launch Lab 5's `solution\AppHost\AppHost.csproj` and use its two ticket actions.

**Exit question:** which durable primitive coordinates the specialists, and what remains the application's responsibility?

## Closing: prove only what you measured (10 minutes)

Review what you observed in the labs. Classify each claim as observed locally, asserted by an automated check, documented by the platform, or not yet tested.

Before production, you still need authenticated clients/events, production scheduler persistence and access controls, protected business storage, provider-specific retry/reconciliation, compatible workflow versioning, retention/redaction policies and operational monitoring. This classroom is not a deployment certification.
