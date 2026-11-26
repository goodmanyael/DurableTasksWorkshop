import { ActivityContext, NoOpLogger, OrchestrationContext, OrchestrationStatus, Task, TOrchestrator,
  createAzureManagedWorkerBuilder, DurableTaskAzureManagedClientBuilder } from "../../labs/typescript/shared/sdk.js";
import { ConferenceTrip, PassProposal, validateTrip, withSeats } from "./seats.js";
import { serveApi } from "../../labs/typescript/shared/api.js";
import { stopTelemetry, workshopLogger } from "../../labs/typescript/shared/telemetry.js";

function CheckEligibility(_ctx: ActivityContext, trip: ConferenceTrip): string {
  return checkEligibility(trip);
}
function checkEligibility(trip: ConferenceTrip): string {
  validateTrip(trip);
  return "Eligible for conference travel";
}
function FlightEstimate(_ctx: ActivityContext, _trip: ConferenceTrip): string {
  return flightEstimate();
}
function flightEstimate(): string {
  return "$680.00 USD";
}
function HotelEstimate(_ctx: ActivityContext, _trip: ConferenceTrip): string {
  return hotelEstimate();
}
function hotelEstimate(): string {
  return "3 nights @ $220/night";
}
function HoldSeat(_ctx: ActivityContext, trip: ConferenceTrip): { proposal: PassProposal; status: string } {
  return withSeats(s => {
    const proposal = s.hold(trip);
    if (process.env.WORKSHOP_TS_FAIL_AFTER_RESERVE === trip.tripId && s.injectOnce(trip.tripId))
      throw new Error("Injected after HoldSeat commit before recorded result");
    return { proposal, status: s.status(trip.tripId) };
  });
}
function FinishSeat(_ctx: ActivityContext, input: { proposal: PassProposal; approved: boolean }): string {
  return withSeats(s => s.finish(input.proposal, input.approved));
}
function TravelExpert(_ctx: ActivityContext, input: { tripId: string; role: string }): unknown {
  if (input.role !== "Compliance" && input.role !== "Finance") throw new Error("Unknown travel expert");
  return withSeats(s => s.draft(`${input.tripId}:${input.role}`, input, {
    role: input.role, recommendation: input.role === "Compliance"
      ? "Check authorization before cancelled-flight rebooking. No automatic booking."
      : "Compare replacement fare against manager-approved budget. No payout."
  }));
}
function TravelConcierge(_ctx: ActivityContext, input: { tripId: string; outcome: string; findings: unknown[] }): unknown {
  return withSeats(s => s.draft(`${input.tripId}:concierge`, input, {
    mode: "offline-scripted-activities", phase: "DraftReady", findings: input.findings,
    reply: `ConferenceTrip pass is ${input.outcome}. Cancelled-flight rebooking is a draft only; no booking or payout.`
  }));
}

export async function run(workflow: (ctx: OrchestrationContext, trip: ConferenceTrip) => AsyncGenerator<Task<any>, unknown, any>,
  naive: (tripId: string) => Promise<void>): Promise<void> {
  const [command, id, argument] = process.argv.slice(2);
  if (command === "naive") { await naive(id); return; }
  if (command === "stock") { console.log(JSON.stringify(withSeats(s => s.snapshot()))); return; }
  const connection = process.env.DTS_CONNECTION;
  if (!connection) throw new Error("Set the private DTS_CONNECTION");
  if (!command || command === "api" || command === "worker") {
    const worker = createAzureManagedWorkerBuilder(connection)
      .logger(workshopLogger)
      .addNamedOrchestrator("TripWorkflow", workflow as unknown as TOrchestrator)
      .addActivity(CheckEligibility).addActivity(FlightEstimate).addActivity(HotelEstimate)
      .addActivity(HoldSeat).addActivity(FinishSeat).addActivity(TravelExpert).addActivity(TravelConcierge).build();
    await worker.start();
    if (command !== "worker") {
      const client = new DurableTaskAzureManagedClientBuilder()
        .connectionString(connection)
        .logger(workshopLogger)
        .build();
      await serveApi({
        collection: "trips",
        orchestrator: "TripWorkflow",
        client,
        validate: input => validateTrip(input as ConferenceTrip),
        example: id => ({ tripId: id, passes: 1, approvalSeconds: 180 }),
        naive: id => {
          const trip = { tripId: id, passes: 1, approvalSeconds: 180 };
          return {
            trip,
            eligibility: checkEligibility(trip),
            flight: flightEstimate(),
            hotel: hotelEstimate()
          };
        },
        stock: () => withSeats(seats => seats.snapshot()),
        stop: async () => {
          await worker.stop();
          await client.stop();
        }
      });
      return;
    }
    let stopping = false;
    for (const signal of ["SIGINT", "SIGTERM"] as const) {
      process.on(signal, () => {
        if (stopping) {
          return;
        }
        stopping = true;
        worker.stop().then(stopTelemetry).catch(error => {
          console.error(error);
          process.exitCode = 1;
        });
      });
    }
    console.log("CONFERENCE TRIP TS WORKER READY");
    return;
  }
  const client = new DurableTaskAzureManagedClientBuilder().connectionString(connection).logger(new NoOpLogger()).build();
  try {
    switch (command) {
      case "start":
        const trip = JSON.parse(argument ?? "{}") as ConferenceTrip;
        validateTrip(trip);
        console.log(await client.scheduleNewOrchestration("TripWorkflow", trip, id));
        break;
      case "status":
        const state = await client.getOrchestrationState(id, true);
        console.log(JSON.stringify(state ? { ...state, runtimeStatus: {
          [OrchestrationStatus.RUNNING]: "Running", [OrchestrationStatus.COMPLETED]: "Completed",
          [OrchestrationStatus.FAILED]: "Failed", [OrchestrationStatus.PENDING]: "Pending",
          [OrchestrationStatus.SUSPENDED]: "Suspended", [OrchestrationStatus.CONTINUED_AS_NEW]: "ContinuedAsNew",
          [OrchestrationStatus.TERMINATED]: "Terminated"
        }[state.runtimeStatus] } : null));
        break;
      case "history": console.log(JSON.stringify(await client.getOrchestrationHistory(id))); break;
      case "approve":
      case "decline":
        const waiting = await client.getOrchestrationState(id, true);
        const custom = JSON.parse(waiting?.serializedCustomStatus ?? "{}");
        if (waiting?.runtimeStatus !== OrchestrationStatus.RUNNING || custom.phase !== "AwaitingApproval")
          throw new Error("Trip must be waiting for manager approval");
        await client.raiseOrchestrationEvent(id, "Approval", { proposalKey: custom.proposalKey, approved: command === "approve" });
        console.log("Manager decision dispatched; inspect ConferenceTrip outcome.");
        break;
      default: throw new Error("Use worker/start/status/history/approve/decline/stock/naive");
    }
  } finally { await client.stop(); }
}
