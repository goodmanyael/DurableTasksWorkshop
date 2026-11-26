import type { ActivityContext } from "@microsoft/durabletask-js";
import { resolve } from "node:path";
import { Inventory } from "./inventory.js";
import { Order, calculatePrice, estimateDelivery, validateOrder } from "./contracts.js";

export function withInventory<T>(action: (inventory: Inventory) => T): T {
  const state = process.env.WORKSHOP_STATE_DIR;
  if (!state) {
    throw new Error("Set WORKSHOP_STATE_DIR to your private persistent state directory.");
  }
  const inventory = new Inventory(process.env.WORKSHOP_DB ?? resolve(state, "typescript-inventory.db"));
  try {
    return action(inventory);
  } finally {
    inventory.close();
  }
}

export function Validate(_context: ActivityContext, order: Order): Order {
  validateOrder(order);
  return order;
}

export function Price(_context: ActivityContext, order: Order): number {
  return calculatePrice(order);
}

export function Delivery(_context: ActivityContext, order: Order): string {
  return estimateDelivery(order);
}

export function Reserve(_context: ActivityContext, order: Order): string {
  return withInventory(inventory => {
    const status = inventory.reserve(order);
    if (process.env.WORKSHOP_TS_FAIL_AFTER_RESERVE === order.orderId && inventory.injectOnce(order.orderId)) {
      throw new Error("Injected after reserve commit, before the Durable activity result.");
    }
    return status;
  });
}

export function Finish(_context: ActivityContext, input: { order: Order; approved: boolean }): string {
  return withInventory(inventory => inventory.finish(input.order, input.approved));
}

export function Specialist(_context: ActivityContext, input: { ticket: string; role: string }): unknown {
  return withInventory(inventory => inventory.scriptedTurn(
    `${input.ticket}:${input.role}`, input, () => {
      switch (input.role) {
        case "Policy":
          return { role: "Policy", recommendation: "Keep the exact approved order; do not invent refunds." };
        case "Tone":
          return { role: "Tone", recommendation: "Use calm, concise language." };
        case "Support":
          return { role: "Support", recommendation: "Explain reservation expiry and recovery." };
        default:
          throw new Error("Unknown scripted specialist.");
      }
    }));
}

export function Synthesize(
  _context: ActivityContext,
  input: { ticket: string; outcome: string; findings: unknown[] }
): unknown {
  return withInventory(inventory => inventory.scriptedTurn(
    `${input.ticket}:Synthesis`, input, () => ({
      mode: "offline-scripted-activities",
      ticket: input.ticket,
      findings: input.findings,
      reply: `Your order outcome is ${input.outcome}. Recovery never creates a second reservation.`
    })));
}
