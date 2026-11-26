import { OrchestrationContext, Task, whenAll, whenAny } from "@microsoft/durabletask-js";
import { Order, Proposal, Decision, proposalKey } from "./contracts.js";

export async function* recover(
  ctx: OrchestrationContext,
  order: Order,
  deadline: (ctx: OrchestrationContext, seconds: number) => Date
): AsyncGenerator<Task<any>, unknown, any> {
  const validated: Order = yield ctx.callActivity("Validate", order);
  const [price, delivery]: [number, string] = yield whenAll([
    ctx.callActivity("Price", validated),
    ctx.callActivity("Delivery", validated)
  ]);
  const proposal: Proposal = { order: validated, price, delivery };
  const key = proposalKey(proposal);
  const expires = deadline(ctx, validated.approvalSeconds);
  const timer = ctx.createTimer(expires);
  ctx.setCustomStatus({ phase: "AwaitingApproval", proposal, proposalKey: key, deadline: expires.toISOString() });
  while (true) {
    const approval = ctx.waitForExternalEvent("Approval");
    const winner: Task<any> = yield whenAny([approval, timer]);
    if (winner === timer) {
      return { outcome: "timed-out", proposal };
    }
    const decision: Decision = yield approval;
    if (decision?.proposalKey === key && typeof decision.approved === "boolean") {
      timer.cancel();
      return { outcome: decision.approved ? "approved" : "declined", proposal };
    }
  }
}
