using System.Text.Json;

namespace Workshop;

public static class CommitFailureInjection
{
    public static void AfterCommit(string operation, string orderId, string directory, string? environmentRequest)
    {
        var requested = environmentRequest == $"{operation}:{orderId}";
        if (!requested && operation == "reserve")
        {
            try
            {
                var request = File.ReadAllText(Path.Combine(directory, "dashboard", "reserve-retry-request.json"));
                requested = JsonSerializer.Deserialize<string>(request) == orderId;
            }
            catch (FileNotFoundException)
            {
            }
            catch (DirectoryNotFoundException)
            {
            }
        }
        if (!requested)
        {
            return;
        }
        // Persist before throwing: both manual and dashboard requests use the same write/result gap.
        var marker = Path.Combine(directory, $"injected-{operation}-{orderId}");
        Directory.CreateDirectory(directory);
        try
        {
            using var stream = new FileStream(marker, FileMode.CreateNew);
        }
        catch (IOException) when (File.Exists(marker))
        {
            return;
        }
        Console.WriteLine($"INJECTED after {operation} commit order={orderId}; activity result not recorded");
        throw new IOException("Bounded synthetic failure after inventory commit; retry must reuse the business key.");
    }
}
