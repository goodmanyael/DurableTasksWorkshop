# Lab 2 — Durable wait and worker recovery

**Time:** 20 minutes. **Goal:** resume the same approval wait after restarting the
worker, without repeating the three completed activities.

## What you are building

Lab 1's order has a price and delivery estimate but no inventory hold. The shopper
has three minutes to decide. You will implement the deadline using the
orchestration's replay-safe clock, then stop and start only the worker. The scheduler
must preserve the same instance and original deadline.

## Setup

Complete [Lab 1 setup](../lab-01-orchestration/README.md#setup). From the repository
root, start the **starter** AppHost:

```powershell
aspire start --apphost labs\lab-02-recovery\start\AppHost\AppHost.csproj --isolated
```

Wait for `dts-emulator` and `worker` to become healthy. The worker's HTTP endpoint
opens Scalar; the emulator's dashboard shows persisted history. These are local
teaching endpoints, not a production approval service.

## 1. Implement the deadline

In [start/OrderWorkflow.cs](start/OrderWorkflow.cs), find `ApprovalDeadline`.
Replace its TODO and exception with:

```csharp
public static DateTime ApprovalDeadline(TaskOrchestrationContext context)
{
    return context.CurrentUtcDateTime.AddMinutes(3);
}
```

`CurrentUtcDateTime` is recorded by the orchestration runtime. `DateTime.UtcNow`
would read a new wall-clock value on replay and could move the deadline. The existing
`CreateTimer` and `Task.WhenAny` coordinate the decision, cancellation and timeout;
do not replace them with `Task.Delay`.

Rebuild the worker after editing, leaving the emulator running:

```powershell
aspire resource worker rebuild --apphost labs\lab-02-recovery\start\AppHost\AppHost.csproj
```

If needed, start the worker from its Aspire actions and wait for health. Do not edit
or rebuild it again while the instance is pending.

## 2. Capture and recover an order

1. In `worker` → **Actions**, select **1. Start durable order**, then **2. Inspect
   order** until `serializedCustomStatus` contains `AwaitingApproval`. Note the
   instance ID and proposal ID.
2. Select **3. Inspect history**. There should be three `TaskScheduled` events:
   Validate, Price and Delivery. The last two are scheduled before either completes.
3. Stop and start **only worker**. Keep the AppHost and `dts-emulator` running:
   the local emulator's memory is the durable store for this exercise.
4. Inspect the same order. Before the original deadline, select **4. Approve after
   restart**, then inspect again until `runtimeStatus` is `Completed`. Verify the
   output says `Approved` and history still has three activity schedules, not six.

The API is unavailable while worker is stopped; inspect the scheduler's dashboard
instead. Once the worker starts again, the same instance is available through the
API. If the deadline expires, inspect the timeout rather than treating dispatch as
approval. Dashboard IDs are fixed for the lifetime of this AppHost; use Scalar and
a fresh order ID for another attempt.

## 3. Try the API directly

In Scalar, use `POST /orders/{orderId}/start/basics`, then
`GET /orders/{instanceId}` and `GET /orders/{instanceId}/history`. Copy the
`proposalId` from the status and send it to `POST /orders/{instanceId}/decision`:

```json
{
  "proposalId": "basic-your-order-id",
  "approve": true
}
```

A `202` means the event was dispatched, not that the business outcome is approved.
Poll status for the completed output. Compare with
[solution/OrderWorkflow.cs](solution/OrderWorkflow.cs) after finishing the exercise.
Stop the AppHost when finished; that also stops the emulator.
