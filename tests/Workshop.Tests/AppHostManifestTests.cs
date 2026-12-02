using System.Text.Json;
using System.Xml.Linq;
using Workshop.AppHost;
using Xunit;

namespace Workshop.Tests;

public sealed class AppHostManifestTests
{
    [Fact]
    public void LabOneStartsWithoutDurableDependenciesOrSharedBootstrap()
    {
        var folder = Path.Combine(FindRoot(), "labs", "lab-01-orchestration", "start");
        var project = XDocument.Load(Path.Combine(folder, "Lab01.Start.csproj"));
        Assert.Empty(project.Descendants("Import"));
        Assert.EndsWith("Workshop.ServiceDefaults.csproj",
            Assert.Single(project.Descendants("ProjectReference")).Attribute("Include")!.Value);
        Assert.DoesNotContain(project.Descendants("PackageReference"), reference =>
            reference.Attribute("Include")!.Value.StartsWith("Microsoft.DurableTask", StringComparison.Ordinal));
        using var dependencies = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "packages.lock.json")));
        Assert.DoesNotContain(dependencies.RootElement.GetProperty("dependencies").GetProperty("net10.0").EnumerateObject(),
            package => package.Name.StartsWith("Microsoft.DurableTask", StringComparison.Ordinal));
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "appsettings.json")));
        Assert.Empty(settings.RootElement.EnumerateObject());
        var workflow = File.ReadAllText(Path.Combine(folder, "OrderWorkflow.cs"));
        Assert.DoesNotContain("Microsoft.DurableTask", workflow);
        Assert.DoesNotContain("Microsoft.Agents", workflow);
        var program = File.ReadAllText(Path.Combine(folder, "Program.cs"));
        Assert.DoesNotContain("UseDurableTaskScheduler(connection)", program);
        Assert.Contains("Lab 1: add the Durable Task packages and register the worker and client.", program);
    }

    [Fact]
    public void LabOneReadmeSuppliesTheActualLocalSolutionBootstrapAndConfiguration()
    {
        var folder = Path.Combine(FindRoot(), "labs", "lab-01-orchestration");
        var readme = File.ReadAllText(Path.Combine(folder, "README.md")).Replace("\r\n", "\n");
        foreach (var file in new[] { "Program.cs", "appsettings.json" })
        {
            Assert.Contains(File.ReadAllText(Path.Combine(folder, "solution", file)).Replace("\r\n", "\n").Trim(), readme);
        }
        var program = File.ReadAllText(Path.Combine(folder, "solution", "Program.cs"));
        Assert.DoesNotContain("ConfigureDurableAgents", program);
        Assert.DoesNotContain("Inventory", program);
        Assert.Contains("AddDurableTaskWorker", program);
        Assert.Contains("AddDurableTaskClient", program);
        Assert.Contains("string.IsNullOrWhiteSpace(connection)", program);
        Assert.Contains("Set DurableTask:ConnectionString in appsettings.json or DTS_CONNECTION.", program);
        Assert.DoesNotContain("Endpoint=http://", program);
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "solution", "appsettings.json")));
        Assert.Equal("Endpoint=http://localhost:18080;TaskHub=default;Authentication=None",
            settings.RootElement.GetProperty("DurableTask").GetProperty("ConnectionString").GetString());
    }

    [Fact]
    public void EveryVariantHasItsOwnHostAndBuildReference()
    {
        var root = FindRoot();
        var hosts = Directory.EnumerateFiles(root, "AppHost.csproj", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}.workshop{Path.DirectorySeparatorChar}")).ToArray();
        Assert.Equal(18, hosts.Length);
        var solution = XDocument.Load(Path.Combine(root, "DurableAgentsWorkshop.slnx"));
        var paths = solution.Descendants("Project").Select(project =>
            Path.GetFullPath(project.Attribute("Path")!.Value.Replace('/', Path.DirectorySeparatorChar), root)).ToHashSet();
        foreach (var host in hosts)
        {
            Assert.Contains(host, paths);
            var folder = Path.GetDirectoryName(host)!;
            var project = XDocument.Load(host);
            Assert.Equal("Aspire.AppHost.Sdk/13.6.5", project.Root!.Attribute("Sdk")!.Value);
            var program = File.ReadAllText(Path.Combine(folder, "Program.cs"));
            Assert.Contains("builder.AddContainer(\"dts-emulator\"", program);
            Assert.Contains(".WithHttpCommand(", program);
            Assert.Contains(".WithHttpHealthCheck(\"/health\")", program);
            Assert.Contains(".WaitFor(emulator)", program);
            Assert.DoesNotContain("Host.Configure(", program);
            Assert.DoesNotContain("WorkshopHost.", program);
            foreach (var line in program.Split('\n').Where(line => line.Contains("Environment.GetEnvironmentVariable(")))
            {
                Assert.True(line.Contains("WORKSHOP_AI_PROVIDER") || line.Contains("WORKSHOP_COPILOT_MODEL"), line);
            }
            Assert.Contains(".WithEnvironment(\"DTS_CONNECTION\", ReferenceExpression.Create(", program);
            Assert.DoesNotContain("LabSelection", program);
            Assert.True(File.Exists(Path.GetFullPath(project.Descendants("Import").Single().Attribute("Project")!.Value, folder)));
            var localSolution = Path.GetFullPath("..\\Workshop.slnx", folder);
            Assert.True(File.Exists(localSolution), localSolution);
            Assert.Contains(XDocument.Load(localSolution).Descendants("Project"), entry =>
                Path.GetFullPath(entry.Attribute("Path")!.Value.Replace('/', Path.DirectorySeparatorChar),
                    Path.GetDirectoryName(localSolution)!) == host);
            using var launchSettings = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "Properties", "launchSettings.json")));
            Assert.Equal("http://localhost:0", launchSettings.RootElement.GetProperty("profiles")
                .GetProperty("http").GetProperty("applicationUrl").GetString());
            if (program.Contains("builder.AddExecutable(\"worker\", \"node\"", StringComparison.Ordinal))
            {
                Assert.Contains(".WithOtlpExporter()", program);
                Assert.Contains("\"--import\", new Uri(telemetry).AbsoluteUri", program);
                Assert.True(File.Exists(Path.GetFullPath("..\\workflow.ts", folder)));
                continue;
            }
            var references = project.Descendants("ProjectReference").Select(reference =>
                Path.GetFullPath(reference.Attribute("Include")!.Value, folder)).ToArray();
            Assert.NotEmpty(references);
            Assert.All(references, reference => Assert.True(File.Exists(reference), reference));
            if (!folder.Contains("order-stock-consistency", StringComparison.Ordinal))
            {
                Assert.Single(references);
                Assert.Equal(Path.GetFullPath("..", folder), Path.GetDirectoryName(references[0]));
            }
        }
    }

    [Theory]
    [InlineData("labs/lab-04-durable-agents/start")]
    [InlineData("labs/lab-04-durable-agents/solution")]
    [InlineData("labs/lab-05-agent-workflows/start")]
    [InlineData("labs/lab-05-agent-workflows/solution")]
    [InlineData("samples/completed-workshop")]
    public void AgentHostsForwardProviderAndModelToWorker(string path)
    {
        var source = File.ReadAllText(Path.Combine(FindRoot(),
            path.Replace('/', Path.DirectorySeparatorChar), "AppHost", "Program.cs"));
        Assert.Contains(".WithEnvironment(\"WORKSHOP_AI_PROVIDER\", Environment.GetEnvironmentVariable(\"WORKSHOP_AI_PROVIDER\") ?? \"scripted\")", source);
        Assert.Contains(".WithEnvironment(\"WORKSHOP_COPILOT_MODEL\", Environment.GetEnvironmentVariable(\"WORKSHOP_COPILOT_MODEL\") ?? \"\")", source);
    }

    [Theory]
    [InlineData("lab-02-recovery", "/start/basics", "4. Approve after restart")]
    [InlineData("lab-03-stock-consistency", "/start/inventory", "1. Reserve order")]
    [InlineData("lab-04-durable-agents", "/start/ai", "2. Recall after restart")]
    [InlineData("lab-05-agent-workflows", "/tickets/", "1. Triage damaged parcel")]
    public void LabLocalRegistrationsUseTheirOwnHttpActions(string lab, string route, string action)
    {
        foreach (var variant in new[] { "start", "solution" })
        {
            var source = File.ReadAllText(Path.Combine(FindRoot(), "labs", lab, variant, "AppHost", "Program.cs"));
            Assert.Contains(route, source);
            Assert.Contains(action, source);
            Assert.DoesNotContain("if (lab ==", source);
        }
    }

    [Fact]
    public void HistoryAcceptsParallelEstimatesButRejectsSequentialDelivery()
    {
        var parallel = HistoryEvidence.Events("""
            {"EventType":"TaskScheduled","Name":"Validate"}
            {"EventType":"TaskCompleted"}
            {"EventType":"TaskScheduled","Name":"Price"}
            {"EventType":"TaskScheduled","Name":"Delivery"}
            {"EventType":"TaskCompleted"}
            {"EventType":"TaskCompleted"}
            """, false);
        HistoryEvidence.AssertBasicsFanOut(parallel);
        (parallel[3], parallel[4]) = (parallel[4], parallel[3]);
        Assert.Throws<InvalidOperationException>(() => HistoryEvidence.AssertBasicsFanOut(parallel));
    }

    [Fact]
    public void InstructorHistoryRequiresTravelSchedulesInsteadOfLearnerAnswers()
    {
        var events = HistoryEvidence.Events("""
            {"EventType":"TaskScheduled","Name":"CheckEligibility"}
            {"EventType":"TaskCompleted"}
            {"EventType":"TaskScheduled","Name":"FlightEstimate"}
            {"EventType":"TaskScheduled","Name":"HotelEstimate"}
            {"EventType":"TaskCompleted"}
            {"EventType":"TaskCompleted"}
            """, false);
        HistoryEvidence.AssertBasicsFanOut(events, instructor: true);
        Assert.Throws<InvalidOperationException>(() => HistoryEvidence.AssertBasicsFanOut(events));
        (events[3], events[4]) = (events[4], events[3]);
        Assert.Throws<InvalidOperationException>(() => HistoryEvidence.AssertBasicsFanOut(events, instructor: true));
    }

    [Fact]
    public void HistoryParsesJsonLinesAndTypeScriptArrays()
    {
        Assert.Single(HistoryEvidence.Events("""{"EventType":"TaskScheduled","Name":"Validate"}""", false));
        var events = HistoryEvidence.Events("""[{"type":"TaskScheduled"},{"type":"TaskCompleted"}]""", true);
        Assert.Equal(2, events.Length);
        Assert.True(HistoryEvidence.IsEvent(events[0], "TaskScheduled"));
        Assert.False(HistoryEvidence.IsEvent(events[1], "TaskScheduled"));
    }

    [Theory]
    [InlineData(2, 1, true)]
    [InlineData(1, 1, false)]
    [InlineData(2, 0, false)]
    public void ReserveRetryEvidenceRequiresBothSchedulesAndTheActualFailure(int schedules, int failures, bool valid)
    {
        var lines = Enumerable.Repeat("""{"EventType":"TaskScheduled","Name":"Reserve"}""", schedules)
            .Concat(Enumerable.Repeat("""{"EventType":"TaskFailed"}""", failures));
        var events = HistoryEvidence.Events(string.Join('\n', lines), false);
        if (valid)
        {
            HistoryEvidence.AssertReserveRetry(events);
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => HistoryEvidence.AssertReserveRetry(events));
        }
    }

    [Fact]
    public void InventoryHostsRegisterThePostCommitRetryAction()
    {
        foreach (var variant in new[] { "start", "solution" })
        {
            var source = File.ReadAllText(Path.Combine(FindRoot(), "labs", "lab-03-stock-consistency",
                variant, "AppHost", "Program.cs"));
            Assert.Contains("WORKSHOP_FAIL_AFTER_COMMIT", source);
            Assert.Contains("Start post-commit retry", source);
            Assert.Contains("Inspect retry history", source);
        }
    }

    [Theory]
    [InlineData("CancelledOrTimedOut", 3, 2, true)]
    [InlineData("Confirmed", 3, 2, false)]
    [InlineData("CancelledOrTimedOut", 2, 2, false)]
    [InlineData("CancelledOrTimedOut", 3, 3, false)]
    public void CompletedAiCancellationRequiresTheSavedOutcomeStockAndProviderEvidence(
        string outcome, int stock, int calls, bool valid)
    {
        var active = new ActiveOrder("ai-order", "immutable", default, 1, 3, 2);
        var output = JsonSerializer.Serialize(new { status = outcome });
        if (valid)
        {
            DashboardActions.AssertCancelledAiEvidence(active, output, stock, calls);
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() =>
                DashboardActions.AssertCancelledAiEvidence(active, output, stock, calls));
        }
    }

    [Theory]
    [InlineData("\"Declined\"", "Declined")]
    [InlineData("{\"status\":\"Confirmed\",\"proposalId\":\"exact\"}", "Confirmed")]
    [InlineData("{\"outcome\":\"released\",\"triage\":{}}", "released")]
    public void OutcomesDecodeTheActualCliSerializerShapes(string json, string expected)
    {
        Assert.Equal(expected, DashboardActions.Outcome(json));
    }

    [Theory]
    [InlineData("{\"proposalId\":\"basic-order\"}", false, "basic-order")]
    [InlineData("{\"proposal\":{\"proposalId\":\"immutable\"}}", false, "immutable")]
    [InlineData("{\"proposalKey\":\"quote-key\"}", true, "quote-key")]
    public void ProposalIdentityUsesTheExactCliField(string json, bool typescript, string expected)
    {
        Assert.Equal(expected, DashboardActions.ProposalId(JsonSerializer.Deserialize<JsonElement>(json), typescript));
    }

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "DurableAgentsWorkshop.slnx")))
        {
            directory = directory.Parent;
        }
        return directory?.FullName ?? throw new InvalidOperationException("Workshop root not found.");
    }
}
