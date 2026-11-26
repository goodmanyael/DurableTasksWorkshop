# TypeScript Lab 2 — Worker recovery

**Goal:** derive a replay-safe approval deadline and recover the same waiting
instance after restarting its worker. This path does not reserve inventory.

## Setup and implementation

Complete [shared preparation](../README.md#compatibility-and-one-shared-install).
The prepared [recovery workflow](../shared/recovery.ts) schedules Validate, Price
and Delivery, then waits for an `Approval` event or timer. The starter's deadline
is deliberately unfinished.

From the repository root:

```powershell
aspire start --apphost labs\typescript\lab-02-recovery\start\AppHost\AppHost.csproj --isolated
```

In [start/workflow.ts](start/workflow.ts), replace the `deadline` TODO with:

```typescript
function deadline(ctx: OrchestrationContext, seconds: number): Date {
  return new Date(ctx.currentUtcDateTime.getTime() + seconds * 1000);
}
```

The logical clock is replay-safe. `Date.now()` is not: replaying later could move
the deadline. The existing timer persists the wake-up; it is not a sleeping thread.

Stop worker, rebuild TypeScript and start worker again:

```powershell
Set-Location labs\typescript
npm run check
npm run build
Set-Location ..\..
aspire resource worker start --apphost labs\typescript\lab-02-recovery\start\AppHost\AppHost.csproj
```

## Recover the same instance

1. Select **3. Start durable example** and **4. Inspect durable state** until
   `AwaitingApproval`. Record the instance ID, proposal key and deadline.
2. Select **5. Inspect durable history** and count three activity schedules.
3. Stop/start **only worker**. Keep the emulator running; the API is unavailable
   while its worker is stopped, but the emulator dashboard retains the instance.
4. Inspect the same instance and confirm its deadline is unchanged. Open Scalar and
   call `POST /orders/{id}/decision` with the exact `proposalKey` and
   `approved: true`. The key is a JSON string; preserve its escaping.
5. Inspect the terminal outcome and history. Expect `approved` and the same three
   schedules, not six. `202` means dispatched, not completed.

The approval window starts before the restart. If it expires, inspect the timeout
and use a fresh ID for another attempt. Compare with
[solution/workflow.ts](solution/workflow.ts), then stop the AppHost.
