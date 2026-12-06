using Aspire.Hosting.ApplicationModel;
using System.Net.Http.Json;
using System.Text.Json;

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

var api = builder.AddProject("worker", Path.GetFullPath("..\\Lab01.Start.csproj", builder.AppHostDirectory))
    .WithHttpEndpoint(name: "http")
    .WithHttpHealthCheck("/health")
    .WithEnvironment("DTS_CONNECTION", ReferenceExpression.Create(
        $"Endpoint={emulator.GetEndpoint("grpc")};TaskHub={hub};Authentication=None"))
    .WithEnvironment("WORKSHOP_STATE_DIR", state)
    .WithEnvironment("WORKSHOP_DB", database)
    .WaitFor(emulator);

var id = $"lab1-{Guid.NewGuid():N}"[..13];
string? durableInstanceId = null;

string CurrentDurableInstanceId() =>
    durableInstanceId ?? throw new InvalidOperationException("Run '3. Start durable order' first.");

api.WithHttpCommand(
    path: $"/naive/orders/{id}",
    displayName: "1. Start naive order",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/naive/orders/{id}",
    displayName: "2. Inspect naive order",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: "/orders",
    displayName: "3. Start durable order",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        GetCommandResult = async context =>
        {
            if (!context.Response.IsSuccessStatusCode)
            {
                return CommandResults.Failure($"Request failed with status code {context.Response.StatusCode}");
            }
            var result = await context.Response.Content.ReadFromJsonAsync<JsonElement>(context.CancellationToken);
            durableInstanceId = result.GetProperty("instanceId").GetString()
                ?? throw new InvalidOperationException("The API did not return an instance ID.");
            return CommandResults.Success($"Started {durableInstanceId}", result.GetRawText(),
                CommandResultFormat.Json, displayImmediately: true);
        }
    });
api.WithHttpCommand(
    path: "/orders/current",
    displayName: "4. Inspect durable order",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto,
        PrepareRequest = context =>
        {
            var instanceId = CurrentDurableInstanceId();
            context.Request.RequestUri = new Uri(context.Request.RequestUri!, $"/orders/{instanceId}");
            return Task.CompletedTask;
        }
    });
api.WithHttpCommand(
    path: "/orders/current/decision",
    displayName: "5. Approve durable order",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto,
        PrepareRequest = async context =>
        {
            var instanceId = CurrentDurableInstanceId();
            var instance = await context.HttpClient.GetFromJsonAsync<JsonElement>(
                new Uri(context.Request.RequestUri!, $"/orders/{instanceId}"), context.CancellationToken);
            var serializedStatus = instance.GetProperty("serializedCustomStatus").GetString();
            if (instance.GetProperty("runtimeStatus").GetString() != "Running" ||
                string.IsNullOrEmpty(serializedStatus))
            {
                throw new InvalidOperationException("The order is not awaiting approval. Inspect its status first.");
            }
            using var status = JsonDocument.Parse(serializedStatus);
            if (status.RootElement.GetProperty("phase").GetString() != "AwaitingApproval")
            {
                throw new InvalidOperationException("The order is not awaiting approval. Inspect its status first.");
            }
            context.Request.RequestUri = new Uri(context.Request.RequestUri!, $"/orders/{instanceId}/decision");
            context.Request.Content = JsonContent.Create(new
            {
                proposalId = status.RootElement.GetProperty("proposalId").GetString(),
                approve = true
            });
        }
    });

await builder.Build().RunAsync();
