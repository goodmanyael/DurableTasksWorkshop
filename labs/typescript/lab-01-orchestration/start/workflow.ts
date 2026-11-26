import { createInterface } from "node:readline";
import { naiveOrder, serveApi } from "../../shared/api.js";
import { type Order, validateOrder } from "../../shared/contracts.js";

export async function runNaiveOrder(orderId: string): Promise<void> {
  console.log(`NAIVE order=${orderId} pid=${process.pid}; state exists only in this process.`);
  async function validate(): Promise<string> {
    console.log(`NAIVE step=1 Validate order=${orderId}`);
    return orderId;
  }
  async function price(validated: string): Promise<number> {
    console.log(`NAIVE step=2 Price order=${validated}`);
    return 20;
  }
  async function delivery(validated: string): Promise<string> {
    console.log(`NAIVE step=3 Delivery order=${validated}`);
    return "standard";
  }
  const validated = await validate();
  const quote = await price(validated);
  const estimate = await delivery(validated);
  console.log(`NAIVE AwaitingApproval order=${orderId} price=${quote} delivery=${estimate}`);
  console.log("Type approve or decline here. Stopping loses the order; there is no saved instance to query.");
  const input = createInterface({ input: process.stdin, crlfDelay: Infinity });
  let decision: string | undefined;
  for await (const line of input) {
    decision = line;
    break;
  }
  input.close();
  if (decision !== "approve" && decision !== "decline") {
    console.log("NAIVE state lost without a decision. Rerunning starts Validate, Price and Delivery again.");
    process.exitCode = 2;
    return;
  }
  console.log(decision === "approve" ? "approved" : "declined");
}

const [command, id] = process.argv.slice(2);
if (command === "naive" && id) {
  await runNaiveOrder(id);
} else if (!command || command === "api") {
  await serveApi({
    collection: "orders",
    orchestrator: "OrderWorkflow",
    validate: input => validateOrder(input as Order),
    example: id => ({ orderId: id, sku: "WIDGET", quantity: 1, approvalSeconds: 180 }),
    naive: naiveOrder
  });
} else {
  console.error("TS Lab 1: install the Durable Task packages and configure the client and worker in workflow.ts");
  process.exitCode = 1;
}
