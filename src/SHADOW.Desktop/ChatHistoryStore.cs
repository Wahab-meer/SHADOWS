using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SHADOW.Desktop;

internal sealed record ChatMessage(string Role, string Content);

internal sealed class ChatHistoryStore
{
    private readonly string _directory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SHADOW");
    private string DatabasePath => Path.Combine(_directory, "shadow.db");
    private string LegacyJsonPath => Path.Combine(_directory, "chat-history.json");

    private string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = DatabasePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Cache = SqliteCacheMode.Shared
    }.ToString();

    public async Task<IReadOnlyList<ChatMessage>> LoadAsync()
    {
        try
        {
            await using var connection = await OpenConnectionAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT Role, Content FROM ChatMessages ORDER BY Id DESC LIMIT 200;";

            var messages = new List<ChatMessage>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                messages.Add(new ChatMessage(reader.GetString(0), reader.GetString(1)));

            messages.Reverse();
            return messages;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            AppLog.Error("chat.database.load.failed", ex);
            return Array.Empty<ChatMessage>();
        }
    }

    public async Task SaveAsync(IReadOnlyCollection<ChatMessage> messages)
    {
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await using (var delete = connection.CreateCommand())
        {
            delete.Transaction = (SqliteTransaction)transaction;
            delete.CommandText = "DELETE FROM ChatMessages;";
            await delete.ExecuteNonQueryAsync();
        }

        foreach (var message in messages.TakeLast(200))
        {
            await using var insert = connection.CreateCommand();
            insert.Transaction = (SqliteTransaction)transaction;
            insert.CommandText = """
                INSERT INTO ChatMessages (Role, Content, CreatedUtc)
                VALUES ($role, $content, $createdUtc);
                """;
            insert.Parameters.AddWithValue("$role", message.Role);
            insert.Parameters.AddWithValue("$content", message.Content);
            insert.Parameters.AddWithValue("$createdUtc", DateTime.UtcNow.ToString("O"));
            await insert.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
    }

    private async Task<SqliteConnection> OpenConnectionAsync()
    {
        Directory.CreateDirectory(_directory);
        var connection = new SqliteConnection(ConnectionString);
        try
        {
            await connection.OpenAsync();

            await using (var schema = connection.CreateCommand())
            {
                schema.CommandText = """
                    CREATE TABLE IF NOT EXISTS ChatMessages (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Role TEXT NOT NULL,
                        Content TEXT NOT NULL,
                        CreatedUtc TEXT NOT NULL
                    );
                    """;
                await schema.ExecuteNonQueryAsync();
            }

            await MigrateLegacyJsonAsync(connection);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private async Task MigrateLegacyJsonAsync(SqliteConnection connection)
    {
        if (!File.Exists(LegacyJsonPath))
            return;

        await using var countCommand = connection.CreateCommand();
        countCommand.CommandText = "SELECT COUNT(*) FROM ChatMessages;";
        var count = Convert.ToInt64(await countCommand.ExecuteScalarAsync());
        if (count > 0)
            return;

        List<ChatMessage>? oldMessages;
        try
        {
            var json = await File.ReadAllTextAsync(LegacyJsonPath);
            oldMessages = JsonSerializer.Deserialize<List<ChatMessage>>(json);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            AppLog.Warning("chat.history.legacy_migration.skipped", ex);
            return;
        }

        if (oldMessages is null || oldMessages.Count == 0)
            return;

        await using var transaction = await connection.BeginTransactionAsync();
        foreach (var message in oldMessages.TakeLast(200))
        {
            await using var insert = connection.CreateCommand();
            insert.Transaction = (SqliteTransaction)transaction;
            insert.CommandText = """
                INSERT INTO ChatMessages (Role, Content, CreatedUtc)
                VALUES ($role, $content, $createdUtc);
                """;
            insert.Parameters.AddWithValue("$role", message.Role);
            insert.Parameters.AddWithValue("$content", message.Content);
            insert.Parameters.AddWithValue("$createdUtc", DateTime.UtcNow.ToString("O"));
            await insert.ExecuteNonQueryAsync();
        }
        await transaction.CommitAsync();
        AppLog.Info("chat.history.legacy_migration.completed", $"messages={oldMessages.Count}");

        var backupPath = LegacyJsonPath + ".migrated";
        if (File.Exists(backupPath))
            backupPath += "." + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
        File.Move(LegacyJsonPath, backupPath);
    }
}
