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

var api = builder.AddProject("worker", Path.GetFullPath("..\\Workshop.csproj", builder.AppHostDirectory))
    .WithHttpEndpoint(name: "http")
    .WithHttpHealthCheck("/health")
    .WithEnvironment("DTS_CONNECTION", ReferenceExpression.Create(
        $"Endpoint={emulator.GetEndpoint("grpc")};TaskHub={hub};Authentication=None"))
    .WithEnvironment("WORKSHOP_STATE_DIR", state)
    .WithEnvironment("WORKSHOP_DB", database)
    .WithEnvironment("WORKSHOP_AI_PROVIDER", Environment.GetEnvironmentVariable("WORKSHOP_AI_PROVIDER") ?? "scripted")
    .WithEnvironment("WORKSHOP_COPILOT_MODEL", Environment.GetEnvironmentVariable("WORKSHOP_COPILOT_MODEL") ?? "")
    .WaitFor(emulator);

var id = $"demo-{Guid.NewGuid():N}"[..13];
api.WithHttpCommand(
    path: $"/naive/trips/{id}",
    displayName: "1. Start naive trip",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/naive/trips/{id}",
    displayName: "2. Inspect naive trip",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/trips/{id}",
    displayName: "3. Start durable trip",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/trips/basics-{id}",
    displayName: "4. Inspect durable trip",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/trips/basics-{id}/decision",
    displayName: "5. Approve durable trip",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto,
        PrepareRequest = context =>
        {
            context.Request.Content = JsonContent.Create(new
            {
                proposalId = $"trip-budget-{id}",
                approve = true
            });
            return Task.CompletedTask;
        }
    });
api.WithHttpCommand(
    path: $"/trips/{id}/generated",
    displayName: "6. Start generated trip (source generator)",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/trips/generated-{id}",
    displayName: "7. Inspect generated trip",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/trips/generated-{id}/decision",
    displayName: "8. Approve generated trip",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto,
        PrepareRequest = context =>
        {
            context.Request.Content = JsonContent.Create(new
            {
                proposalId = $"trip-budget-{id}",
                approve = true
            });
            return Task.CompletedTask;
        }
    });
api.WithHttpCommand(
    path: "/passes",
    displayName: "Inspect conference passes",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });

await builder.Build().RunAsync();
