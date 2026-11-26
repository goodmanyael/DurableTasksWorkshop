using Aspire.Hosting.ApplicationModel;

namespace Workshop.AppHost;

internal static class CommandResults
{
    public static ExecuteCommandResult Success() => new() { Success = true };

    public static ExecuteCommandResult Failure(string message) => new() { Success = false, Message = message };
}
