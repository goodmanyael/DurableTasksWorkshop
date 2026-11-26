using Aspire.Hosting.ApplicationModel;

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

var api = builder.AddProject("worker", Path.GetFullPath("..\\..\\completed-workshop\\Workshop.csproj", builder.AppHostDirectory))
    .WithHttpEndpoint(name: "http")
    .WithHttpHealthCheck("/health")
    .WithEnvironment("DTS_CONNECTION", ReferenceExpression.Create(
        $"Endpoint={emulator.GetEndpoint("grpc")};TaskHub={hub};Authentication=None"))
    .WithEnvironment("WORKSHOP_STATE_DIR", state)
    .WithEnvironment("WORKSHOP_DB", database)
    .WaitFor(emulator);

api.WithHttpCommand(
    path: "/passes",
    displayName: "Check conference pass availability",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });

builder.AddProject("stock-consistency-demo", Path.GetFullPath("..\\StockConsistency.csproj", builder.AppHostDirectory))
    .WithEnvironment("WORKSHOP_STATE_DIR", Path.Combine(state, "stock-consistency-demo"))
    .WithHttpEndpoint(name: "http")
    .WithHttpHealthCheck("/health")
    .WithHttpCommand("/race", "Run twelve-engineer race", commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto
    });

await builder.Build().RunAsync();
