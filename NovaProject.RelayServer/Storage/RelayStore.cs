using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace NovaProject.RelayServer.Storage;

public sealed class RelayStore : IDisposable
{
    private readonly string _dbPath;
    private readonly string _connectionString;
    private readonly SemaphoreSlim _tagLock = new(1, 1);

    public RelayStore(string? dbPath = null)
    {
        _dbPath = string.IsNullOrWhiteSpace(dbPath)
            ? Path.Combine(AppContext.BaseDirectory, "data", "relay.db")
            : dbPath;
        
        var dir = Path.GetDirectoryName(_dbPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
            HardenDirectoryPerms(dir);
        }

        _connectionString = new SqliteConnectionStringBuilder()
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
        }.ToString();
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await using var connection = await OpenConnectionAsync(ct);

        await using (var selfCheckCmd = connection.CreateCommand())
        {
            selfCheckCmd.CommandText = "PRAGMA integrity_check;";
            var result = await selfCheckCmd.ExecuteScalarAsync(ct) as string;
            if(!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"SQLite integrity check failed: {result}");
        }

        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = """
                              CREATE TABLE IF NOT EXISTS KnownClients (
                                  Id          INTEGER PRIMARY KEY AUTOINCREMENT,
                                  Username    TEXT    NOT NULL CHECK(length(Username) BETWEEN 1 AND 64),
                                  Tag         TEXT    NOT NULL CHECK(length(Tag) = 4),
                                  PublicKey   TEXT    NOT NULL UNIQUE,
                                  CreatedAt   INTEGER NOT NULL,
                                  LastSeenAt  INTEGER NOT NULL,
                                  UNIQUE(Username, Tag)
                              );

                              CREATE TABLE IF NOT EXISTS PendingMessages (
                                  MessageId        TEXT    PRIMARY KEY,
                                  RecipientHandle  TEXT    NOT NULL COLLATE NOCASE,
                                  SenderHandle     TEXT    NOT NULL COLLATE NOCASE,
                                  EncryptedPayload TEXT    NOT NULL,
                                  CreatedAt        INTEGER NOT NULL,
                                  ExpiresAt        INTEGER NOT NULL CHECK(ExpiresAt >= CreatedAt)
                              );

                              CREATE INDEX IF NOT EXISTS IX_PendingMessages_Recipient_Created
                                  ON PendingMessages(RecipientHandle, CreatedAt ASC);

                              CREATE INDEX IF NOT EXISTS IX_PendingMessages_ExpiresAt
                                  ON PendingMessages(ExpiresAt);
                              """;
            await cmd.ExecuteNonQueryAsync(ct);
        }

        HardenFilePerms(_dbPath);
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken ct)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);
        
        await using var pragma = connection.CreateCommand();
        pragma.CommandText = """
                             PRAGMA journal_mode = WAL;
                             PRAGMA foreign_keys = ON;
                             PRAGMA secure_delete = ON;
                             PRAGMA trusted_schema = OFF;
                             """;
        await pragma.ExecuteNonQueryAsync(ct);
        return connection;
    }

    public async Task<string> GetOrAssignTagAsync(
        string username, 
        byte[] publicClientKey,
        CancellationToken ct = default)
    {
        string publicKeyHex = Convert.ToHexString(publicClientKey);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        
        await _tagLock.WaitAsync(ct);
        try
        {
            await using var connection = await OpenConnectionAsync(ct);
            await using (var selectCmd = connection.CreateCommand())
            {
                selectCmd.CommandText = "SELECT Tag FROM KnownClients WHERE PublicKey = @pubKey;";
                selectCmd.Parameters.AddWithValue("pubKey", publicKeyHex);

                if (await selectCmd.ExecuteScalarAsync(ct) is string existingTag)
                {
                    await UpdateLastSeenInternalAsync(connection, publicKeyHex, now, ct);
                    return existingTag;
                }
            }

            for (int attempt = 0; attempt < 100; attempt++)
            {
                string candidate = RandomNumberGenerator.GetInt32(1000, 10000).ToString();
                try
                {
                    await using var insertCmd = connection.CreateCommand();
                    insertCmd.CommandText = """
                                            INSERT INTO KnownClients (Username, Tag, PublicKey, CreatedAt, LastSeenAt)
                                            VALUES (@username, @tag, @publicKey, @now, @now);
                                            """;
                    insertCmd.Parameters.AddWithValue("username", username);
                    insertCmd.Parameters.AddWithValue("tag", candidate);
                    insertCmd.Parameters.AddWithValue("publicKey", publicClientKey);
                    insertCmd.Parameters.AddWithValue("now", now);

                    await insertCmd.ExecuteNonQueryAsync(ct);
                    return candidate;
                }
                catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
                {
                    //Tag collision, try again
                }
            }

            throw new InvalidOperationException($"Could not allocate a unique tag for '{username}'.");
        }
        finally
        {
            _tagLock.Release();
        }
    }

    public async Task TouchLastSeenAsync(byte[] clientPublitKey, CancellationToken ct = default)
    {
        await using var connection = await OpenConnectionAsync(ct);
        await UpdateLastSeenInternalAsync(connection, Convert.ToHexString(clientPublitKey), DateTimeOffset.UtcNow.ToUnixTimeSeconds(), ct);
    }

    public static async Task UpdateLastSeenInternalAsync(SqliteConnection connection, string publicKeyHex, long nowUnix,
        CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE KnownClients SET LastSeenAt = @now WHERE PublicKey = @publicKey;";
        cmd.Parameters.AddWithValue("now", nowUnix);
        cmd.Parameters.AddWithValue("publicKey", publicKeyHex);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task EnqueueMessageAsync(PendingMessageRecord msg, CancellationToken ct = default)
    {
        await using var connection = await OpenConnectionAsync(ct);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
                          INSERT OR IGNORE INTO PendingMessages
                            (MessageId, RecipientHandle, SenderHandle, EncryptedPayload, CreatedAt, ExpiresAt)
                          VALUES
                            (@id, @recipient, @sender, @payload, @createdAt, @expiresAt);
                          """;
        cmd.Parameters.AddWithValue("id", msg.MessageId);
        cmd.Parameters.AddWithValue("recipient", msg.RecipientHandle);
        cmd.Parameters.AddWithValue("sender", msg.SenderHandle);
        cmd.Parameters.AddWithValue("payload", msg.EncryptedPayload);
        cmd.Parameters.AddWithValue("createdAt", msg.CreatedAt.ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("expiresAt", msg.ExpiresAt.ToUnixTimeSeconds());
        
        await cmd.ExecuteScalarAsync(ct);
    }

    public async Task<List<PendingMessageRecord>> GenPendingMessagesAsync(string recipientHandle, CancellationToken ct = default)
    {
        var results = new List<PendingMessageRecord>();
        await using var connection = await OpenConnectionAsync(ct);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
                          SELECT MessageId, RecipientHandle, SenderHandle, EncryptedPayload, CreatedAt, ExpiresAt
                          FROM PendingMessages
                          WHERE RecipientHandle = @recipientHandle
                          ORDER BY CreatedAt ASC;
                          """;
        cmd.Parameters.AddWithValue("recipientHandle", recipientHandle);
        
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while(await reader.ReadAsync(ct))
        {
            results.Add(new PendingMessageRecord(
                MessageId: reader.GetString(0),
                RecipientHandle: reader.GetString(1),
                SenderHandle: reader.GetString(2),
                EncryptedPayload: reader.GetString(3),
                CreatedAt: DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(4)),
                ExpiresAt: DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(5))
                ));
        }
        return results;
    }

    public async Task<bool> DeletePendingMessageAsync(
        string messageId, string recipientHandle, CancellationToken ct = default)
    {
        await using var connection = await OpenConnectionAsync(ct);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
                          DELETE FROM PendingMessages
                          WHERE MessageId = @id AND RecipientHandle = @recipient;
                          """;
        cmd.Parameters.AddWithValue("id", messageId);
        cmd.Parameters.AddWithValue("recipient", recipientHandle);
        
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<int> PurgeExpiredMessagesAsync(CancellationToken ct = default)
    {
        await using var connection = await OpenConnectionAsync(ct);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM PendingMessages WHERE ExpiresAt <= @now;";
        cmd.Parameters.AddWithValue("now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task CheckpointAsync(CancellationToken ct = default)
    {
        await using var connection = await OpenConnectionAsync(ct);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static void HardenDirectoryPerms(string dir)
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static void HardenFilePerms(string dbPath)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
            return;
        
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            string candidate = dbPath + suffix;
            if(File.Exists(candidate))
                File.SetUnixFileMode(candidate, mode);
        }
    }

    public void Dispose()
    {
        _tagLock.Dispose();
    }
}

public sealed record PendingMessageRecord(
    string MessageId,
    string RecipientHandle,
    string SenderHandle,
    string EncryptedPayload,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt
    );