import { NoOpLogger, OrchestrationContext, OrchestrationStatus, Task, TOrchestrator } from "@microsoft/durabletask-js";
import { DurableTaskAzureManagedClientBuilder, DurableTaskAzureManagedWorkerBuilder } from "@microsoft/durabletask-js-azuremanaged";
import { Order, calculatePrice, estimateDelivery, validateOrder } from "../../shared/contracts.js";
import { naiveOrder, serveApi } from "../../shared/api.js";
import { stopTelemetry, workshopLogger } from "../../shared/telemetry.js";

type AsyncWorkflow = (ctx: OrchestrationContext, input: Order) => AsyncGenerator<Task<any>, unknown, any>;

export async function run(workflow: AsyncWorkflow, naive: (id: string) => Promise<void>): Promise<void> {
  const [command, id, argument] = process.argv.slice(2);
  if (command === "naive") {
    if (!id) throw new Error("Usage: naive <orderId>");
    await naive(id);
    return;
  }
  const connection = process.env.DTS_CONNECTION;
  if (!connection) throw new Error("Set DTS_CONNECTION using the exact private emulator/hub allocation.");
  if (!command || command === "api" || command === "worker") {
    const worker = new DurableTaskAzureManagedWorkerBuilder()
      .connectionString(connection)
      .logger(workshopLogger)
      // Preview 0.4.0 runs async generators, but TOrchestrator still declares Generator.
      .addNamedOrchestrator("OrderWorkflow", workflow as unknown as TOrchestrator)
      .addNamedActivity("Validate", (_, order: Order) => {
        validateOrder(order);
        return order;
      })
      .addNamedActivity("Price", (_, order: Order) => calculatePrice(order))
      .addNamedActivity("Delivery", (_, order: Order) => estimateDelivery(order))
      .build();
    await worker.start();
    if (command !== "worker") {
      const client = new DurableTaskAzureManagedClientBuilder()
        .connectionString(connection)
        .logger(workshopLogger)
        .build();
      await serveApi({
        collection: "orders",
        orchestrator: "OrderWorkflow",
        client,
        validate: input => validateOrder(input as Order),
        example: id => ({ orderId: id, sku: "WIDGET", quantity: 1, approvalSeconds: 180 }),
        naive: naiveOrder,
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
        if (stopping) return;
        stopping = true;
        worker.stop().then(stopTelemetry).catch(error => {
          console.error(error);
          process.exitCode = 1;
        });
      });
    }
    console.log("WORKSHOP TS WORKER READY");
    return;
  }
  const client = new DurableTaskAzureManagedClientBuilder()
    .connectionString(connection)
    .logger(new NoOpLogger())
    .build();
  try {
    if (!id) throw new Error("Usage: start <instanceId> <orderJson> | status/history/approve/decline <instanceId>");
    switch (command) {
      case "start": {
        const order = JSON.parse(argument ?? "{}");
        validateOrder(order);
        console.log(await client.scheduleNewOrchestration("OrderWorkflow", order, id));
        break;
      }
      case "status": {
        const state = await client.getOrchestrationState(id, true);
        const names: Record<number, string> = {
          [OrchestrationStatus.RUNNING]: "Running",
          [OrchestrationStatus.COMPLETED]: "Completed",
          [OrchestrationStatus.FAILED]: "Failed",
          [OrchestrationStatus.TERMINATED]: "Terminated",
          [OrchestrationStatus.PENDING]: "Pending",
          [OrchestrationStatus.SUSPENDED]: "Suspended",
          [OrchestrationStatus.CONTINUED_AS_NEW]: "ContinuedAsNew"
        };
        console.log(JSON.stringify(state ? { ...state, runtimeStatus: names[state.runtimeStatus] } : null));
        break;
      }
      case "history":
        console.log(JSON.stringify(await client.getOrchestrationHistory(id)));
        break;
      case "approve":
      case "decline": {
        const state = await client.getOrchestrationState(id, true);
        const custom = JSON.parse(state?.serializedCustomStatus ?? "{}");
        if (state?.runtimeStatus !== OrchestrationStatus.RUNNING ||
            custom.phase !== "AwaitingApproval" || !custom.proposalKey) {
          throw new Error("Wait for AwaitingApproval before deciding; inspect the immutable proposal first.");
        }
        await client.raiseOrchestrationEvent(id, "Approval", {
          proposalKey: custom.proposalKey, approved: command === "approve"
        });
        console.log("Decision dispatched; poll status for the business outcome.");
        break;
      }
      default:
        throw new Error(`Unknown command: ${command}`);
    }
  } finally {
    await client.stop();
  }
}
