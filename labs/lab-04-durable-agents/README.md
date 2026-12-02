# Lab 4 — Durable agent session and recorded result

**Time:** 25 minutes. **Goal:** run a scripted agent through the durable boundary,
recover its session, and avoid regenerating a recorded order explanation.

## Choose your AI provider (Offline Scripted or GitHub Copilot)

The default is offline `scripted`. For live LLM responses, install Copilot CLI using
[preflight](../../docs/preflight.md#6-optional-install-and-authenticate-github-copilot-cli),
verify `copilot --version` and `gh auth status`, and finish Copilot CLI sign-in.
Your existing GitHub Copilot license is sufficient; no Foundry or Azure subscription is needed.
Before launching the AppHost:

```powershell
$env:WORKSHOP_AI_PROVIDER = 'copilot'
# Optional: $env:WORKSHOP_COPILOT_MODEL = '<available-model-id>'
aspire start --apphost labs\lab-04-durable-agents\start\AppHost\AppHost.csproj --isolated
```

Set `$env:WORKSHOP_AI_PROVIDER = 'scripted'` to return offline. Restart the AppHost
after changes and use fresh session/instance IDs when switching providers.
Both modes record `/evidence`; live wording varies and current-request evidence counts
do not include Copilot's stored conversation history. Keep Copilot runtime state for
session recovery; DTS does not recreate deleted Copilot sessions.
The exact synthetic text/turn-count checks below and automated scripts assume `scripted`.

## What you are building

An assistant explains an immutable inventory proposal without changing or approving
it. The default provider is `ScriptedChatClient`: its responses are fixed, not a real LLM.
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
