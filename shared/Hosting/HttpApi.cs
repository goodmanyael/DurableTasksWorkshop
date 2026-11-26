using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Agents.AI;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Scalar.AspNetCore;
using Workshop;

public static class WorkshopHttpApi
{
    public static async Task RunAsync(WebApplication app, Inventory inventory, string stateDirectory)
    {
        app.MapDefaultEndpoints();
        app.MapOpenApi();
        app.MapScalarApiReference(options =>
            options.DisableTelemetry().DisableAgent().HideDeveloperTools().HideClientButton().DisableDefaultFonts());
        app.MapGet("/", () => Results.Redirect("/scalar/v1")).ExcludeFromDescription();
        Lab1Api.MapNaiveEndpoints(app);

        var client = app.Services.GetRequiredService<DurableTaskClient>();
        app.MapPost("/orders/{orderId}/start/{stage}", async (string orderId, string stage, CancellationToken token) =>
        {
            var name = stage switch
            {
                "basics" => "Basics",
                "inventory" => "Order",
                "ai" => "OrderAI",
                _ => null
            };
            if (name is null || string.IsNullOrWhiteSpace(orderId))
            {
                return Results.BadRequest("Specify an order ID and stage basics, inventory or ai.");
            }
            var instanceId = await client.ScheduleNewOrchestrationInstanceAsync(name, new OrderRequest(orderId),
                new StartOrchestrationOptions { InstanceId = $"{stage}-{orderId}" }, token);
            return Results.Accepted($"/orders/{Uri.EscapeDataString(instanceId)}", new { instanceId });
        });
        app.MapGet("/orders/{instanceId}", async (string instanceId, CancellationToken token) =>
        {
            var state = await client.GetInstanceAsync(instanceId, true, token);
            return state is null ? Results.NotFound() : Results.Ok(new
            {
                state.InstanceId,
                RuntimeStatus = state.RuntimeStatus.ToString(),
                state.SerializedCustomStatus,
                state.SerializedOutput,
                state.FailureDetails
            });
        });
        app.MapGet("/orders/{instanceId}/history", async (string instanceId, CancellationToken token) =>
        {
            var history = await client.GetOrchestrationHistoryAsync(instanceId, token);
            var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
            return Results.Ok(history.Select(item => JsonSerializer.SerializeToElement(item, item.GetType(), options)));
        });
        app.MapPost("/orders/{instanceId}/decision", async (string instanceId, Decision decision, CancellationToken token) =>
        {
            if (string.IsNullOrWhiteSpace(decision.ProposalId))
            {
                return Results.BadRequest("Proposal ID is required.");
            }
            await client.RaiseEventAsync(instanceId, "decision", decision, token);
            return Results.Accepted();
        });
        app.MapPost("/orders/{instanceId}/cancel", async (string instanceId, CancellationToken token) =>
        {
            await client.RaiseEventAsync(instanceId, "cancel", "User requested cancellation", token);
            return Results.Accepted();
        });
        app.MapGet("/stock", () => Results.Ok(new { available = inventory.Available() }));
        app.MapGet("/evidence", () => Results.Content(inventory.Evidence(), "application/json"));
        app.MapGet("/orders/{orderId}/reservations/{reservationId}/evidence", (string orderId, string reservationId) =>
            Results.Content(inventory.ReservationEvidence(orderId, reservationId), "application/json"));
        app.MapPost("/tickets/{ticketId}", async (string ticketId, WorkshopMessage message, CancellationToken token) =>
        {
            if (string.IsNullOrWhiteSpace(message.Text))
            {
                return Results.BadRequest("Ticket text is required.");
            }
            var id = await client.ScheduleNewOrchestrationInstanceAsync("Triage", new TriageRequest(ticketId, message.Text),
                new StartOrchestrationOptions { InstanceId = $"triage-{ticketId}" }, token);
            return Results.Accepted($"/orders/{Uri.EscapeDataString(id)}", new { instanceId = id });
        });
        async Task<IResult> Chat(string sessionKey, WorkshopMessage message, CancellationToken token)
        {
            if (sessionKey.Length == 0 || sessionKey.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_') ||
                string.IsNullOrWhiteSpace(message.Text))
            {
                return Results.BadRequest("Use an ASCII session key and a non-empty message.");
            }
            var agent = app.Services.GetRequiredKeyedService<AIAgent>("Support");
            var directory = Path.Combine(stateDirectory, "sessions");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, $"{sessionKey}.json");
            var session = File.Exists(path)
                ? await agent.DeserializeSessionAsync(JsonSerializer.Deserialize<JsonElement>(await File.ReadAllTextAsync(path, token)), cancellationToken: token)
                : await agent.CreateSessionAsync(token);
            await File.WriteAllTextAsync(path, (await agent.SerializeSessionAsync(session, cancellationToken: token)).GetRawText(), token);
            return Results.Ok(new { text = (await agent.RunAsync(message.Text, session, cancellationToken: token)).Text });
        }
        app.MapPost("/chat/{sessionKey}", Chat);
        app.MapPost("/chat/{sessionKey}/continue", Chat);

        app.Logger.LogInformation("WORKER pid={ProcessId}; API and durable worker are running together.", Environment.ProcessId);
        await app.RunAsync();
    }
}

public sealed record WorkshopMessage(string Text);
