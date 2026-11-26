using System.Text.Json;

namespace Workshop.AppHost;

public static class HistoryEvidence
{
    public static JsonElement[] Events(string text, bool typescript) => typescript
        ? JsonSerializer.Deserialize<JsonElement>(text).EnumerateArray().Select(value => value.Clone()).ToArray()
        : text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();

    public static bool IsEvent(JsonElement value, string type) =>
        value.TryGetProperty("EventType", out var eventType) && eventType.GetString() == type ||
        value.TryGetProperty("type", out eventType) && eventType.ValueKind == JsonValueKind.String && eventType.GetString() == type ||
        value.TryGetProperty("eventType", out eventType) && eventType.ValueKind == JsonValueKind.String && eventType.GetString() == type;

    public static void AssertBasicsFanOut(JsonElement[] events, bool instructor = false)
    {
        var names = instructor ? new[] { "CheckEligibility", "FlightEstimate", "HotelEstimate" } :
            new[] { "Validate", "Price", "Delivery" };
        var schedules = events.Select((value, index) => (value, index))
            .Where(pair => IsEvent(pair.value, "TaskScheduled"))
            .ToDictionary(pair => pair.value.GetProperty(pair.value.TryGetProperty("Name", out _) ? "Name" : "name").GetString()!,
                pair => pair.index);
        if (schedules.Count != 3 || !names.All(schedules.ContainsKey))
        {
            throw new InvalidOperationException($"Expected {string.Join(", ", names)} schedules.");
        }
        var completions = events.Select((value, index) => (value, index))
            .Where(pair => IsEvent(pair.value, "TaskCompleted")).ToArray();
        if (completions.Length != 3 || schedules[names[0]] >= completions[0].index ||
            completions[0].index >= schedules[names[1]] || completions[0].index >= schedules[names[2]] ||
            schedules[names[1]] >= completions[1].index || schedules[names[2]] >= completions[1].index)
        {
            throw new InvalidOperationException("Validate must complete first; both estimate schedules must precede either estimate completion.");
        }
    }

    public static void AssertReserveRetry(JsonElement[] events, bool instructor = false)
    {
        var reserves = events.Count(value => IsEvent(value, "TaskScheduled") &&
            value.GetProperty("Name").GetString() == (instructor ? "HoldSeat" : "Reserve"));
        var failures = events.Count(value => IsEvent(value, "TaskFailed"));
        if (reserves != 2 || failures != 1)
        {
            throw new InvalidOperationException(
                $"Expected 2 Reserve schedules and 1 TaskFailed; got {reserves} and {failures}.");
        }
    }
}
