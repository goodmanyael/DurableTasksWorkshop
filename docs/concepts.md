# Short concept primers

## 1. Ordinary orchestration before AI

An **orchestrator** decides what runs next. An **activity** performs work such as inventory access and database writes. Model I/O must also run outside replayed control flow: this implementation uses the durable-agent extension's supported entity boundary (`context.GetAgent`), rather than a direct model call or a hand-written model activity. A **client** starts instances, queries status and supplies external events. The **worker** hosts your registered implementations. **DTS** schedules and records durable execution state; it does not execute your application code for you.

The instructor's **ConferenceTrip** schedules CheckEligibility, then FlightEstimate (`$680.00 USD`) and HotelEstimate (`3 nights @ $220/night`) concurrently before a manager decision. Its naive version loses the approval wait; TripBasics records it. Students transfer sequencing, fan-out, timers and events to **WidgetOrder**; the following Lab 1 description is their assignment, not projector code.

Lab 1 starts before this boundary with a web API: the naive order calls three ordinary methods and keeps its approval wait in memory. That state vanishes when the process stops; rerunning repeats work because no scheduler recorded it. You install the Durable Task SDK, write local connection configuration and register client/worker in local Program.cs, then add `CallActivityAsync`, proposal status, the external decision event and a durable timer. Those registrations and scheduled tasks give DTS enough history to reconstruct the wait; importing prepared hosting is not the exercise.

Do not treat every C# `await` as a durable checkpoint. Use the durable context and supported task APIs. Direct network calls, wall-clock reads, random values, filesystem access and untracked background tasks do not belong in replayed orchestration control flow. Use context-provided deterministic time/identity APIs where needed; perform external work in activities.

## 2. History, replay and DTS

On replay, orchestration code runs again to reconstruct local state from history. A successfully recorded activity result is reused instead of rerunning that completed activity merely because control flow replayed.

There is a different failure window: an activity's side effect may finish before the runtime records its result. The activity can then execute again. The business service must recognize the same operation and return the previous outcome or reconcile the uncertainty. Recorded history is not a distributed transaction with a remote service.

| Restarted or changed component | What the classroom demonstrates |
|---|---|
| Worker, same compatible code and configuration | Pending work can resume using scheduler history |
| Client | Saved IDs let a new client inspect or signal existing work |
| Local emulator | Do not assume history survives; this is outside the worker-restart claim |
| Inventory store | Loss of business state is not repaired by orchestration replay |
| Orchestration code or prompt | Compatibility/versioning must be assessed; never assume arbitrary changes are safe |

Compare your own instance's history before and after the worker restart; keeping the same ID is what makes that comparison useful.

## 3. Inventory consistency is a business contract

Instructor story: three conference passes, a team allocation consumes two, twelve engineers race for the LAST pass. Observing availability before obtaining a budget quote does not hold a pass. **HoldSeat → exact manager approval → ConfirmSeat / ReleaseSeat** moves the guarantee to atomic SQLite transactions. The immutable proposal includes pass and travel budget; hold expiry and price validity are separate policies. Students transfer this to widget reservations, not travel code. Adding another stock check only narrows the race; replay is not its cause.

Separate activities are **not one ACID transaction**. Move the availability guarantee into an inventory-owned atomic operation:

1. **Reserve if available:** atomically check free quantity and create a hold. Return its reservation ID and expiry.
2. **Quote:** bind the immutable item, quantity, price and price-validity policy to that reservation. Price validity and stock availability are separate promises.
3. **Approve:** authorize that exact immutable proposal before its deadline, not a mutable order or subsequent model reply.
4. **Confirm:** atomically validate the hold, item, quantity and expiry, then consume it once. A production contract must also validate the caller/tenant's ownership; this synthetic store has no principal/owner field and does **not** implement identity validation. Confirmation after expiry fails; a new hold and proposal require new approval.
5. **Release:** on decline, cancellation or failure, release the hold idempotently. Inventory-side expiry remains the safety net if compensation never runs.

Each externally effectful operation needs a stable **business operation key** that survives activity retries. Bind the key to its request fingerprint. An identical reserve retry reuses the same reservation without decrementing stock again, but reports `Expired` or `Released` once that reservation reaches either state; it does not recreate the hold. Confirm and release retries return their recorded results. Reuse with changed input is an error. Persist the effect and its idempotency result atomically at the service that owns the effect.

An orchestration instance ID identifies a workflow execution; it is not automatically an adequate business idempotency key. A restart is not a new order. A deliberate new attempt after expiry is not a retry of the old reservation.

Releasing an unconfirmed hold is compensation, not time travel. Do not "undo" a completed sale by blindly incrementing stock. Production refunds/returns need their own business operations.

**Alternative business policy:** an explicitly indicative quote may omit a hold and accept final out-of-stock. That is valid when honestly described, but it does not promise availability. This workshop's guaranteed path uses reservations.

## 4. Ordinary agent, durable session or orchestration?

| Choose | When | What it does not automatically solve |
|---|---|---|
| Ordinary agent | One request can safely be retried or discarded | Workflow recovery, durable coordination, tool atomicity |
| Durable agent session | A conversation/session must retain progress through supported durable execution | Business transactions, authorization, arbitrary external tool deduplication |
| Durable orchestration | Multiple steps, durable waits, branching, deadlines or specialist coordination must resume | Model quality, ACID isolation across services, exactly-once remote effects |

You can combine a durable agent with an orchestration. Use the extension's supported durable invocation/session APIs or schedule agent/model work inside activities. Never assume that putting an arbitrary agent object inside an orchestrator makes its network calls replay-safe.

### The durable agent entity, in plain language

An **entity** is an addressed, durable state owner that handles operations over time. An orchestrator coordinates *what happens next*; an activity does external work and returns a result; the durable-agent extension's entity owns a *session's conversation and turn processing*. It is not your SQLite inventory, and you do not implement a new entity class in these labs.

```text
Instructor: context.GetAgent("TravelConcierge") -> durable proxy
  await proxy.CreateSessionAsync()       -> extension-managed session address
  await proxy.RunAsync(prompt, session)  -> durable request to agent entity
                                             |
                           Worker: entity -> configured IChatClient provider
                                             |
                            entity checkpoints conversation/turn state
                                             |
Orchestrator resumes with recorded response.Text

CLI sessions\<key>.json -> opaque session address only, NOT conversation text
SQLite evidence rows   -> provider invocations only, NOT scheduler history
```

These `await`s are supported coordination because the proxy obtained from **`context.GetAgent`** uses the durable extension's request/result protocol. Calling an arbitrary `IChatClient.GetResponseAsync` inside the orchestrator would bypass that protocol. The provider runs on the worker behind the entity boundary; its completed, checkpointed response can be reused on recovery. A crash before that checkpoint may repeat the provider call: no exactly-once inference or external-tool guarantee follows.

When reading `history`, look for entity request/result coordination (`EventSent` / `EventRaised`), not one ordinary `TaskScheduled` activity per turn. Event names/payloads include extension protocol details; don't memorize generated IDs. Their presence alone does not count provider invocations: pair history with `evidence` and the final response, as in Labs 4–5.

The scripted provider gives repeatable outputs so you can observe recovery without credentials. Its fixed replies show integration and control flow, not model quality.

Instructor session: “I am flying from TLV with dietary restriction vegetarian”, worker-only
restart, then “What airport and meal note did I give you?” The same durable session supplies
the earlier message. TripWithConcierge explains an immutable pass/budget proposal without
mutation or approval; replay of the recorded explanation adds zero provider calls.
RebookingException fans out **Compliance + Finance**, then **TravelConcierge**, ending
DraftReady with three recorded calls and no automatic rebooking or payout.
Students independently implement Support/Policy/Tone for WidgetOrder; the synthetic travel
templates never change those learner templates.

## 5. Approval, deadlines and uncertain side effects

Approve a proposal identity tied to immutable contents. Check the expected instance/proposal and validity before performing the business action. A mismatched or stale event must not authorize a different action.

A durable timeout can release a hold; inventory expiry must also enforce the deadline if the worker is unavailable. Neither a timer nor a `finally` block guarantees prompt compensation when the process is dead.

Retry only where the operation and policy permit it. Use bounded attempts and backoff. Retryable does not mean safe to repeat without a stable identity.

Local event commands are teaching tools, not authenticated production approval endpoints. Production requires caller identity, permission checks, replay protection, audit records and validation at the authoritative business boundary.
