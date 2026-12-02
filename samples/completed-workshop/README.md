# ConferenceTrip & PassBooking — instructor only

This sample uses a single ASP.NET Core process for the HTTP API and durable worker.
It is independent of the learners' WidgetOrder workflows. Its travel estimates and
TravelConcierge/Compliance/Finance responses are synthetic by default.

## Choose your AI provider (Offline Scripted or GitHub Copilot)

Offline `scripted` is the default. For live TravelConcierge/Compliance/Finance agents,
install and sign in to Copilot CLI via [preflight](../../docs/preflight.md#6-optional-install-and-authenticate-github-copilot-cli).
Verify `copilot --version` and `gh auth status`; use your existing GitHub Copilot license,
with no Foundry resource or Azure subscription needed.

```powershell
$env:WORKSHOP_AI_PROVIDER = 'copilot'
# Optional: $env:WORKSHOP_COPILOT_MODEL = '<available-model-id>'
aspire start --apphost samples\completed-workshop\AppHost\AppHost.csproj --isolated
```

Return offline with `$env:WORKSHOP_AI_PROVIDER = 'scripted'`. Restart the AppHost after
changes and use fresh session/instance IDs when switching providers. Both modes record
`/evidence`; live wording varies, while business approval and immutable proposals are
unchanged. Copilot evidence counts current-request user turns, not prior runtime history.
Keep Copilot session state for recovery; DTS cannot recreate deleted runtime sessions.
Exact synthetic-response assertions in validation require `scripted`.

From the repository root:

```powershell
aspire start --apphost samples\completed-workshop\AppHost\AppHost.csproj --isolated
```

Open the **worker** HTTP endpoint in the Aspire dashboard. The root redirects to
**Scalar**, where you can inspect and call the API. The emulator's dashboard shows
the durable history. Use fresh trip and session IDs for each attempt.

Always run a **Start** action before its matching **Inspect** or **Approve** action.
Inspecting a trip that has not been started (or a naive trip lost in a worker restart)
returns `404 NotFound`; the dashboard shows it as a failed action.

## Act 1: naive and durable trips

1. In worker **Actions**, select **1. Start naive trip**, then **2. Inspect naive trip**.
   The response shows the eligibility, flight and hotel estimates and an in-memory
   `AwaitingApproval` state.
2. Stop and start **only worker**. Keep the emulator running. Inspect the naive trip
   again: it no longer exists. Starting it again repeats the three synthetic operations.
3. Select **3. Start durable trip**, then **4. Inspect durable trip**. Wait until
   `serializedCustomStatus` contains `AwaitingApproval`. The instance ID and immutable
   proposal ID are in the response.
4. Stop and start only worker. Inspect the same durable trip, then select **5. Approve
   durable trip**. Inspect it again and verify `Completed` and the business output.
   The approval deadline is three minutes; start a fresh trip if it expires.
5. In Scalar, call `GET /trips/{instanceId}/history` to compare the three activity
   schedules before and after the restart. Runtime completion alone does not mean approval.

The naive path and durable activities call the same synthetic estimate methods. Only
the durable trip records its progress in the scheduler. Restarting the emulator would
lose this local emulator's in-memory history.

## Act 2: the same workflow with the source generator

`TripWorkflow.TripBasics` and `GeneratedTripWorkflow.cs` contain the **same** workflow
in two styles, running in the same worker:

| | `TripBasics` (TripWorkflow.cs) | `TripBasicsGenerated` (GeneratedTripWorkflow.cs) |
|---|---|---|
| Orchestrator | static function | `[DurableTask]` class : `TaskOrchestrator<TripRequest, string>` |
| Call an activity | `context.CallActivityAsync<string>("FlightEstimate", trip)` | `context.CallFlightEstimateAsync(trip)` |
| Register | `registry.AddOrchestratorFunc<...>("TripBasics", ...)` | `registry.AddAllGeneratedTasks()` |
| Start | `client.ScheduleNewOrchestrationInstanceAsync("TripBasics", ...)` | `client.ScheduleNewTripBasicsGeneratedInstanceAsync(...)` |

`CheckEligibility`, `FlightEstimate` and `HotelEstimate` are `[DurableTask]` activity
classes. The old orchestrator still calls them by string name, so you can adopt the
generator gradually.

1. Show both files side by side, then F12 on `CallFlightEstimateAsync` (or open
   `obj\Debug\net10.0\generated\...\GeneratedDurableTaskExtensions.cs`) to show that
   the generated method is just `CallActivityAsync<string>("FlightEstimate", ...)`.
2. In worker **Actions** select **6. Start generated trip (source generator)**,
   **7. Inspect generated trip**, then **8. Approve generated trip**. The custom
   status, history and output match the durable trip from Act 1.
3. Optional: rename `"FlightEstimate"` to `"FlightEstimat"` in `TripBasics` — it still
   compiles and fails at runtime. Rename the call in `TripBasicsGenerated` — the build fails.

The [source generator sample](../source-generator/README.md) covers the generator alone.

## Acts 3–5: inventory and agents

Use Scalar with fresh IDs:

1. Call `POST /trips/{tripId}?stage=inventory`, inspect `GET /trips/{instanceId}`
   until it is waiting, and copy `proposal.proposalId` from its custom status.
   Send that exact ID with `POST /trips/{instanceId}/decision`, or use
   `POST /trips/{instanceId}/cancel`. Inspect the terminal output and `GET /passes`.
2. Call `POST /chat/{sessionKey}` with `{"text":"I am flying from TLV with dietary restriction vegetarian"}`.
   Restart worker, then send `{"text":"What airport and meal note did I give you?"}`
   to the same session key.
3. Start `stage=ai`, inspect its immutable proposal and draft, restart worker, and
   cancel that same instance. Compare `GET /evidence` before and after replay.
4. Call `POST /exceptions/{ticketId}` with a cancelled-flight message. Inspect the
   returned instance and evidence: Compliance and Finance are joined before
   TravelConcierge drafts a response. No booking or payout is performed.

The [pass race](../order-stock-consistency/README.md) demonstrates concurrent
inventory access. To demonstrate a post-commit failure, first stop the AppHost, then
start it from a terminal with an injection target:

```powershell
$env:WORKSHOP_FAIL_AFTER_COMMIT = 'reserve:retry-demo'
aspire start --apphost samples\completed-workshop\AppHost\AppHost.csproj --isolated
Remove-Item Env:\WORKSHOP_FAIL_AFTER_COMMIT
```

In Scalar start `retry-demo` with `stage=inventory`. After it reaches approval, inspect
its history for two HoldSeat schedules and one failure. Get the reservation ID from its
custom status and call `GET /trips/{tripId}/reservations/{reservationId}/evidence` to
check the single reservation. Cancel the trip and verify its `Released` state and
restored pass count. The HTTP dashboard does not automate this sequence.
