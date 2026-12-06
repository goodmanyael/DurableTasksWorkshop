using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;

namespace Workshop;

public static class Lab1DurableApi
{
    public static void MapDurableEndpoints(WebApplication app)
    {
        app.MapPost("/orders", (DurableTaskClient client, CancellationToken token) =>
            StartOrder($"lab1-{Guid.NewGuid():N}", client, token));
        app.MapPost("/orders/{orderId}", StartOrder);
        app.MapGet("/orders/{instanceId}", async (string instanceId, DurableTaskClient client, CancellationToken token) =>
        {
            var instance = await client.GetInstanceAsync(instanceId, true, token);
            return instance is null ? Results.NotFound() : Results.Ok(new
            {
                instance.InstanceId,
                RuntimeStatus = instance.RuntimeStatus.ToString(),
                instance.SerializedCustomStatus,
                instance.SerializedOutput,
                instance.FailureDetails
            });
        });
        app.MapGet("/orders/{instanceId}/history", async (string instanceId, DurableTaskClient client, CancellationToken token) =>
        {
            var history = await client.GetOrchestrationHistoryAsync(instanceId, token);
            var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
            return Results.Ok(history.Select(item => JsonSerializer.SerializeToElement(item, item.GetType(), options)));
        });
        app.MapPost("/orders/{instanceId}/decision", async (
            string instanceId, Decision decision, DurableTaskClient client, CancellationToken token) =>
        {
            if (string.IsNullOrWhiteSpace(decision.ProposalId))
            {
                return Results.BadRequest("Proposal ID is required.");
            }
            await client.RaiseEventAsync(instanceId, "decision", decision, token);
            return Results.Accepted();
        });
    }

    private static async Task<IResult> StartOrder(string orderId, DurableTaskClient client, CancellationToken token)
    {
        var instanceId = await client.ScheduleNewOrchestrationInstanceAsync("Basics", new OrderRequest(orderId),
            new StartOrchestrationOptions { InstanceId = $"basics-{orderId}" }, token);
        return Results.Accepted($"/orders/{Uri.EscapeDataString(instanceId)}", new { instanceId });
    }
}
