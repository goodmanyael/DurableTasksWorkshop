using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Workshop.AppHost;

public enum WorkshopAction
{
    Naive, StartBasics, ApproveBasics, DeclineBasics, StartRecovery, ApproveRecovery,
    Stock, ApproveInventory, CancelInventory, MismatchInventory, RetryAfterCommit,
    ChatFirst, ChatSecond, StartAi, CancelAi, Triage, SecondTicket,
    StartSample, ApproveSample, DeclineSample
}

public sealed record ActiveOrder(string InstanceId, string ProposalId, JsonElement CustomStatus,
    int Scheduled, int StockBefore, int ProviderCalls);

public sealed class DashboardActions(
    string executable, string entry, string root, string state, string database,
    Func<string> connection, bool starter, bool typescript, bool instructor = false)
{
    public string Connection() => connection();

    public async Task ExecuteAsync(WorkshopAction action, ILogger logger, CancellationToken token)
    {
        switch (action)
        {
            case WorkshopAction.Naive:
                await NaiveAsync(logger, token);
                break;
            case WorkshopAction.StartBasics:
                await StartAsync("basics", "active-order.json", logger, token);
                break;
            case WorkshopAction.ApproveBasics:
                await DecideAsync("active-order.json", "approve", "basics", logger, token, startIfMissing: true);
                break;
            case WorkshopAction.DeclineBasics:
                await StartAsync("basics", "active-decline.json", logger, token);
                await DecideAsync("active-decline.json", "decline", "basics", logger, token);
                break;
            case WorkshopAction.StartRecovery:
                await StartAsync("basics", "active-recovery.json", logger, token);
                logger.LogInformation("Now Stop only worker in Actions; then Start worker. Keep AppHost and dts-emulator running. Then click 2.");
                break;
            case WorkshopAction.ApproveRecovery:
                await DecideAsync("active-recovery.json", "approve", "basics", logger, token);
                break;
            case WorkshopAction.Stock:
                await CliAsync(logger, token, "stock");
                break;
            case WorkshopAction.StartSample:
                await StartAsync("sample", "active-sample.json", logger, token);
                break;
            case WorkshopAction.ApproveSample:
                await DecideAsync("active-sample.json", "approve", "sample", logger, token, startIfMissing: true);
                break;
            case WorkshopAction.DeclineSample:
                await StartAsync("sample", "active-sample-decline.json", logger, token);
                await DecideAsync("active-sample-decline.json", "decline", "sample", logger, token);
                break;
            case WorkshopAction.ApproveInventory:
                await StartAsync("inventory", "active-inventory.json", logger, token);
                await DecideAsync("active-inventory.json", "approve", "inventory", logger, token);
                break;
            case WorkshopAction.CancelInventory:
                await StartAsync("inventory", "active-cancel.json", logger, token);
                await DecideAsync("active-cancel.json", "cancel", "inventory", logger, token);
                break;
            case WorkshopAction.MismatchInventory:
                await StartAsync("inventory", "active-mismatch.json", logger, token);
                await DecideAsync("active-mismatch.json", "mismatch", "inventory", logger, token);
                break;
            case WorkshopAction.RetryAfterCommit:
                await RetryAfterCommitAsync(logger, token);
                break;
            case WorkshopAction.ChatFirst:
                await ChatAsync(false, logger, token);
                break;
            case WorkshopAction.ChatSecond:
                await ChatAsync(true, logger, token);
                break;
            case WorkshopAction.StartAi:
                await StartAsync("ai", "active-ai.json", logger, token);
                logger.LogInformation("Read saved immutable proposal/draft/provider count. Stop / Start worker only; then cancel the saved AI request.");
                break;
            case WorkshopAction.CancelAi:
                await CancelAiOrderAsync(logger, token);
                break;
            case WorkshopAction.Triage:
            case WorkshopAction.SecondTicket:
                await TriageAsync(action == WorkshopAction.SecondTicket, logger, token);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action));
        }
    }

    private async Task NaiveAsync(ILogger logger, CancellationToken token)
    {
        var id = NewId("naive");
        var killAtApproval = instructor && !typescript;
        var first = await ProcessAsync(["naive", id], logger, token, expectedExit: 2,
            terminateAtApproval: killAtApproval);
        var second = await ProcessAsync(["naive", id], logger, token, stdin: "decline");
        foreach (var text in new[] { first, second })
        {
            Require(Enumerable.Range(1, 3).All(number => text.Contains($"step={number} ", StringComparison.Ordinal)),
                "Naive run must execute all three steps.");
            Require(text.Contains("NAIVE AwaitingApproval", StringComparison.Ordinal),
                "Naive run must reach the approval wait.");
        }
        Require(second.Contains("declined", StringComparison.OrdinalIgnoreCase), "Naive rerun must receive the decision.");
        if (killAtApproval)
        {
            logger.LogInformation("Same ID {Id}: process terminated while waiting for approval, all 3 steps repeated on rerun. No DTS instance was created.", id);
        }
        else
        {
            Require(first.Contains("state lost", StringComparison.Ordinal), "Naive EOF must lose the in-process wait.");
            logger.LogInformation("Same ID {Id}: stdin closed at approval, process exited, all 3 steps repeated on rerun. No DTS instance was created.", id);
        }
    }

    private async Task CancelAiOrderAsync(ILogger logger, CancellationToken token)
    {
        var active = await LoadAsync<ActiveOrder>("active-ai.json", token);
        var status = await StatusAsync(active.InstanceId, logger, token);
        if (status.RuntimeStatus != "Completed")
        {
            await DecideAsync("active-ai.json", "cancel", "ai", logger, token);
            return;
        }
        var stock = await StockAsync(logger, token);
        var calls = (await EvidenceAsync(logger, token)).GetArrayLength();
        AssertCancelledAiEvidence(active, status.Output, stock, calls);
        logger.LogInformation("Saved AI order {Instance} already Completed: {Output}; stock restored={Stock}; provider calls unchanged={Calls}. No replacement order or cancellation was sent.",
            active.InstanceId, status.Output, stock, calls);
    }

    public static void AssertCancelledAiEvidence(ActiveOrder active, string output, int stock, int calls)
    {
        Require(Outcome(output) == "CancelledOrTimedOut",
            $"Saved AI order has an unexpected terminal outcome: {output}; refusing replacement/cancellation.");
        Require(stock == active.StockBefore, $"Saved AI order stock not restored: expected {active.StockBefore}, got {stock}.");
        Require(calls == active.ProviderCalls, $"Provider calls changed after saved AI explanation: {active.ProviderCalls} → {calls}.");
    }

    private async Task RetryAfterCommitAsync(ILogger logger, CancellationToken token)
    {
        Require(!typescript, "This action uses the .NET Reserve post-commit injection.");
        var id = NewId("retry");
        const string requestFile = "reserve-retry-request.json";
        await SaveAsync(requestFile, id, token);
        try
        {
            var active = await StartAsync("inventory", "active-retry.json", logger, token, id);
            var history = await CliAsync(logger, token, "history", active.InstanceId);
            HistoryEvidence.AssertReserveRetry(HistoryEvidence.Events(history, false), instructor);
            Require(File.Exists(Path.Combine(state, $"injected-reserve-{id}")),
                "The actual worker post-commit injection marker is missing.");
            var reservation = active.CustomStatus.GetProperty("proposal").GetProperty("reservationId").GetString()!;
            await AssertReservationAsync("Active");
            logger.LogInformation("Retry evidence: 2 hold activity schedules, 1 TaskFailed, 1 recorded business reservation; stock {Before} → {Held}. This is a hold, NOT confirmation.",
                active.StockBefore, active.StockBefore - 1);
            await DecideAsync("active-retry.json", "cancel", "inventory", logger, token);
            await AssertReservationAsync("Released");
            logger.LogInformation("Retry cleanup verified: Completed cancellation, reservation Released, stock restored={Stock}; no confirmation sent.", active.StockBefore);

            async Task AssertReservationAsync(string expectedState)
            {
                var evidence = JsonSerializer.Deserialize<JsonElement>(
                    await CliAsync(logger, token, "reservation-evidence", id, reservation));
                Require(evidence.GetProperty("reserveOperations").GetInt32() == 1 &&
                    evidence.GetProperty("reservations").GetInt32() == 1 &&
                    evidence.GetProperty("state").GetString() == expectedState,
                    $"Expected one reserve operation/one {expectedState} reservation: {evidence}");
            }
        }
        catch
        {
            logger.LogWarning("Retry action did not verify cleanup. Inspect saved active-retry.json, instance history and stock; an outstanding hold may remain until cancellation/expiry. No confirmation was sent.");
            throw;
        }
        finally
        {
            File.Delete(StatePath(requestFile));
        }
    }

    private async Task<ActiveOrder> StartAsync(string stage, string file, ILogger logger, CancellationToken token,
        string? orderId = null)
    {
        if (File.Exists(StatePath(file)))
        {
            var old = await LoadAsync<ActiveOrder>(file, token);
            var status = await StatusAsync(old.InstanceId, logger, token);
            Require(status.RuntimeStatus is "Completed" or "Failed" or "Terminated",
                $"Saved order {old.InstanceId} is still active. Decide/cancel it before starting another; do not orphan holds.");
        }
        var stockBefore = stage == "basics" ? -1 : await StockAsync(logger, token);
        var providerBefore = stage == "ai" ? (await EvidenceAsync(logger, token)).GetArrayLength() : 0;
        var id = orderId ?? NewId(stage);
        var instance = typescript ? id : $"{stage}-{id}";
        if (typescript)
        {
            var order = instructor
                ? JsonSerializer.Serialize(new { tripId = id, passes = 1, approvalSeconds = 180 })
                : JsonSerializer.Serialize(new { orderId = id, sku = "WIDGET", quantity = 1, approvalSeconds = 180 });
            await CliAsync(logger, token, "start", instance, order);
        }
        else
        {
            await CliAsync(logger, token, "start", id, stage, starter ? "starter" : "complete");
        }
        await SaveAsync(file, new ActiveOrder(instance, "", JsonSerializer.Deserialize<JsonElement>("{}"),
            0, stockBefore, providerBefore), token);
        var waiting = await WaitAsync(instance, waiting: true, logger, token);
        var custom = waiting.CustomStatus;
        var proposalId = ProposalId(custom, typescript);
        var scheduled = await HistoryAsync(instance, logger, token);
        if (stage == "basics")
        {
            Require(scheduled == 3, $"Basics must have exactly 3 TaskScheduled records, found {scheduled}.");
        }
        if (stage != "basics")
        {
            Require(await StockAsync(logger, token) == stockBefore - (typescript && !instructor ? 0 : 1),
                "Waiting inventory order must have the expected hold/stock allocation.");
            logger.LogInformation("Hold/deadline/immutable proposal: {Custom}", custom.GetRawText());
        }
        var calls = stage == "basics" ? 0 : typescript
            ? JsonSerializer.Deserialize<JsonElement>(await CliAsync(logger, token, "stock")).GetProperty("turns").GetArrayLength()
            : (await EvidenceAsync(logger, token)).GetArrayLength();
        if (stage == "ai")
        {
            Require(calls == providerBefore + 1, "AI explanation must add exactly one provider record before the wait.");
        }
        var active = new ActiveOrder(instance, proposalId, custom.Clone(), scheduled, stockBefore, calls);
        await SaveAsync(file, active, token);
        logger.LogInformation("Saved {Instance} / exact proposal {Proposal} to {File}; schedules={Schedules}; providerCalls={Calls}",
            instance, proposalId, StatePath(file), scheduled, calls);
        return active;
    }

    private async Task DecideAsync(string file, string decision, string stage, ILogger logger,
        CancellationToken token, bool startIfMissing = false)
    {
        if (startIfMissing && !File.Exists(StatePath(file)))
        {
            await StartAsync(stage, file, logger, token);
        }
        var active = await LoadAsync<ActiveOrder>(file, token);
        var waiting = await StatusAsync(active.InstanceId, logger, token);
        Require(waiting.RuntimeStatus == "Running" && Phase(waiting.CustomStatus) == "AwaitingApproval",
            "Saved instance is not waiting: it may have expired, completed or failed. Inspect its output; no replacement approval was sent.");
        Require(ProposalId(waiting.CustomStatus, typescript) == active.ProposalId &&
            JsonElement.DeepEquals(waiting.CustomStatus, active.CustomStatus),
            "Saved immutable proposal/draft changed; refusing approval.");
        var before = await HistoryAsync(active.InstanceId, logger, token);
        if (typescript)
        {
            Require(decision is "approve" or "decline", "This TS CLI offers approve/decline, not .NET cancel or MAF sessions.");
            await CliAsync(logger, token, decision, active.InstanceId);
        }
        else if (decision == "cancel")
        {
            await CliAsync(logger, token, "cancel", active.InstanceId);
        }
        else
        {
            await CliAsync(logger, token, "decide", active.InstanceId,
                decision == "mismatch" ? $"wrong-{active.ProposalId}" : active.ProposalId,
                decision == "decline" ? "decline" : "approve");
        }
        var completed = await WaitAsync(active.InstanceId, waiting: false, logger, token);
        Require(completed.RuntimeStatus == "Completed", $"Expected Completed; got {completed.RuntimeStatus}.");
        var expected = decision switch
        {
            "mismatch" => "ProposalMismatch",
            "cancel" => "CancelledOrTimedOut",
            "decline" => typescript ? stage == "sample" ? "released" : "declined" : "Declined",
            _ => stage == "basics" ? typescript ? "approved" : "Approved (no inventory effects in basics)" :
                typescript ? "confirmed" : "Confirmed"
        };
        Require(Outcome(completed.Output) == expected, $"Expected exact outcome {expected}, got {completed.Output}.");
        var after = await HistoryAsync(active.InstanceId, logger, token, requireBasicsCompleted: stage == "basics");
        if (stage == "basics")
        {
            Require(before == active.Scheduled && after == before,
                $"Replay rescheduled activities: saved={active.Scheduled}, before={before}, after={after}.");
            logger.LogInformation("Schedules saved/before/after={Saved}/{Before}/{After}; no replay rescheduling.", active.Scheduled, before, after);
        }
        else
        {
            var stock = await StockAsync(logger, token);
            Require(stock == active.StockBefore - (decision == "approve" ? 1 : 0),
                $"Expected stock={active.StockBefore - (decision == "approve" ? 1 : 0)}, got {stock}.");
            logger.LogInformation("Stock before={Before}, final={After}; {Outcome}", active.StockBefore, stock, expected);
        }
        if (stage == "ai")
        {
            var calls = (await EvidenceAsync(logger, token)).GetArrayLength();
            Require(calls == active.ProviderCalls, $"Provider calls changed on replay/cancel: {active.ProviderCalls} → {calls}.");
            logger.LogInformation("Provider calls unchanged={Calls}; original immutable draft/proposal retained.", calls);
        }
        if (stage == "sample")
        {
            var snapshot = JsonSerializer.Deserialize<JsonElement>(await CliAsync(logger, token, "stock"));
            Require(snapshot.GetProperty("turns").GetArrayLength() == active.ProviderCalls + (instructor ? 3 : 4),
                "Expected three new scripted specialist records and one synthesis for this ticket.");
            var output = JsonSerializer.Deserialize<JsonElement>(completed.Output);
            Require(output.GetProperty("triage").GetProperty("mode").GetString() == "offline-scripted-activities",
                "TS sample must explicitly identify offline scripted activities, not MAF sessions.");
            logger.LogInformation("Inventory outcome={Outcome}; recorded specialist join + synthesis; offline scripted activities, no MAF session claim.", expected);
        }
    }

    private async Task ChatAsync(bool second, ILogger logger, CancellationToken token)
    {
        Require(!typescript, "TS workflow activities are not MAF durable sessions.");
        var file = "active-chat.json";
        var key = second ? await LoadAsync<string>(file, token) : NewId("ada");
        if (!second)
        {
            await SaveAsync(file, key, token);
        }
        var response = await CliAsync(logger, token, "chat", key, instructor
            ? second ? "What airport and meal note did I give you?" : "I am flying from TLV with dietary restriction vegetarian"
            : second ? "What is my name and order number?" : "My name is Ada and my order number is 42.");
        var rows = await EvidenceAsync(logger, token);
        var last = rows.EnumerateArray().Last();
        Require(last.GetProperty("userMessages").GetInt32() == (second ? 2 : 1), "Expected provider user-message count for this saved session.");
        Require(response.Contains(instructor ? "TLV" : "Ada", StringComparison.Ordinal) &&
            response.Contains(instructor ? "vegetarian" : "42", StringComparison.Ordinal),
            "Chat response must recall Ada and order 42.");
        logger.LogInformation("Saved session key={Key}; address file={Address}; user turn={Turn}", key,
            Path.Combine(state, "sessions", $"{key}.json"), second ? 2 : 1);
        if (!second)
        {
            logger.LogInformation("Stop / Start only worker; then click Chat Turn 2. Keep emulator running.");
        }
    }

    private async Task TriageAsync(bool second, ILogger logger, CancellationToken token)
    {
        Require(!typescript, "TS sample triage is part of its order workflow; approve/decline the order to inspect triage output.");
        var beforeStock = await StockAsync(logger, token);
        var beforeRows = (await EvidenceAsync(logger, token)).GetArrayLength();
        var id = NewId("ticket");
        await CliAsync(logger, token, "triage", id, instructor
            ? second ? "Another cancelled flight needs a replacement fare review." : "My conference flight was cancelled. Draft a rebooking exception."
            : second ? "A second customer asks about a late shipment." : "My parcel arrived damaged. Please help.",
            starter ? "starter" : "complete");
        var completed = await WaitAsync($"triage-{id}", waiting: false, logger, token);
        Require(completed.RuntimeStatus == "Completed", "Triage did not complete.");
        var rows = (await EvidenceAsync(logger, token)).EnumerateArray().Skip(beforeRows).ToArray();
        var roles = instructor ? new[] { "Compliance", "Finance", "TravelConcierge" } : new[] { "Policy", "Support", "Tone" };
        Require(rows.Length == 3 && rows.Select(row => row.GetProperty("agent").GetString()).Order()
            .SequenceEqual(roles), $"Expected exactly {string.Join(", ", roles)} provider records.");
        Require(Phase(completed.CustomStatus) == "DraftReady", "Expected persisted DraftReady status.");
        var supportPrompt = rows.Single(row => row.GetProperty("agent").GetString() == (instructor ? "TravelConcierge" : "Support"))
            .GetProperty("prompt").GetString()!;
        Require(supportPrompt.Contains(instructor ? "Compliance expert:" : "Policy expert:", StringComparison.Ordinal) &&
            supportPrompt.Contains(instructor ? "Finance expert:" : "Tone expert:", StringComparison.Ordinal), "Synthesis must contain both joined expert findings.");
        Require(await StockAsync(logger, token) == beforeStock, "Triage must not change inventory.");
        var drafts = rows.ToDictionary(row => row.GetProperty("agent").GetString()!,
            row => row.GetProperty("response").GetString());
        if (second)
        {
            var first = await LoadAsync<Dictionary<string, string?>>("first-triage.json", token);
            Require((instructor ? new[] { "Compliance", "Finance" } : new[] { "Policy", "Tone" }).All(name => drafts[name] == first[name]),
                "Scripted expert templates unexpectedly changed.");
            Require(drafts[instructor ? "TravelConcierge" : "Support"]!.Contains("user turns=1", StringComparison.Ordinal) &&
                drafts[instructor ? "TravelConcierge" : "Support"]!.Contains(instructor ? "synthetic draft" : "draft only", StringComparison.Ordinal),
                "Support synthesis must retain its synthetic, draft-only template.");
            logger.LogInformation("Second case: same fixed specialist templates, distinct synthesis input echo; not model reasoning quality.");
        }
        else
        {
            await SaveAsync("first-triage.json", drafts, token);
        }
        logger.LogInformation("3 provider records, draft-only Completed, unchanged stock={Stock}.", beforeStock);
    }

    private async Task<Status> WaitAsync(string id, bool waiting, ILogger logger, CancellationToken token)
    {
        while (true)
        {
            var status = await StatusAsync(id, logger, token);
            if (status.RuntimeStatus is "Failed" or "Terminated")
            {
                throw new InvalidOperationException($"Instance {id} {status.RuntimeStatus}: {status.Raw}. Untouched starters must fail at their actual NotImplemented exercise; no success fallback.");
            }
            if (waiting && status.RuntimeStatus == "Running" && Phase(status.CustomStatus) == "AwaitingApproval" ||
                !waiting && status.RuntimeStatus == "Completed")
            {
                return status;
            }
            Require(!waiting || status.RuntimeStatus != "Completed", $"Instance completed before approval wait: {status.Output}");
            await Task.Delay(500, token);
        }
    }

    private async Task<Status> StatusAsync(string id, ILogger logger, CancellationToken token)
    {
        var text = await CliAsync(logger, token, "status", id);
        using var document = JsonDocument.Parse(text);
        var value = document.RootElement;
        if (value.ValueKind == JsonValueKind.Null)
        {
            return new("Pending", default, "", text);
        }
        var runtime = value.GetProperty(typescript ? "runtimeStatus" : "RuntimeStatus").GetString()!;
        value.TryGetProperty(typescript ? "serializedCustomStatus" : "SerializedCustomStatus", out var serialized);
        var custom = serialized.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(serialized.GetString())
            ? JsonSerializer.Deserialize<JsonElement>(serialized.GetString()!) : default;
        value.TryGetProperty(typescript ? "serializedOutput" : "SerializedOutput", out var output);
        return new(runtime, custom, output.ValueKind == JsonValueKind.String ? output.GetString() ?? "" : "", text);
    }

    private async Task<int> HistoryAsync(string id, ILogger logger, CancellationToken token, bool requireBasicsCompleted = false)
    {
        var text = await CliAsync(logger, token, "history", id);
        var events = HistoryEvidence.Events(text, typescript);
        var scheduled = events.Count(value => HistoryEvidence.IsEvent(value, "TaskScheduled"));
        if (requireBasicsCompleted)
        {
            Require(events.Count(value => HistoryEvidence.IsEvent(value, "TaskCompleted")) == 3, "Expected exactly 3 TaskCompleted records.");
            HistoryEvidence.AssertBasicsFanOut(events, instructor);
        }
        logger.LogInformation("HISTORY instance={Id} TaskScheduled={Count}", id, scheduled);
        return scheduled;
    }

    private async Task<int> StockAsync(ILogger logger, CancellationToken token)
    {
        var text = await CliAsync(logger, token, "stock");
        return typescript
            ? JsonSerializer.Deserialize<JsonElement>(text).GetProperty("stock")[0].GetProperty("quantity").GetInt32()
            : int.Parse(text.Trim().Split("available=", StringSplitOptions.None).Last());
    }

    private async Task<JsonElement> EvidenceAsync(ILogger logger, CancellationToken token) =>
        JsonSerializer.Deserialize<JsonElement>(await CliAsync(logger, token, "evidence"));

    private Task<string> CliAsync(ILogger logger, CancellationToken token, params string[] arguments) =>
        ProcessAsync(arguments, logger, token);

    private async Task<string> ProcessAsync(string[] arguments, ILogger logger, CancellationToken token,
        int expectedExit = 0, string? stdin = null, bool terminateAtApproval = false)
    {
        var info = new ProcessStartInfo(executable)
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true
        };
        info.ArgumentList.Add(entry);
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
        info.Environment["DTS_CONNECTION"] = arguments[0] == "naive" ? "not-a-scheduler" : Connection();
        info.Environment["WORKSHOP_STATE_DIR"] = state;
        info.Environment["WORKSHOP_DB"] = database;
        info.Environment.Remove("WORKSHOP_FAIL_AFTER_COMMIT");
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Child CLI did not start.");
        using var stop = token.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
            }
        });
        var output = new StringBuilder();
        var terminatedAtApproval = false;
        async Task PumpAsync(StreamReader reader, bool error)
        {
            while (await reader.ReadLineAsync(token) is { } line)
            {
                if (error)
                {
                    logger.LogWarning("{Line}", line);
                }
                else
                {
                    output.AppendLine(line);
                    logger.LogInformation("{Line}", line);
                    if (arguments[0] == "naive" && line.Contains("NAIVE AwaitingApproval", StringComparison.Ordinal))
                    {
                        if (terminateAtApproval)
                        {
                            Require(!process.HasExited, "Naive process exited before it could be terminated at approval.");
                            process.Kill();
                            terminatedAtApproval = true;
                            logger.LogInformation("Terminated naive process pid={Pid} at the approval wait.", process.Id);
                        }
                        else
                        {
                            if (stdin is not null)
                            {
                                await process.StandardInput.WriteLineAsync(stdin.AsMemory(), token);
                            }
                            process.StandardInput.Close();
                        }
                    }
                }
            }
        }
        var stdout = PumpAsync(process.StandardOutput, false);
        var stderr = PumpAsync(process.StandardError, true);
        if (arguments[0] != "naive")
        {
            process.StandardInput.Close();
        }
        await process.WaitForExitAsync(token);
        await Task.WhenAll(stdout, stderr);
        if (terminateAtApproval)
        {
            Require(terminatedAtApproval, "Naive process did not reach the approval wait for termination.");
        }
        else
        {
            Require(process.ExitCode == expectedExit, $"CLI {arguments[0]} exited {process.ExitCode}, expected {expectedExit}; inspect worker Console.");
        }
        return output.ToString().Trim();
    }

    private string StatePath(string file) => Path.Combine(state, "dashboard", file);

    private async Task SaveAsync<T>(string file, T value, CancellationToken token)
    {
        var path = StatePath(file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var pending = path + ".pending";
        await File.WriteAllTextAsync(pending, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }), token);
        File.Move(pending, path, overwrite: true);
    }

    private async Task<T> LoadAsync<T>(string file, CancellationToken token)
    {
        var path = StatePath(file);
        Require(File.Exists(path), $"No saved {file}; run the preceding dashboard action first.");
        return JsonSerializer.Deserialize<T>(await File.ReadAllTextAsync(path, token))!;
    }

    private static string NewId(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..(prefix.Length + 9)];

    private static string Phase(JsonElement custom) => custom.ValueKind == JsonValueKind.Object &&
        custom.TryGetProperty("phase", out var phase) ? phase.GetString() ?? "" : "";

    public static string ProposalId(JsonElement custom, bool typescript)
    {
        if (typescript)
        {
            return custom.GetProperty("proposalKey").GetString()!;
        }
        return custom.TryGetProperty("proposalId", out var simple) ? simple.GetString()! :
            custom.GetProperty("proposal").GetProperty("proposalId").GetString()!;
    }

    public static string Outcome(string serialized)
    {
        var value = JsonSerializer.Deserialize<JsonElement>(serialized);
        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString()!;
        }
        return value.GetProperty(value.TryGetProperty("status", out _) ? "status" : "outcome").GetString()!;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed record Status(string RuntimeStatus, JsonElement CustomStatus, string Output, string Raw);
}
