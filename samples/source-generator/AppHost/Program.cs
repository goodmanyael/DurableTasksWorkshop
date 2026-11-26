using Aspire.Hosting.ApplicationModel;
using System.Net.Http.Json;

var builder = DistributedApplication.CreateBuilder(args);
var hub = $"aspire-{Guid.NewGuid():N}"[..19];
var emulator = builder.AddContainer("dts-emulator", "mcr.microsoft.com/dts/dts-emulator")
    .WithImageSHA256("82ceb7df2fdfc2e22b0013c7b87b7a8e443bcd220d4fb37c32ced8ee23438719")
    .WithContainerName($"durable-workshop-{hub}")
    .WithEnvironment("DTS_TASK_HUB_NAMES", hub)
    .WithHttpEndpoint(targetPort: 8080, name: "grpc")
    .WithHttpEndpoint(targetPort: 8082, name: "dashboard")
    .WithHttpHealthCheck("/", endpointName: "dashboard");

var api = builder.AddProject("worker", Path.GetFullPath("..\\TripSourceGenerator.csproj", builder.AppHostDirectory))
    .WithHttpEndpoint(name: "http")
    .WithHttpHealthCheck("/health")
    .WithEnvironment("DTS_CONNECTION", ReferenceExpression.Create(
        $"Endpoint={emulator.GetEndpoint("grpc")};TaskHub={hub};Authentication=None"))
    .WaitFor(emulator);

var id = $"sg-{Guid.NewGuid():N}"[..11];
api.WithHttpCommand(
    path: $"/trips/{id}",
    displayName: "1. Start trip estimate",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto,
        PrepareRequest = context =>
        {
            context.Request.Content = JsonContent.Create(new
            {
                destination = "Seattle",
                nights = 3
            });
            return Task.CompletedTask;
        }
    });
api.WithHttpCommand(
    path: $"/trips/trip-{id}",
    displayName: "2. Inspect trip estimate",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });
api.WithHttpCommand(
    path: $"/trips/{id}-long",
    displayName: "3. Start ineligible trip (30 nights)",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Post,
        ResultMode = HttpCommandResultMode.Auto,
        PrepareRequest = context =>
        {
            context.Request.Content = JsonContent.Create(new
            {
                destination = "Seattle",
                nights = 30
            });
            return Task.CompletedTask;
        }
    });
api.WithHttpCommand(
    path: $"/trips/trip-{id}-long",
    displayName: "4. Inspect ineligible trip",
    commandOptions: new HttpCommandOptions
    {
        Method = HttpMethod.Get,
        ResultMode = HttpCommandResultMode.Auto
    });

await builder.Build().RunAsync();
