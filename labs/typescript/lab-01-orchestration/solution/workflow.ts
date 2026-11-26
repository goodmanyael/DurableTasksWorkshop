import { createInterface } from "node:readline";
import { OrchestrationContext, Task, whenAll } from "@microsoft/durabletask-js";
import { Order, Decision, proposalKey } from "../../shared/contracts.js";
import { run } from "./runtime.js";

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

await run(orderOrchestration, runNaiveOrder);
