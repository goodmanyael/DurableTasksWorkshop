# Conference pass consistency — instructor reference

The directory name is legacy; Program.cs is a real conference-pass race, not widget-order code.
Three passes exist. A team allocation confirms two, then twelve engineers concurrently try
HoldSeat for the LAST pass. Exactly one hold succeeds; eleven are OutOfStock. Retrying the
winner reuses its immutable reservation, and repeated ConfirmSeat does not consume another pass.

```powershell
aspire start --apphost samples\order-stock-consistency\AppHost\AppHost.csproj --isolated
```

On **stock-consistency-demo → Actions**, select **Run twelve-engineer race**. Its result
contains the race checks and SQLite evidence path. Its HTTP endpoint also opens Scalar
with `POST /race`; each request uses an independent database. Open the **worker** HTTP endpoint to use Scalar for DTS pass approval,
cancellation and mismatch. For post-commit injection and cleanup, follow the
[instructor API guide](../completed-workshop/README.md#acts-35-inventory-and-agents).
It uses the independent ConferenceTrip worker, never a learner solution.
For a standalone inventory-only run:

```powershell
dotnet run --project samples\order-stock-consistency\StockConsistency.csproj --no-build --no-restore
```

Open the displayed HTTP address and call `POST /race` in Scalar.

SeatInventory adapts typed travel proposals to shared generic SQLite atomic transactions.
The store starts with conference-pass stock, not widgets. Stable keys are
`reserve:<tripId>:v1`, `confirm:<tripId>:v1`, `release:<tripId>:v1`; price validity and hold expiry
are separate. A hold is not a booking. No DTS/global ACID or exactly-once external-effect claim.
See [exact approval](../../docs/implementation.md#atomic-inventory-and-exact-human-approval).
