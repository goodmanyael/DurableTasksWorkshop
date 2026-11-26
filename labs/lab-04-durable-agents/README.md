# Lab 4 — Durable agent session and recorded result

**Time:** 25 minutes. **Goal:** run a scripted agent through the durable boundary,
recover its session, and avoid regenerating a recorded order explanation.

## What you are building

An assistant explains an immutable inventory proposal without changing or approving
it. The provider is `ScriptedChatClient`: its responses are fixed, not a real LLM.
The durable agent integration stores session/turn state in DTS. A provider call
interrupted before checkpointing can repeat; this is not an exactly-once guarantee.

The starter has the previous labs' completed work. Edit only `AgentTurnAsync` in
[start/OrderWorkflow.cs](start/OrderWorkflow.cs).

## Setup and implementation

Complete [Lab 1 setup](../lab-01-orchestration/README.md#setup), then:

```powershell
aspire start --apphost labs\lab-04-durable-agents\start\AppHost\AppHost.csproj --isolated
```

The prepared host registers `Support`, `Policy` and `Tone`. Keep the existing
`using Microsoft.Agents.AI.DurableTask;` and replace the TODO method with:

```csharp
public static async Task<string> AgentTurnAsync(TaskOrchestrationContext context, string prompt, bool starter)
{
    var agent = context.GetAgent("Support");
    var session = await agent.CreateSessionAsync();
    var response = await agent.RunAsync(prompt, session);
    return response.Text;
}
```

`GetAgent` returns a durable proxy, not a direct chat client. Its session routes
the provider turn through the durable agent entity; the orchestration coordinates
the recorded result. It does not grant authority to approve, purchase or refund.

Rebuild only worker and wait for health:

```powershell
aspire resource worker rebuild --apphost labs\lab-04-durable-agents\start\AppHost\AppHost.csproj
```

## 1. Continue a session after restart

Select **1. Chat turn 1**, stop and start only worker, then select **2. Recall after
restart**. The second response should retain Ada and order 42. The session-address
file is local, while the conversation is managed by the durable agent; keep both
the state directory and emulator running. This chat path does not exercise your
TODO, so continue to the AI order.

## 2. Recover and cancel an AI order

1. Select **Check stock** and **Inspect provider evidence**. Note the starting stock
   and number of provider records.
2. Select **3. Start AI order** and then **4. Inspect proposal and draft** until
   `AwaitingApproval`. Note the immutable proposal, draft and provider count.
3. Stop/start only worker, leaving the emulator running. Inspect the same order and
   select **5. Cancel after restart** before its hold deadline.
4. Inspect the terminal outcome and stock. Expect `CancelledOrTimedOut` and the hold
   released. Compare provider evidence: a completed, recorded explanation should not
   create an additional provider record during replay.

If the deadline expires, inspect the existing timeout and released stock rather
than starting a replacement under the same ID. Open the worker endpoint's Scalar
UI to call `/chat/{sessionKey}`, `/orders/{orderId}/start/ai`, status, history,
decision, cancellation, stock and evidence endpoints with fresh IDs.

Compare with [solution/OrderWorkflow.cs](solution/OrderWorkflow.cs), then stop the
AppHost when finished.
