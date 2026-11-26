using Aspire.Hosting.ApplicationModel;
using System.Net.Http.Json;

var builder = DistributedApplication.CreateBuilder(args);
var root = new DirectoryInfo(builder.AppHostDirectory);
while (!File.Exists(Path.Combine(root.FullName, "DurableAgentsWorkshop.slnx")))
{
    root = root.Parent ?? throw new InvalidOperationException("AppHost must be inside the workshop checkout.");
}
var hub = $"aspire-{Guid.NewGuid():N}"[..19];
var state = Path.Combine(root.FullName, ".workshop", hub);
var database = Path.Combine(state, "inventory.db");
var emulator = builder.AddContainer("dts-emulator", "mcr.microsoft.com/dts/dts-emulator")
    .WithImageSHA256("82ceb7df2fdfc2e22b0013c7b87b7a8e443bcd220d4fb37c32ced8ee23438719")
    .WithContainerName($"durable-workshop-{hub}")
    .WithEnvironment("DTS_TASK_HUB_NAMES", hub)
    .WithHttpEndpoint(targetPort: 8080, name: "grpc")
    .WithHttpEndpoint(targetPort: 8082, name: "dashboard")
    .WithHttpHealthCheck("/", endpointName: "dashboard");

var api = builder.AddProject("worker", Path.GetFullPath("..\\Lab03.Solution.csproj", builder.AppHostDirectory))
    .WithHttpEndpoint(name: "http")
    .WithHttpHealthCheck("/health")
    .WithEnvironment("DTS_CONNECTION", ReferenceExpression.Create(
        $"Endpoint={emulator.GetEndpoint("grpc")};TaskHub={hub};Authentication=None"))
    .WithEnvironment("WORKSHOP_STATE_DIR", state)
    .WithEnvironment("WORKSHOP_DB", database)
    .WaitFor(emulator);

var id = $"lab3-{Guid.NewGuid():N}"[..13];
api.WithEnvironment("WORKSHOP_FAIL_AFTER_COMMIT", $"reserve:{id}-retry");
api.WithHttpCommand(
    path: "/stock",
    displayName: "Check stock",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/orders/{id}/start/inventory",
    displayName: "1. Reserve order",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/orders/inventory-{id}",
    displayName: "2. Inspect proposal",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/orders/inventory-{id}/cancel",
    displayName: "Cancel order",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/orders/{id}-mismatch/start/inventory",
    displayName: "Start mismatch example",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/orders/inventory-{id}-mismatch/decision",
    displayName: "Reject mismatched proposal",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto,
        PrepareRequest = context =>
        {
            context.Request.Content = JsonContent.Create(new
            {
                proposalId = "not-the-approved-proposal",
                approve = true
            });
            return Task.CompletedTask;
        }
    });
api.WithHttpCommand(
    path: $"/orders/{id}-retry/start/inventory",
    displayName: "Start post-commit retry",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/orders/inventory-{id}-retry",
    displayName: "Inspect retry order",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/orders/inventory-{id}-retry/history",
    displayName: "Inspect retry history",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/orders/inventory-{id}-retry/cancel",
    displayName: "Cancel retry order",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto
    });

await builder.Build().RunAsync();
