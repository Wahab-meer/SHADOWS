using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SHADOW.Desktop;

internal sealed record ChatMessage(string Role, string Content);
internal sealed record ChatConversation(string Id, string Title, DateTime UpdatedUtc);

internal sealed class ChatHistoryStore
{
    private readonly string _directory;

    public ChatHistoryStore()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SHADOW"))
    {
    }

    internal ChatHistoryStore(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new ArgumentException("A storage directory is required.", nameof(directory));
        _directory = Path.GetFullPath(directory);
    }
    private string DatabasePath => Path.Combine(_directory, "shadow.db");
    private string LegacyJsonPath => Path.Combine(_directory, "chat-history.json");
    private string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = DatabasePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Cache = SqliteCacheMode.Shared
    }.ToString();

    public async Task<IReadOnlyList<ChatConversation>> ListConversationsAsync()
    {
        await using var connection = await OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Title, UpdatedUtc FROM Conversations ORDER BY UpdatedUtc DESC;";
        var result = new List<ChatConversation>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            result.Add(new ChatConversation(reader.GetString(0), reader.GetString(1),
                DateTime.TryParse(reader.GetString(2), out var date) ? date : DateTime.UtcNow));
        return result;
    }

    public async Task<ChatConversation> CreateConversationAsync(string? title = null)
    {
        var id = Guid.NewGuid().ToString("N");
        var name = string.IsNullOrWhiteSpace(title) ? "New conversation" : title.Trim();
        if (name.Length > 80) name = name[..80];
        var now = DateTime.UtcNow.ToString("O");
        await using var connection = await OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO Conversations (Id, Title, CreatedUtc, UpdatedUtc) VALUES ($id, $title, $now, $now);";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$title", name);
        command.Parameters.AddWithValue("$now", now);
        await command.ExecuteNonQueryAsync();
        return new ChatConversation(id, name, DateTime.UtcNow);
    }

    public async Task RenameConversationAsync(string id, string title)
    {
        var name = title.Trim();
        if (name.Length == 0) throw new ArgumentException("Conversation name cannot be empty.", nameof(title));
        if (name.Length > 80) name = name[..80];
        await using var connection = await OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Conversations SET Title=$title, UpdatedUtc=$now WHERE Id=$id;";
        command.Parameters.AddWithValue("$title", name);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync();
    }

    public async Task DeleteConversationAsync(string id)
    {
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var messages = connection.CreateCommand())
        {
            messages.Transaction = (SqliteTransaction)transaction;
            messages.CommandText = "DELETE FROM ConversationMessages WHERE ConversationId=$id;";
            messages.Parameters.AddWithValue("$id", id);
            await messages.ExecuteNonQueryAsync();
        }
        await using (var conversation = connection.CreateCommand())
        {
            conversation.Transaction = (SqliteTransaction)transaction;
            conversation.CommandText = "DELETE FROM Conversations WHERE Id=$id;";
            conversation.Parameters.AddWithValue("$id", id);
            await conversation.ExecuteNonQueryAsync();
        }
        await transaction.CommitAsync();
    }

    public async Task<IReadOnlyList<ChatMessage>> LoadAsync(string conversationId)
    {
        await using var connection = await OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Role, Content FROM ConversationMessages WHERE ConversationId=$id ORDER BY Id DESC LIMIT 200;";
        command.Parameters.AddWithValue("$id", conversationId);
        var messages = new List<ChatMessage>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) messages.Add(new ChatMessage(reader.GetString(0), reader.GetString(1)));
        messages.Reverse();
        return messages;
    }

    public async Task<int> ExportToFileAsync(string conversationId, string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("An export path is required.", nameof(filePath));

        await using var connection = await OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Role, Content FROM ConversationMessages
            WHERE ConversationId=$id ORDER BY Id ASC;
            """;
        command.Parameters.AddWithValue("$id", conversationId);

        await using var reader = await command.ExecuteReaderAsync();
        await using var writer = new StreamWriter(filePath, false, new UTF8Encoding(false));
        await writer.WriteLineAsync("# SHADOW conversation export");
        await writer.WriteLineAsync();
        await writer.WriteLineAsync($"Exported: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        await writer.WriteLineAsync();

        var count = 0;
        while (await reader.ReadAsync())
        {
            var role = reader.GetString(0);
            await writer.WriteLineAsync(role == "user" ? "## You" : "## SHADOW");
            await writer.WriteLineAsync();
            await writer.WriteLineAsync(reader.GetString(1));
            await writer.WriteLineAsync();
            await writer.WriteLineAsync("---");
            await writer.WriteLineAsync();
            count++;
        }

        await writer.FlushAsync();
        return count;
    }

    public async Task SaveAsync(string conversationId, IReadOnlyCollection<ChatMessage> messages)
    {
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var incoming = messages.TakeLast(200).ToList();
        var persisted = new List<(long Id, ChatMessage Message)>();
        await using (var read = connection.CreateCommand())
        {
            read.Transaction = (SqliteTransaction)transaction;
            read.CommandText = """
                SELECT Id, Role, Content FROM ConversationMessages
                WHERE ConversationId=$id ORDER BY Id DESC LIMIT 200;
                """;
            read.Parameters.AddWithValue("$id", conversationId);
            await using var reader = await read.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                persisted.Add((reader.GetInt64(0), new ChatMessage(reader.GetString(1), reader.GetString(2))));
        }
        persisted.Reverse();

        if (incoming.Count == 0)
        {
            await using var clear = connection.CreateCommand();
            clear.Transaction = (SqliteTransaction)transaction;
            clear.CommandText = "DELETE FROM ConversationMessages WHERE ConversationId=$id;";
            clear.Parameters.AddWithValue("$id", conversationId);
            await clear.ExecuteNonQueryAsync();
        }
        else
        {
            var appendOverlap = 0;
            var maxOverlap = Math.Min(persisted.Count, incoming.Count);
            for (var length = maxOverlap; length > 0; length--)
            {
                var matches = true;
                for (var i = 0; i < length; i++)
                {
                    var oldMessage = persisted[persisted.Count - length + i].Message;
                    if (oldMessage != incoming[i]) { matches = false; break; }
                }
                if (matches) { appendOverlap = length; break; }
            }

            var commonPrefix = 0;
            while (commonPrefix < maxOverlap && persisted[commonPrefix].Message == incoming[commonPrefix])
                commonPrefix++;

            var isAppend = appendOverlap > 0 && appendOverlap >= commonPrefix;
            var keepPersisted = isAppend ? persisted.Count : commonPrefix;

            if (keepPersisted < persisted.Count)
            {
                await using var trim = connection.CreateCommand();
                trim.Transaction = (SqliteTransaction)transaction;
                trim.CommandText = """
                    DELETE FROM ConversationMessages
                    WHERE ConversationId=$id AND Id >= $firstRemovedId;
                    """;
                trim.Parameters.AddWithValue("$id", conversationId);
                trim.Parameters.AddWithValue("$firstRemovedId", persisted[keepPersisted].Id);
                await trim.ExecuteNonQueryAsync();
            }

            var overlap = isAppend ? appendOverlap : commonPrefix;
            foreach (var message in incoming.Skip(overlap))
            {
                await using var insert = connection.CreateCommand();
                insert.Transaction = (SqliteTransaction)transaction;
                insert.CommandText = "INSERT INTO ConversationMessages (ConversationId, Role, Content, CreatedUtc) VALUES ($id, $role, $content, $now);";
                insert.Parameters.AddWithValue("$id", conversationId);
                insert.Parameters.AddWithValue("$role", message.Role);
                insert.Parameters.AddWithValue("$content", message.Content);
                insert.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
                await insert.ExecuteNonQueryAsync();
            }
        }

        var firstUserText = incoming.FirstOrDefault(x => x.Role == "user")?.Content?.Trim();
        var suggestedTitle = string.IsNullOrWhiteSpace(firstUserText)
            ? "New conversation"
            : firstUserText.Length > 48 ? firstUserText[..48].TrimEnd() + "…" : firstUserText;
        await using (var update = connection.CreateCommand())
        {
            update.Transaction = (SqliteTransaction)transaction;
            update.CommandText = """
                UPDATE Conversations
                SET UpdatedUtc=$now,
                    Title=CASE WHEN Title='New conversation' THEN $suggestedTitle ELSE Title END
                WHERE Id=$id;
                """;
            update.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            update.Parameters.AddWithValue("$suggestedTitle", suggestedTitle);
            update.Parameters.AddWithValue("$id", conversationId);
            await update.ExecuteNonQueryAsync();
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
                    CREATE TABLE IF NOT EXISTS Conversations (
                        Id TEXT PRIMARY KEY, Title TEXT NOT NULL, CreatedUtc TEXT NOT NULL, UpdatedUtc TEXT NOT NULL
                    );
                    CREATE TABLE IF NOT EXISTS ConversationMessages (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT, ConversationId TEXT NOT NULL,
                        Role TEXT NOT NULL, Content TEXT NOT NULL, CreatedUtc TEXT NOT NULL
                    );
                    CREATE INDEX IF NOT EXISTS IX_ConversationMessages_ConversationId
                        ON ConversationMessages(ConversationId, Id);
                    CREATE TABLE IF NOT EXISTS MigrationFlags (Name TEXT PRIMARY KEY);
                    """;
                await schema.ExecuteNonQueryAsync();
            }
            await EnsureDefaultConversationAsync(connection);
            await MigrateLegacyJsonAsync(connection);
            await MigrateOldSqliteHistoryAsync(connection);
            return connection;
        }
        catch { await connection.DisposeAsync(); throw; }
    }

    private static async Task EnsureDefaultConversationAsync(SqliteConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO Conversations (Id, Title, CreatedUtc, UpdatedUtc)
            VALUES ('default', 'My conversation', $now, $now);
            """;
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync();
    }

    private async Task MigrateLegacyJsonAsync(SqliteConnection connection)
    {
        if (!File.Exists(LegacyJsonPath)) return;
        await using var flag = connection.CreateCommand();
        flag.CommandText = "SELECT COUNT(*) FROM MigrationFlags WHERE Name='legacy-json';";
        if (Convert.ToInt64(await flag.ExecuteScalarAsync()) > 0) return;

        List<ChatMessage>? messages;
        try { messages = JsonSerializer.Deserialize<List<ChatMessage>>(await File.ReadAllTextAsync(LegacyJsonPath)); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        { AppLog.Warning("chat.history.legacy_migration.skipped", ex); return; }
        if (messages is { Count: > 0 })
            await InsertMigratedMessagesAsync(connection, messages.TakeLast(200));
        await MarkMigrationAsync(connection, "legacy-json");
        var backup = LegacyJsonPath + ".migrated";
        if (File.Exists(backup)) backup += "." + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
        File.Move(LegacyJsonPath, backup);
        AppLog.Info("chat.history.legacy_migration.completed", $"messages={messages?.Count ?? 0}");
    }

    private static async Task MigrateOldSqliteHistoryAsync(SqliteConnection connection)
    {
        await using var check = connection.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM MigrationFlags WHERE Name='old-chat-table';";
        if (Convert.ToInt64(await check.ExecuteScalarAsync()) > 0) return;
        await using var exists = connection.CreateCommand();
        exists.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='ChatMessages';";
        if (Convert.ToInt64(await exists.ExecuteScalarAsync()) == 0)
        { await MarkMigrationAsync(connection, "old-chat-table"); return; }
        await using var count = connection.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM ChatMessages;";
        if (Convert.ToInt64(await count.ExecuteScalarAsync()) > 0)
        {
            await using var read = connection.CreateCommand();
            read.CommandText = "SELECT Role, Content FROM ChatMessages ORDER BY Id DESC LIMIT 200;";
            var old = new List<ChatMessage>();
            await using var reader = await read.ExecuteReaderAsync();
            while (await reader.ReadAsync()) old.Add(new ChatMessage(reader.GetString(0), reader.GetString(1)));
            old.Reverse();
            await InsertMigratedMessagesAsync(connection, old);
        }
        await MarkMigrationAsync(connection, "old-chat-table");
    }

    private static async Task InsertMigratedMessagesAsync(SqliteConnection connection, IEnumerable<ChatMessage> messages)
    {
        await using var transaction = await connection.BeginTransactionAsync();
        foreach (var message in messages)
        {
            await using var insert = connection.CreateCommand();
            insert.Transaction = (SqliteTransaction)transaction;
            insert.CommandText = "INSERT INTO ConversationMessages (ConversationId, Role, Content, CreatedUtc) VALUES ('default', $role, $content, $now);";
            insert.Parameters.AddWithValue("$role", message.Role);
            insert.Parameters.AddWithValue("$content", message.Content);
            insert.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            await insert.ExecuteNonQueryAsync();
        }
        await transaction.CommitAsync();
    }

    private static async Task MarkMigrationAsync(SqliteConnection connection, string name)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT OR IGNORE INTO MigrationFlags (Name) VALUES ($name);";
        command.Parameters.AddWithValue("$name", name);
        await command.ExecuteNonQueryAsync();
    }
}
