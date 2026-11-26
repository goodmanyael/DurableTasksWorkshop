import { createInterface } from "node:readline";
import { OrchestrationContext, Task } from "@microsoft/durabletask-js";
import { Order } from "../../shared/contracts.js";
import { recover } from "../../shared/recovery.js";
import { run } from "../../shared/runtime.js";

function deadline(ctx: OrchestrationContext, seconds: number): Date {
  // TODO: derive one absolute deadline from ctx.currentUtcDateTime, never Date.now().
  throw new Error("TODO TS Lab 2: implement deadline in this physical starter.");
}

async function* OrderWorkflow(ctx: OrchestrationContext, order: Order): AsyncGenerator<Task<any>, unknown, any> {
  return yield* recover(ctx, order, deadline);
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

await run(OrderWorkflow, runNaiveOrder);
