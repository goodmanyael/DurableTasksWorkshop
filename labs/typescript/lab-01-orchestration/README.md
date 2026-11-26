# TypeScript Lab 1 — Orchestration

**Goal:** contrast an in-process approval wait with a durable workflow that fans out
price and delivery activities, then waits for a decision on an exact proposal.

## Setup

Complete [shared preparation](../README.md#compatibility-and-one-shared-install).
From the repository root:

```powershell
aspire start --apphost labs\typescript\lab-01-orchestration\start\AppHost\AppHost.csproj --isolated
```

Wait for emulator and worker health. The starter serves the naive HTTP API, but
starting a durable order returns `501` until you add the orchestration and worker
bootstrap. The workspace already has the pinned SDK packages.

## 1. Observe the naive wait

In `worker` → **Actions**, select **1. Start naive example**, then **2. Inspect
naive example**. Stop/start **only worker** and inspect again: the in-memory order
is gone. The naive and durable versions use the same synthetic validation, price
and delivery calculations; only the durable version records workflow progress.
Keep the emulator running during this comparison.

## 2. Add the durable workflow

Open [start/workflow.ts](start/workflow.ts). Change the existing contracts import
to include `Decision` and `proposalKey`, and add the SDK and local runtime imports:

```typescript
import { OrchestrationContext, Task, whenAll } from "@microsoft/durabletask-js";
import { type Order, type Decision, proposalKey, validateOrder } from "../../shared/contracts.js";
import { run } from "./runtime.js";
```

Keep the existing naive function. Add this orchestration before it:

```typescript
async function* orderOrchestration(ctx: OrchestrationContext, order: Order): AsyncGenerator<Task<any>, unknown, any> {
  const validated: Order = yield ctx.callActivity("Validate", order);
  const [price, delivery]: [number, string] = yield whenAll([
    ctx.callActivity("Price", validated),
    ctx.callActivity("Delivery", validated)
  ]);
  const proposal = { order: validated, price, delivery };
  const key = proposalKey(proposal);
  ctx.setCustomStatus({ phase: "AwaitingApproval", proposal, proposalKey: key });
  while (true) {
    const decision: Decision = yield ctx.waitForExternalEvent("Approval");
    if (decision?.proposalKey === key && typeof decision.approved === "boolean") {
      return { outcome: decision.approved ? "approved" : "declined", proposal };
    }
  }
}
```

Replace the final `const [command, id] ...` dispatch block with:

```typescript
await run(orderOrchestration, runNaiveOrder);
```

## 3. Add the client and worker bootstrap

Copy the prepared bootstrap into your starter, then read it:

```powershell
Copy-Item labs\typescript\lab-01-orchestration\solution\runtime.ts labs\typescript\lab-01-orchestration\start\runtime.ts
```

It uses the same `DTS_CONNECTION` for the worker and client, registers the named
orchestration and three activities, and hosts the HTTP API. The preview SDK runs
async generators although its registration type still describes synchronous
generators; the bootstrap contains a narrow cast for that discrepancy.

Stop worker, rebuild TypeScript, then start worker again:

```powershell
Set-Location labs\typescript
npm run check
npm run build
Set-Location ..\..
aspire resource worker start --apphost labs\typescript\lab-01-orchestration\start\AppHost\AppHost.csproj
```

## 4. Start and decide the durable order

Select **3. Start durable example**, then **4. Inspect durable state** until
`serializedCustomStatus` contains `AwaitingApproval`. Open the worker endpoint's
Scalar UI and call `POST /orders/{id}/decision` with the exact `proposalKey` from
that status and `approved: true`. `proposalKey` itself is a JSON string: preserve
its escaping when entering the request body. Inspect the same order until
`Completed`; verify its `approved` outcome.

Use **5. Inspect durable history** to find Validate, Price and Delivery schedules.
For a decline, start a new ID using Scalar `POST /orders/{id}` and set
`approved: false` for its exact proposal. A `202` only means the event was sent.
Compare with [solution/workflow.ts](solution/workflow.ts), then stop the AppHost.
