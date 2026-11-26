using System.Collections.Concurrent;

namespace Workshop;

public sealed record NaiveOrder(string OrderId, string Validation, string Price, string Delivery, string Status);

public static class OrderActivities
{
    public static string Validate(string orderId)
    {
        if (string.IsNullOrWhiteSpace(orderId))
        {
            throw new ArgumentException("Order ID is required.", nameof(orderId));
        }
        Console.WriteLine($"ACTIVITY Validate order={orderId}");
        return "Validated";
    }

    public static string Price(string orderId)
    {
        Console.WriteLine($"ACTIVITY Price order={orderId}");
        return "125.00 USD";
    }

    public static string Delivery(string orderId)
    {
        Console.WriteLine($"ACTIVITY Delivery order={orderId}");
        return "3 business days";
    }
}

public sealed class NaiveOrders
{
    private readonly ConcurrentDictionary<string, NaiveOrder> orders = new();

    public NaiveOrder Start(string orderId)
    {
        var validation = OrderActivities.Validate(orderId);
        var price = OrderActivities.Price(orderId);
        var delivery = OrderActivities.Delivery(orderId);
        var order = new NaiveOrder(orderId, validation, price, delivery, "AwaitingApproval");
        if (!orders.TryAdd(orderId, order))
        {
            throw new InvalidOperationException("The naive order already exists in this process.");
        }
        return order;
    }

    public NaiveOrder? Get(string orderId)
    {
        return orders.GetValueOrDefault(orderId);
    }

    public bool Decide(string orderId, bool approve)
    {
        while (orders.TryGetValue(orderId, out var current))
        {
            if (current.Status != "AwaitingApproval")
            {
                return false;
            }
            if (orders.TryUpdate(orderId, current with { Status = approve ? "Approved" : "Declined" }, current))
            {
                return true;
            }
        }
        return false;
    }
}

public static class Lab1Api
{
    public static void MapNaiveEndpoints(WebApplication app)
    {
        app.MapPost("/naive/orders/{orderId}", (string orderId, NaiveOrders orders) =>
        {
            try
            {
                return Results.Created($"/naive/orders/{Uri.EscapeDataString(orderId)}", orders.Start(orderId));
            }
            catch (InvalidOperationException exception)
            {
                return Results.Conflict(exception.Message);
            }
        });
        app.MapGet("/naive/orders/{orderId}", (string orderId, NaiveOrders orders) =>
            orders.Get(orderId) is { } order ? Results.Ok(order) : Results.NotFound());
        app.MapPost("/naive/orders/{orderId}/decision", (string orderId, bool approve, NaiveOrders orders) =>
        {
            if (orders.Get(orderId) is null)
            {
                return Results.NotFound();
            }
            return orders.Decide(orderId, approve) ? Results.Ok(orders.Get(orderId)) : Results.Conflict();
        });
    }
}
