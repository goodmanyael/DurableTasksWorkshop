import { createInterface } from "node:readline";
import { OrchestrationContext, Task, RetryPolicy, whenAll, whenAny } from "../../labs/typescript/shared/sdk.js";
import { run } from "./runtime.js";
import type { ConferenceTrip, PassProposal } from "./seats.js";

export async function* TripWorkflow(ctx: OrchestrationContext, trip: ConferenceTrip): AsyncGenerator<Task<any>, unknown, any> {
  yield ctx.callActivity("CheckEligibility", trip);
  const estimates = yield whenAll([
    ctx.callActivity("FlightEstimate", trip),
    ctx.callActivity("HotelEstimate", trip)
  ]);
  const hold: { proposal: PassProposal; status: string } = yield ctx.callActivity("HoldSeat", trip, {
    retry: new RetryPolicy({ maxNumberOfAttempts: 3, firstRetryIntervalInMilliseconds: 250 })
  });
  const proposal = hold.proposal;
  if (hold.status !== "held") return { outcome: hold.status, proposal };
  const timer = ctx.createTimer(new Date(Math.min(proposal.holdExpiresAt, proposal.priceValidUntil)));
  ctx.setCustomStatus({ phase: "AwaitingApproval", proposal, proposalKey: proposal.proposalId, estimates });
  const approval = ctx.waitForExternalEvent("Approval");
  const winner: Task<any> = yield whenAny([approval, timer]);
  const decision = winner === approval ? yield approval : null;
  if (winner !== timer) timer.cancel();
  const approved = decision?.proposalKey === proposal.proposalId && decision?.approved === true;
  const outcome = yield ctx.callActivity("FinishSeat", { proposal, approved });
  const findings = yield whenAll(["Compliance", "Finance"].map(role =>
    ctx.callActivity("TravelExpert", { tripId: trip.tripId, role })));
  const triage = yield ctx.callActivity("TravelConcierge", { tripId: trip.tripId, outcome, findings });
  return { outcome, proposal, triage };
}

async function naive(tripId: string): Promise<void> {
  console.log(`NAIVE trip=${tripId} pid=${process.pid}; state exists only in this process.`);
  console.log("NAIVE step=1 CheckEligibility");
  console.log("NAIVE step=2 FlightEstimate $680.00 USD");
  console.log("NAIVE step=3 HotelEstimate 3 nights @ $220/night");
  console.log("NAIVE AwaitingApproval — manager: approve or decline");
  const input = createInterface({ input: process.stdin, crlfDelay: Infinity });
  let answer: string | undefined;
  for await (const line of input) { answer = line; break; }
  input.close();
  if (answer !== "approve" && answer !== "decline") {
    console.log("NAIVE state lost; rerun repeats every travel estimate.");
    process.exitCode = 2;
  } else console.log(answer === "approve" ? "approved" : "declined");
}

await run(TripWorkflow, naive);
