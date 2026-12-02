using System.Reflection;
using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using Microsoft.Agents.AI.GitHub.Copilot;
using Xunit;

namespace Workshop.Tests;

public sealed class AiProviderTests
{
    [Theory]
    [InlineData("Support", false)]
    [InlineData("Support", true)]
    [InlineData("Policy", false)]
    [InlineData("Policy", true)]
    [InlineData("Tone", false)]
    [InlineData("Tone", true)]
    [InlineData("TravelConcierge", false)]
    [InlineData("TravelConcierge", true)]
    [InlineData("Compliance", false)]
    [InlineData("Compliance", true)]
    [InlineData("Finance", false)]
    [InlineData("Finance", true)]
    public async Task CopilotDraftingSessionsDisableToolsAndImmediatelyRejectPermissions(string role, bool resume)
    {
        await using var client = new CopilotClient();
        var agent = new WorkshopAiProvider("copilot", "selected-model").CreateAgent(
            role, "Draft only.",
            () => throw new InvalidOperationException("Must not create a scripted client."),
            (_, _, _, _) => { }, client);
        var inner = Assert.IsType<GitHubCopilotAgent>(agent.GetService(typeof(GitHubCopilotAgent)));

        // Exercise the pinned adapter's actual creation/resume conversions without launching the CLI.
        var field = typeof(GitHubCopilotAgent).GetField("_sessionConfig", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var source = Assert.IsType<SessionConfig>(field.GetValue(inner));
        var conversion = typeof(GitHubCopilotAgent).GetMethod(
            resume ? "ToResumeSessionConfig" : "CopySessionConfig", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(conversion);
        var converted = conversion.Invoke(null, [source]);
        SessionConfigBase config = resume
            ? Assert.IsType<ResumeSessionConfig>(converted)
            : Assert.IsType<SessionConfig>(converted);

        Assert.Equal("selected-model", config.Model);
        Assert.Equal("Draft only.", config.SystemMessage?.Content);
        Assert.NotNull(config.AvailableTools);
        Assert.Empty(config.AvailableTools);
        Assert.NotNull(config.OnPermissionRequest);

        foreach (var kind in new[] { "shell", "read", "write", "mcp", "url", "custom-tool", "unknown" })
        {
#pragma warning disable GHCP001 // The pinned SDK's permission decision API is experimental.
            var pending = config.OnPermissionRequest(
                new PermissionRequest { Kind = kind }, new PermissionInvocation { SessionId = "test-session" });
            Assert.True(pending.IsCompletedSuccessfully, $"Permission '{kind}' must be denied synchronously.");
            var decision = await pending.WaitAsync(TimeSpan.FromSeconds(1));
            Assert.IsType<PermissionDecisionReject>(decision);
            Assert.Equal("reject", decision.Kind);
#pragma warning restore GHCP001
        }
    }
}
