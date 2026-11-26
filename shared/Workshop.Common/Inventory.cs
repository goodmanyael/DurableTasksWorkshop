using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Workshop;

public sealed class Inventory
{
    private readonly string connectionString;
    private readonly TimeProvider clock;
    private readonly InventoryPolicy policy;
    private readonly string sku;
    private readonly long unitPriceCents;

    public Inventory(string path, TimeProvider? clock = null, InventoryPolicy? policy = null,
        string sku = "widget", long unitPriceCents = 12_500)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            DefaultTimeout = 30
        }.ToString();
        this.clock = clock ?? TimeProvider.System;
        this.policy = policy ?? InventoryPolicy.Default;
        this.sku = sku;
        this.unitPriceCents = unitPriceCents;
        if (this.policy.HoldDuration <= TimeSpan.Zero || this.policy.PriceValidity <= TimeSpan.Zero)
        {
            throw new ArgumentException("Hold duration and price validity must be positive.");
        }
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS stock(sku TEXT PRIMARY KEY, available INTEGER NOT NULL CHECK(available >= 0));
            CREATE TABLE IF NOT EXISTS reservations(
                id TEXT PRIMARY KEY, proposal TEXT NOT NULL, expires INTEGER NOT NULL,
                sku TEXT NOT NULL, quantity INTEGER NOT NULL, state TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS operations(
                id TEXT PRIMARY KEY, fingerprint TEXT NOT NULL, result TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS model_calls(
                id INTEGER PRIMARY KEY AUTOINCREMENT, agent TEXT NOT NULL,
                user_messages INTEGER NOT NULL, prompt TEXT NOT NULL, response TEXT NOT NULL);
            """;
        command.ExecuteNonQuery();
        Execute(connection, null, "INSERT OR IGNORE INTO stock VALUES ($sku, 3)", ("$sku", sku));
    }

    public string ReservationEvidence(string orderId, string reservationId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                (SELECT COUNT(*) FROM operations WHERE id=$operation),
                COUNT(*), MAX(state)
            FROM reservations WHERE id=$reservation;
            """;
        command.Parameters.AddWithValue("$operation", $"reserve:{orderId}:v1");
        command.Parameters.AddWithValue("$reservation", reservationId);
        using var reader = command.ExecuteReader();
        reader.Read();
        return JsonSerializer.Serialize(new
        {
            reserveOperations = reader.GetInt32(0),
            reservations = reader.GetInt32(1),
            state = reader.IsDBNull(2) ? null : reader.GetString(2)
        });
    }

    public ReservationResult Reserve(OrderRequest request)
    {
        Validate(request);
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        Reap(connection, transaction);
        var key = $"reserve:{request.OrderId}:v1";
        var fingerprint = Fingerprint(new { request.OrderId, request.Sku, request.Quantity });
        var previous = Previous<ReservationResult>(connection, transaction, key, fingerprint);
        if (previous is not null)
        {
            if (previous.Proposal is { } held)
            {
                var state = Scalar(connection, transaction, "SELECT state FROM reservations WHERE id=$id", ("$id", held.ReservationId));
                if (state is "Expired" or "Released")
                {
                    transaction.Commit();
                    return new ReservationResult(state, held);
                }
            }
            transaction.Commit();
            return previous;
        }

        var updated = Execute(connection, transaction,
            "UPDATE stock SET available=available-$quantity WHERE sku=$sku AND available >= $quantity",
            ("$sku", request.Sku), ("$quantity", request.Quantity));
        ReservationResult result;
        if (updated == 0)
        {
            result = new ReservationResult("OutOfStock", null);
        }
        else
        {
            var now = clock.GetUtcNow();
            var proposal = new Proposal(request.OrderId, $"quote:{request.OrderId}:v1",
                $"hold:{request.OrderId}:v1", request.Sku, request.Quantity, unitPriceCents,
                now.Add(this.policy.PriceValidity), now.Add(this.policy.HoldDuration), "");
            proposal = proposal with { ProposalId = Fingerprint(proposal) };
            Execute(connection, transaction,
                "INSERT INTO reservations VALUES ($id,$proposal,$expires,$sku,$quantity,'Active')",
                ("$id", proposal.ReservationId), ("$proposal", JsonSerializer.Serialize(proposal)),
                ("$expires", proposal.HoldExpiresAt.ToUnixTimeMilliseconds()),
                ("$sku", proposal.Sku), ("$quantity", proposal.Quantity));
            result = new ReservationResult("Reserved", proposal);
        }
        Save(connection, transaction, key, fingerprint, result);
        transaction.Commit();
        return result;
    }

    public Outcome Confirm(Confirmation request)
    {
        var proposal = request.Proposal;
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        Reap(connection, transaction);
        var key = $"confirm:{proposal.OrderId}:v1";
        var fingerprint = Fingerprint(request);
        var previous = Previous<Outcome>(connection, transaction, key, fingerprint);
        if (previous is not null)
        {
            transaction.Commit();
            return previous;
        }
        var stored = Scalar(connection, transaction, "SELECT proposal FROM reservations WHERE id=$id", ("$id", proposal.ReservationId));
        var state = Scalar(connection, transaction, "SELECT state FROM reservations WHERE id=$id", ("$id", proposal.ReservationId));
        string status;
        if (stored != JsonSerializer.Serialize(proposal) || request.Decision.ProposalId != proposal.ProposalId)
        {
            status = "ProposalMismatch";
        }
        else if (!request.Decision.Approve)
        {
            status = "Declined";
        }
        else if (state != "Active" || clock.GetUtcNow() >= proposal.HoldExpiresAt)
        {
            status = state == "Confirmed" ? "Confirmed" : "HoldUnavailable";
        }
        else if (clock.GetUtcNow() >= proposal.PriceValidUntil)
        {
            status = "PriceExpired";
        }
        else
        {
            Execute(connection, transaction, "UPDATE reservations SET state='Confirmed' WHERE id=$id AND state='Active'",
                ("$id", proposal.ReservationId));
            status = "Confirmed";
        }
        var result = new Outcome(status, proposal.ProposalId);
        Save(connection, transaction, key, fingerprint, result);
        transaction.Commit();
        return result;
    }

    public Outcome Release(Proposal proposal)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        Reap(connection, transaction);
        var key = $"release:{proposal.OrderId}:v1";
        var fingerprint = Fingerprint(proposal);
        var previous = Previous<Outcome>(connection, transaction, key, fingerprint);
        if (previous is not null)
        {
            transaction.Commit();
            return previous;
        }
        var stored = Scalar(connection, transaction, "SELECT proposal FROM reservations WHERE id=$id", ("$id", proposal.ReservationId));
        if (stored != JsonSerializer.Serialize(proposal))
        {
            throw new InvalidOperationException("Reservation does not match the immutable proposal.");
        }
        var changed = Execute(connection, transaction,
            "UPDATE reservations SET state='Released' WHERE id=$id AND state='Active'", ("$id", proposal.ReservationId));
        if (changed == 1)
        {
            Execute(connection, transaction, "UPDATE stock SET available=available+$quantity WHERE sku=$sku",
                ("$sku", proposal.Sku), ("$quantity", proposal.Quantity));
        }
        var result = new Outcome(changed == 1 ? "Released" : "AlreadyFinal", proposal.ProposalId);
        Save(connection, transaction, key, fingerprint, result);
        transaction.Commit();
        return result;
    }

    public int Available(string? sku = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        Reap(connection, transaction);
        var value = Scalar(connection, transaction, "SELECT available FROM stock WHERE sku=$sku", ("$sku", sku ?? this.sku));
        transaction.Commit();
        return int.Parse(value ?? "0");
    }

    public void RecordModelCall(string agent, int userMessages, string prompt, string response)
    {
        using var connection = Open();
        Execute(connection, null,
            "INSERT INTO model_calls(agent,user_messages,prompt,response) VALUES ($agent,$count,$prompt,$response)",
            ("$agent", agent), ("$count", userMessages), ("$prompt", prompt), ("$response", response));
    }

    public string Evidence()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id,agent,user_messages,prompt,response FROM model_calls ORDER BY id";
        using var reader = command.ExecuteReader();
        var rows = new List<object>();
        while (reader.Read())
        {
            rows.Add(new
            {
                id = reader.GetInt64(0), agent = reader.GetString(1), userMessages = reader.GetInt32(2),
                prompt = reader.GetString(3), response = reader.GetString(4)
            });
        }
        return JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true });
    }

    public static string Fingerprint<T>(T value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value))));

    private void Reap(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT id,sku,quantity FROM reservations WHERE state='Active' AND expires <= $now";
        command.Parameters.AddWithValue("$now", clock.GetUtcNow().ToUnixTimeMilliseconds());
        var expired = new List<(string Id, string Sku, int Quantity)>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                expired.Add((reader.GetString(0), reader.GetString(1), reader.GetInt32(2)));
            }
        }
        foreach (var hold in expired)
        {
            Execute(connection, transaction, "UPDATE reservations SET state='Expired' WHERE id=$id", ("$id", hold.Id));
            Execute(connection, transaction, "UPDATE stock SET available=available+$quantity WHERE sku=$sku",
                ("$sku", hold.Sku), ("$quantity", hold.Quantity));
        }
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    private static void Validate(OrderRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.OrderId) || request.OrderId.Length > 80 ||
            request.OrderId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_') ||
            string.IsNullOrWhiteSpace(request.Sku) || request.Quantity is < 1 or > 100)
        {
            throw new ArgumentException("Use an order ID of 1-80 ASCII letters/digits/-/_, a SKU, and quantity 1-100.");
        }
    }

    private static T? Previous<T>(SqliteConnection connection, SqliteTransaction transaction, string key, string fingerprint)
    {
        var existingFingerprint = Scalar(connection, transaction, "SELECT fingerprint FROM operations WHERE id=$id", ("$id", key));
        if (existingFingerprint is null)
        {
            return default;
        }
        if (existingFingerprint != fingerprint)
        {
            throw new InvalidOperationException($"Idempotency key '{key}' was reused with a different request.");
        }
        var result = Scalar(connection, transaction, "SELECT result FROM operations WHERE id=$id", ("$id", key));
        return JsonSerializer.Deserialize<T>(result!);
    }

    private static void Save<T>(SqliteConnection connection, SqliteTransaction transaction, string key, string fingerprint, T result) =>
        Execute(connection, transaction, "INSERT INTO operations VALUES ($id,$fingerprint,$result)",
            ("$id", key), ("$fingerprint", fingerprint), ("$result", JsonSerializer.Serialize(result)));

    private static int Execute(SqliteConnection connection, SqliteTransaction? transaction, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = Command(connection, transaction, sql, parameters);
        return command.ExecuteNonQuery();
    }

    private static string? Scalar(SqliteConnection connection, SqliteTransaction transaction, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = Command(connection, transaction, sql, parameters);
        return command.ExecuteScalar()?.ToString();
    }

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql, (string Name, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var parameter in parameters)
        {
            command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        }
        return command;
    }
}
