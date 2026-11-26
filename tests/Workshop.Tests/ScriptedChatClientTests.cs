using Microsoft.Extensions.AI;
using Workshop;
using Xunit;

namespace Workshop.Tests;

public sealed class ScriptedChatClientTests : IDisposable
{
    private readonly string directory = Path.Combine(".workshop", "provider-tests", Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("Ticket damaged: My parcel arrived damaged.\nExpert findings:\nPolicy expert\nTone expert")]
    [InlineData("Can I change my delivery address?")]
    public async Task SupportDraftDoesNotImplyInventoryApprovalOrExternalAction(string prompt)
    {
        var inventory = new Inventory(Path.Combine(directory, "inventory.db"));
        using var provider = new ScriptedChatClient("Support", inventory);
        var response = await provider.GetResponseAsync([new ChatMessage(ChatRole.User, prompt)]);

        Assert.Contains("draft only", response.Text);
        Assert.Contains("no action has been taken", response.Text);
        Assert.DoesNotContain("inventory confirmation", response.Text);
        Assert.DoesNotContain("must approve", response.Text);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(directory, recursive: true);
    }
}
