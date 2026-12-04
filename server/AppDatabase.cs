using Microsoft.Data.Sqlite;

namespace CabeNoBolso;

public sealed record PurchaseRecord(string Email, string PaymentId, string Status, string Data);

public sealed class AppDatabase : IDisposable
{
    private readonly string _connectionString;

    public AppDatabase(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS purchases (
                email TEXT NOT NULL,
                payment_id TEXT NOT NULL UNIQUE,
                status TEXT NOT NULL,
                data TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_purchases_email ON purchases(email);
            CREATE TABLE IF NOT EXISTS users (
                email TEXT PRIMARY KEY,
                senha_hash TEXT NOT NULL,
                data TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    public bool HasApprovedPurchase(string email)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT 1 FROM purchases
            WHERE email = $email AND status = 'approved'
            LIMIT 1
            """;
        command.Parameters.AddWithValue("$email", email);
        return command.ExecuteScalar() is not null;
    }

    public void UpsertPurchase(string? email, string paymentId, string status, string data)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO purchases (email, payment_id, status, data)
            VALUES ($email, $paymentId, $status, $data)
            ON CONFLICT(payment_id) DO UPDATE SET
                email = CASE
                    WHEN excluded.email <> '' THEN excluded.email
                    ELSE purchases.email
                END,
                status = excluded.status,
                data = excluded.data
            """;
        command.Parameters.AddWithValue("$email", email ?? "");
        command.Parameters.AddWithValue("$paymentId", paymentId);
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$data", data);
        command.ExecuteNonQuery();
    }

    public PurchaseRecord? FindPurchase(string paymentId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT email, payment_id, status, data
            FROM purchases
            WHERE payment_id = $paymentId
            """;
        command.Parameters.AddWithValue("$paymentId", paymentId);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            return null;

        return new PurchaseRecord(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3));
    }

    public int CountPurchases(string? paymentId = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = paymentId is null
            ? "SELECT COUNT(*) FROM purchases"
            : "SELECT COUNT(*) FROM purchases WHERE payment_id = $paymentId";
        if (paymentId is not null)
            command.Parameters.AddWithValue("$paymentId", paymentId);
        return Convert.ToInt32(command.ExecuteScalar());
    }

    public string? GetPasswordHash(string email)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT senha_hash FROM users WHERE email = $email";
        command.Parameters.AddWithValue("$email", email);
        return command.ExecuteScalar() as string;
    }

    public bool TryCreateUser(string email, string passwordHash, string data)
    {
        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO users (email, senha_hash, data)
                VALUES ($email, $hash, $data)
                """;
            command.Parameters.AddWithValue("$email", email);
            command.Parameters.AddWithValue("$hash", passwordHash);
            command.Parameters.AddWithValue("$data", data);
            command.ExecuteNonQuery();
            return true;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            return false;
        }
    }

    public void Dispose()
    {
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA busy_timeout=5000;";
        pragma.ExecuteNonQuery();
        return connection;
    }
}
