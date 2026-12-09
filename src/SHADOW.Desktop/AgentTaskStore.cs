using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace SHADOW.Desktop;

/// <summary>
/// Local SQLite history for bounded specialist task metadata and results.
/// Raw tool arguments are deliberately never persisted.
/// </summary>
internal sealed class AgentTaskStore
{
    private const int RetainedTaskLimit = 500;
    private readonly string _directory;

    private static readonly Lazy<AgentTaskStore> SharedStore = new(() => new AgentTaskStore(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SHADOW")));

    public static AgentTaskStore Shared => SharedStore.Value;

    internal AgentTaskStore(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new ArgumentException("A task-history directory is required.", nameof(directory));
        _directory = Path.GetFullPath(directory);
        InitializeAndRecover();
    }

    private string DatabasePath => Path.Combine(_directory, "shadow.db");
    private string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = DatabasePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Cache = SqliteCacheMode.Shared
    }.ToString();

    public IReadOnlyList<AgentTask> ListTasks(int limit = RetainedTaskLimit)
    {
        if (limit is < 1 or > RetainedTaskLimit)
            throw new ArgumentOutOfRangeException(nameof(limit));
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, AgentId, Description, Status, CreatedUtc, UpdatedUtc,
                   Result, Error, RequiresUserAction
            FROM AgentTasks
            ORDER BY CreatedUtc DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var tasks = new List<AgentTask>();
        while (reader.Read())
        {
            if (!Enum.TryParse<AgentTaskStatus>(reader.GetString(3), ignoreCase: false, out var status))
                status = AgentTaskStatus.Failed;
            tasks.Add(new AgentTask(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                status,
                ParseUtc(reader.GetString(4)),
                ParseUtc(reader.GetString(5)),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.GetInt32(8) != 0));
        }
        return tasks;
    }

    public void SaveTask(AgentTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO AgentTasks
                    (Id, AgentId, Description, Status, CreatedUtc, UpdatedUtc, Result, Error, RequiresUserAction)
                VALUES
                    ($id, $agent, $description, $status, $created, $updated, $result, $error, $handoff)
                ON CONFLICT(Id) DO UPDATE SET
                    AgentId=excluded.AgentId,
                    Description=excluded.Description,
                    Status=excluded.Status,
                    UpdatedUtc=excluded.UpdatedUtc,
                    Result=excluded.Result,
                    Error=excluded.Error,
                    RequiresUserAction=excluded.RequiresUserAction;
                """;
            command.Parameters.AddWithValue("$id", task.Id);
            command.Parameters.AddWithValue("$agent", task.AgentId);
            command.Parameters.AddWithValue("$description", Limit(task.Description, 4000));
            command.Parameters.AddWithValue("$status", task.Status.ToString());
            command.Parameters.AddWithValue("$created", task.CreatedUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$updated", task.UpdatedUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$result", (object?)Limit(task.Result, 16_000) ?? DBNull.Value);
            command.Parameters.AddWithValue("$error", (object?)Limit(task.Error, 4_000) ?? DBNull.Value);
            command.Parameters.AddWithValue("$handoff", task.RequiresUserAction ? 1 : 0);
            command.ExecuteNonQuery();
        }

        using (var trim = connection.CreateCommand())
        {
            trim.Transaction = transaction;
            trim.CommandText = """
                DELETE FROM AgentTasks
                WHERE Id NOT IN (
                    SELECT Id FROM AgentTasks
                    ORDER BY CreatedUtc DESC
                    LIMIT $keep
                );
                """;
            trim.Parameters.AddWithValue("$keep", RetainedTaskLimit);
            trim.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    private void InitializeAndRecover()
    {
        using var connection = Open();
        using (var schema = connection.CreateCommand())
        {
            schema.CommandText = """
                CREATE TABLE IF NOT EXISTS AgentTasks (
                    Id TEXT PRIMARY KEY,
                    AgentId TEXT NOT NULL,
                    Description TEXT NOT NULL,
                    Status TEXT NOT NULL,
                    CreatedUtc TEXT NOT NULL,
                    UpdatedUtc TEXT NOT NULL,
                    Result TEXT NULL,
                    Error TEXT NULL,
                    RequiresUserAction INTEGER NOT NULL DEFAULT 0
                );
                CREATE INDEX IF NOT EXISTS IX_AgentTasks_CreatedUtc ON AgentTasks(CreatedUtc DESC);
                CREATE INDEX IF NOT EXISTS IX_AgentTasks_Status ON AgentTasks(Status);
                """;
            schema.ExecuteNonQuery();
        }

        using var recover = connection.CreateCommand();
        recover.CommandText = """
            UPDATE AgentTasks
            SET Status=$failed,
                UpdatedUtc=$now,
                Error='Application restarted before this task reached a final state.',
                RequiresUserAction=0
            WHERE Status IN ($pending, $running);
            """;
        recover.Parameters.AddWithValue("$failed", AgentTaskStatus.Failed.ToString());
        recover.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        recover.Parameters.AddWithValue("$pending", AgentTaskStatus.Pending.ToString());
        recover.Parameters.AddWithValue("$running", AgentTaskStatus.Running.ToString());
        recover.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        Directory.CreateDirectory(_directory);
        var connection = new SqliteConnection(ConnectionString);
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static DateTimeOffset ParseUtc(string value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed
            : DateTimeOffset.UtcNow;

    private static string? Limit(string? value, int maximum) =>
        string.IsNullOrEmpty(value) ? value : value.Length <= maximum ? value : value[..maximum];
}
