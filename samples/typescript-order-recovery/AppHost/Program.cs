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

var workspace = Path.Combine(root.FullName, "labs", "typescript");
var relative = Path.GetRelativePath(root.FullName, Path.GetFullPath("..\\workflow.ts", builder.AppHostDirectory));
var entry = Path.ChangeExtension(Path.Combine(workspace, "dist", relative), ".js");
if (!File.Exists(entry) ||
    !Directory.Exists(Path.Combine(workspace, "node_modules", "@microsoft", "durabletask-js")) ||
    !Directory.Exists(Path.Combine(workspace, "node_modules", "@microsoft", "durabletask-js-azuremanaged")))
{
    throw new InvalidOperationException(
        $"Missing TypeScript build/dependencies: {entry}. In labs\\typescript run npm ci, npm run check, npm run build first.");
}

var telemetry = Path.Combine(workspace, "dist", "labs", "typescript", "shared", "telemetry.js");
var api = builder.AddExecutable("worker", "node", root.FullName, "--import", new Uri(telemetry).AbsoluteUri, entry)
    .WithOtlpExporter()
    .WithHttpEndpoint(name: "http", env: "PORT")
    .WithHttpHealthCheck("/health")
    .WithEnvironment("DTS_CONNECTION", ReferenceExpression.Create(
        $"Endpoint={emulator.GetEndpoint("grpc")};TaskHub={hub};Authentication=None"))
    .WithEnvironment("WORKSHOP_STATE_DIR", state)
    .WithEnvironment("WORKSHOP_DB", database)
    .WaitFor(emulator);

var id = $"ts-{Guid.NewGuid():N}"[..11];
api.WithHttpCommand(
    path: $"/naive/trips/{id}",
    displayName: "1. Start naive example",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/naive/trips/{id}",
    displayName: "2. Inspect naive example",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/trips/{id}",
    displayName: "3. Start durable example",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto,
        PrepareRequest = context =>
        {
            context.Request.Content = JsonContent.Create(new
            {
                tripId = id,
                passes = 1,
                approvalSeconds = 180
            });
            return Task.CompletedTask;
        }
    });
api.WithHttpCommand(
    path: $"/trips/{id}",
    displayName: "4. Inspect durable state",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/trips/{id}/history",
    displayName: "5. Inspect durable history",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: "/stock",
    displayName: "Check conference passes",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });

await builder.Build().RunAsync();
