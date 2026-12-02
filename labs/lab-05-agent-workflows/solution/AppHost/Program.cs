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

var api = builder.AddProject("worker", Path.GetFullPath("..\\Lab05.Solution.csproj", builder.AppHostDirectory))
    .WithHttpEndpoint(name: "http")
    .WithHttpHealthCheck("/health")
    .WithEnvironment("DTS_CONNECTION", ReferenceExpression.Create(
        $"Endpoint={emulator.GetEndpoint("grpc")};TaskHub={hub};Authentication=None"))
    .WithEnvironment("WORKSHOP_STATE_DIR", state)
    .WithEnvironment("WORKSHOP_DB", database)
    .WithEnvironment("WORKSHOP_AI_PROVIDER", Environment.GetEnvironmentVariable("WORKSHOP_AI_PROVIDER") ?? "scripted")
    .WithEnvironment("WORKSHOP_COPILOT_MODEL", Environment.GetEnvironmentVariable("WORKSHOP_COPILOT_MODEL") ?? "")
    .WaitFor(emulator);

var id = $"lab5-{Guid.NewGuid():N}"[..13];
api.WithHttpCommand(
    path: $"/tickets/{id}",
    displayName: "1. Triage damaged parcel",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto,
        PrepareRequest = context =>
        {
            context.Request.Content = JsonContent.Create(new
            {
                text = "My parcel arrived damaged. What should I do?"
            });
            return Task.CompletedTask;
        }
    });
api.WithHttpCommand(
    path: $"/orders/triage-{id}",
    displayName: "2. Inspect triage result",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/tickets/{id}-second",
    displayName: "3. Triage second ticket",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto,
        PrepareRequest = context =>
        {
            context.Request.Content = JsonContent.Create(new
            {
                text = "My delivery is late. What should I do?"
            });
            return Task.CompletedTask;
        }
    });
api.WithHttpCommand(
    path: $"/orders/triage-{id}-second",
    displayName: "4. Inspect second result",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: "/evidence",
    displayName: "Inspect provider evidence",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: "/stock",
    displayName: "Check stock",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });

await builder.Build().RunAsync();
