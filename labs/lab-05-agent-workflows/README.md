# Lab 5 — Bounded multi-agent workflow

**Time:** 20 minutes. **Goal:** start two independent durable specialist turns,
join them and synthesize a draft without taking an external action.

## Choose your AI provider (Offline Scripted or GitHub Copilot)

Leave `WORKSHOP_AI_PROVIDER` unset for offline `scripted` responses. For live AI,
install and sign in to Copilot CLI via [preflight](../../docs/preflight.md#6-optional-install-and-authenticate-github-copilot-cli),
then verify `copilot --version` and `gh auth status`. Use your existing GitHub Copilot
license; no Foundry or Azure subscription is needed.

```powershell
$env:WORKSHOP_AI_PROVIDER = 'copilot'
# Optional: $env:WORKSHOP_COPILOT_MODEL = '<available-model-id>'
aspire start --apphost labs\lab-05-agent-workflows\start\AppHost\AppHost.csproj --isolated
```

Set `$env:WORKSHOP_AI_PROVIDER = 'scripted'` to return offline. Restart the AppHost
after changes and use fresh session/instance IDs when switching providers. Both modes
record `/evidence`; live wording varies and only current-request user turns are counted
for Copilot, whose runtime retains prior conversation history. Keep that runtime state
for recovery. Exact synthetic-output checks and automated validation assume `scripted`.

## What you are building

A shopper reports a damaged parcel. Policy and Tone each provide a scripted
recommendation; Support combines both into a draft. The output is not sent, and no
refund, booking or inventory action is authorized. The default provider is fixed and local,
not a model whose quality or routing is being evaluated.

The starter contains completed earlier labs, a registered `Triage` orchestration and
three named durable agents. Edit only `ExpertsAsync` in
[start/OrderWorkflow.cs](start/OrderWorkflow.cs).

## Setup and implementation

Complete [Lab 1 setup](../lab-01-orchestration/README.md#setup), then:

```powershell
aspire start --apphost labs\lab-05-agent-workflows\start\AppHost\AppHost.csproj --isolated
```

Keep the existing `using Microsoft.Agents.AI.DurableTask;` and replace the TODO with:

```csharp
public static async Task<string[]> ExpertsAsync(TaskOrchestrationContext context, TriageRequest request)
{
    async Task<string> RunExpertAsync(string name)
    {
        var agent = context.GetAgent(name);
        var session = await agent.CreateSessionAsync();
        var response = await agent.RunAsync(request.Text, session);
        return response.Text;
    }

    var policy = RunExpertAsync("Policy");
    var tone = RunExpertAsync("Tone");
    return await Task.WhenAll(policy, tone);
}
```

Each specialist has its own durable session. Both tasks are started before
`Task.WhenAll` joins them. `TriageAsync` then passes both recorded findings to
Support and exposes `DraftReady`; the orchestrator does not call the provider
directly. The unedited starter fails at the TODO.

Rebuild only worker and wait for health:

```powershell
aspire resource worker rebuild --apphost labs\lab-05-agent-workflows\start\AppHost\AppHost.csproj
```

## Run and inspect

1. Select **Check stock** and **Inspect provider evidence**. Note the initial state.
2. Select **1. Triage damaged parcel** and then **2. Inspect triage result** until
   `Completed`. Inspect `serializedCustomStatus` for both expert findings and the
   draft.
3. Select **Inspect provider evidence** again. Expect three new records: Policy and
   Tone in either order, then Support with both findings. Verify stock is unchanged.
4. Select **3. Triage second ticket**, then **4. Inspect second result**. Compare
   the fixed templates; this is not proof of intelligent routing or a real model.

For a fresh ticket, open the worker endpoint's Scalar UI and call
`POST /tickets/{ticketId}`:

```json
{
  "text": "My parcel arrived damaged. What should I do?"
}
```

Use the returned instance ID with `GET /orders/{instanceId}` and inspect
`GET /evidence`. A `202` is only dispatch; wait for a completed draft. Compare with
[solution/OrderWorkflow.cs](solution/OrderWorkflow.cs), then stop the AppHost.
