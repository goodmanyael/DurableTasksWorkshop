using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Client.AzureManaged;
using Microsoft.DurableTask.Worker;
using Microsoft.DurableTask.Worker.AzureManaged;
using Scalar.AspNetCore;
using Workshop;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddOpenApi();
builder.Services.AddSingleton<NaiveOrders>();

var connection = Environment.GetEnvironmentVariable("DTS_CONNECTION")
    ?? builder.Configuration["DurableTask:ConnectionString"];
if (string.IsNullOrWhiteSpace(connection))
{
    throw new InvalidOperationException("Set DurableTask:ConnectionString in appsettings.json or DTS_CONNECTION.");
}

builder.Services.AddDurableTaskWorker(worker =>
{
    worker.UseDurableTaskScheduler(connection);
    worker.AddTasks(registry =>
    {
        registry.AddOrchestratorFunc<OrderRequest, string>("Basics", OrderWorkflow.BasicsAsync);
        registry.AddActivityFunc<OrderRequest, string>("Validate", (_, request) =>
            Task.FromResult(OrderActivities.Validate(request.OrderId)));
        registry.AddActivityFunc<OrderRequest, string>("Price", (_, request) =>
            Task.FromResult(OrderActivities.Price(request.OrderId)));
        registry.AddActivityFunc<OrderRequest, string>("Delivery", (_, request) =>
            Task.FromResult(OrderActivities.Delivery(request.OrderId)));
    });
});
builder.Services.AddDurableTaskClient(client => client.UseDurableTaskScheduler(connection));

var app = builder.Build();
app.MapDefaultEndpoints();
app.MapOpenApi();
app.MapScalarApiReference(options =>
    options.DisableTelemetry().DisableAgent().HideDeveloperTools().HideClientButton().DisableDefaultFonts());
app.MapGet("/", () => Results.Redirect("/scalar/v1")).ExcludeFromDescription();
Lab1Api.MapNaiveEndpoints(app);
Lab1DurableApi.MapDurableEndpoints(app);

await app.RunAsync();
