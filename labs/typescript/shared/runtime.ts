import { OrchestrationContext, Task, TOrchestrator, OrchestrationStatus, NoOpLogger } from "@microsoft/durabletask-js";
import { DurableTaskAzureManagedClientBuilder, createAzureManagedWorkerBuilder } from "@microsoft/durabletask-js-azuremanaged";
import { Validate, Price, Delivery, Reserve, Finish, Specialist, Synthesize, withInventory } from "./activities.js";
import { type Order, validateOrder } from "./contracts.js";
import { naiveOrder, serveApi } from "./api.js";
import { stopTelemetry, workshopLogger } from "./telemetry.js";

type AsyncWorkflow = (ctx: OrchestrationContext, input: any) => AsyncGenerator<Task<any>, unknown, any>;

export async function run(workflow: AsyncWorkflow, runNaiveOrder: (orderId: string) => Promise<void>): Promise<void> {
  const [command, id, argument] = process.argv.slice(2);
  const [major, minor] = process.versions.node.split(".").map(Number);
  if (major < 22 || (major === 22 && minor < 13)) {
    throw new Error("This shared workspace requires Node.js 22.13+ for node:sqlite without a flag.");
  }
  if (command === "naive") {
    if (!id) {
      throw new Error("Usage: naive <orderId>");
    }
    await runNaiveOrder(id);
    return;
  }
  if (command === "stock") {
    console.log(JSON.stringify(withInventory(inventory => inventory.snapshot())));
    return;
  }
  const connection = process.env.DTS_CONNECTION;
  if (!connection) {
    throw new Error("Set DTS_CONNECTION using the exact private emulator/hub allocation.");
  }
  if (!command || command === "api" || command === "worker") {
    const worker = createAzureManagedWorkerBuilder(connection)
      .logger(workshopLogger)
      // Preview 0.4.0 executes async generators; its TOrchestrator declaration still says Generator.
      .addNamedOrchestrator("OrderWorkflow", workflow as unknown as TOrchestrator)
      .addActivity(Validate)
      .addActivity(Price)
      .addActivity(Delivery)
      .addActivity(Reserve)
      .addActivity(Finish)
      .addActivity(Specialist)
      .addActivity(Synthesize)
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
        stock: () => withInventory(inventory => inventory.snapshot()),
        stop: async () => {
          await worker.stop();
          await client.stop();
        }
      });
      return;
    }
    let stopping = false;
    const stop = async (): Promise<void> => {
      if (stopping) {
        return;
      }
      stopping = true;
      await worker.stop();
      await stopTelemetry();
    };
    for (const signal of ["SIGINT", "SIGTERM"] as const) {
      process.on(signal, () => {
        stop().catch(error => {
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
    if (!id) {
      throw new Error("Usage: worker | start <instanceId> <orderJson> | status/history/approve/decline <instanceId> | stock");
    }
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
          proposalKey: custom.proposalKey,
          approved: command === "approve"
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
