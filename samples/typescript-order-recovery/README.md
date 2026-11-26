# TypeScript ConferenceTrip — completed example

This completed example uses Durable Task JS for conference travel, an atomic
SQLite pass store, and scripted specialist activities. The activities are not
Agent Framework durable-agent sessions or real model calls.

After [shared TypeScript preparation](../../labs/typescript/README.md#compatibility-and-one-shared-install):

```powershell
aspire start --apphost samples\typescript-order-recovery\AppHost\AppHost.csproj --isolated
```

Wait for healthy resources. Open the worker HTTP endpoint for Scalar. Its local
`/scalar.js` bundle and `/openapi.json` describe the API.

## Demonstrate recovery and approval

1. Use **1. Start naive example** and **2. Inspect naive example**. Restart only
   worker and inspect again: its in-memory wait is gone.
2. Use **3. Start durable example** and **4. Inspect durable state**. Wait for
   `AwaitingApproval`; inspect the pass proposal and key. Restart only worker and
   inspect the same instance again.
3. In Scalar, call `POST /trips/{id}/decision` with the exact `proposalKey` and
   `approved: true`. Poll status until completed; verify the pass is `confirmed`
   and the returned rebooking advice remains a draft.
4. Use **5. Inspect durable history** and **Check conference passes**. For decline,
   start a fresh trip in Scalar and send `approved: false`; its hold is released.

The hold, immutable proposal and inventory results are owned by SQLite. A repeated
activity may be delivered more than once, so the store recognizes the same
business operation. A draft does not book travel or authorize payment. Keep the
emulator running during worker restart; stopping the AppHost also stops its
memory-backed emulator. Dashboard IDs are fixed per AppHost, so use fresh IDs in
Scalar for additional trips.
