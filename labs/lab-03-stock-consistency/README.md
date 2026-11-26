# Lab 3 — Order stock consistency

**Time:** 20 minutes. **Goal:** reserve stock atomically, approve an exact proposal,
and release a hold on cancellation or mismatched approval.

## What you are building

Two buyers cannot safely purchase the last item by separately checking availability.
The inventory store owns an atomic, idempotent reserve operation in SQLite. DTS
coordinates the workflow, but it does not create a transaction spanning the scheduler
and inventory.

The starter already contains completed Lab 1–2 work and the inventory store. Edit
only `ReserveAsync` in [start/OrderWorkflow.cs](start/OrderWorkflow.cs).

## Setup and implementation

Complete [Lab 1 setup](../lab-01-orchestration/README.md#setup), then from the
repository root:

```powershell
aspire start --apphost labs\lab-03-stock-consistency\start\AppHost\AppHost.csproj --isolated
```

The unedited starter compiles but its reservation TODO fails. Replace that TODO with:

```csharp
public static Task<ReservationResult> ReserveAsync(
    TaskOrchestrationContext context, OrderRequest request, TaskOptions options)
{
    return context.CallActivityAsync<ReservationResult>("Reserve", request, options);
}
```

The existing caller passes a retry policy. Forwarding it lets DTS retry the activity;
the inventory transaction recognizes the same business operation and does not take a
second item. Never call SQLite directly from replayed orchestration code.

Rebuild only the worker, then wait for it to be healthy:

```powershell
aspire resource worker rebuild --apphost labs\lab-03-stock-consistency\start\AppHost\AppHost.csproj
```

## 1. Inspect and approve a hold

1. Select **Check stock**, **1. Reserve order**, then **2. Inspect proposal** in
   `worker` → **Actions**. Wait for `AwaitingApproval`.
2. Read the order, quantity, price, price validity, hold expiry and `proposalId` in
   `serializedCustomStatus`. A hold is not a completed purchase.
3. Open the worker endpoint's Scalar UI. Call
   `POST /orders/{instanceId}/decision` with the exact proposal ID:

```json
{
  "proposalId": "copy-the-exact-proposal-id",
  "approve": true
}
```

4. Inspect the order until `Completed` and verify the business outcome is
   `Confirmed`. **Check stock** again: confirming a hold does not decrement it twice.
   Dispatching the event alone does not prove confirmation.

For another order, use Scalar `POST /orders/{orderId}/start/inventory` with a fresh
ID. The dashboard's generated IDs are reused for the lifetime of the AppHost.

## 2. Cancel or mismatch

For a fresh order, inspect its hold, call `POST /orders/{instanceId}/cancel`, and
verify `CancelledOrTimedOut` and restored stock. To test mismatch, use **Start
mismatch example**, then **Reject mismatched proposal**; inspect its instance and
verify `ProposalMismatch` and release. A decision for different immutable data must
not approve the held proposal.

## 3. Observe a post-commit retry

Select **Start post-commit retry**, wait for **Inspect retry order** to show
`AwaitingApproval`, and open **Inspect retry history**. This AppHost injects one
failure after the retry example's reserve transaction commits but before its result
is recorded. Expect two Reserve schedules and one failure, but only one hold. Cancel
the retry order and verify stock is restored. The injection targets only that
dashboard-generated retry order.

The [inventory tests](../../tests/Workshop.Tests/InventoryTests.cs) cover concurrency,
expiry and idempotency. Compare with [solution/OrderWorkflow.cs](solution/OrderWorkflow.cs)
after completing the exercise. Stop the AppHost when finished.
