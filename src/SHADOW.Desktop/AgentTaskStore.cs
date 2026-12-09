using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SHADOW.Desktop;

/// <summary>
/// Local SQLite history for bounded specialist task lifecycle metadata only.
/// Raw tool arguments are deliberately never persisted.
/// </summary>
internal sealed class AgentTaskStore
{
    private const int RetainedTaskLimit = 500;
    private readonly string _directory;
    private readonly bool _persistEnabled;

    private static readonly Lazy<AgentTaskStore> SharedStore = new(() => new AgentTaskStore(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SHADOW")));

    public static AgentTaskStore Shared => SharedStore.Value;
    public static event EventHandler? TaskHistoryChanged;

    internal AgentTaskStore(string directory, bool persistEnabled = true)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new ArgumentException("A task-history directory is required.", nameof(directory));
        _directory = Path.GetFullPath(directory);
        _persistEnabled = persistEnabled;
        if (_persistEnabled)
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
        if (!_persistEnabled)
            return Array.Empty<AgentTask>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, AgentId, Description, Status, CreatedUtc, UpdatedUtc,
                   Result, Error, RequiresUserAction, PlanId, TaskKey, DependsOnJson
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
                reader.GetInt32(8) != 0,
                PlanId: reader.IsDBNull(9) ? null : reader.GetString(9),
                TaskKey: reader.IsDBNull(10) ? null : reader.GetString(10),
                DependsOn: ParseDependencies(reader.IsDBNull(11) ? null : reader.GetString(11))));
        }
        return tasks;
    }

    public void SaveTask(AgentTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (!_persistEnabled)
            return;
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO AgentTasks
                    (Id, AgentId, Description, Status, CreatedUtc, UpdatedUtc, Result, Error, RequiresUserAction,
                     PlanId, TaskKey, DependsOnJson)
                VALUES
                    ($id, $agent, $description, $status, $created, $updated, $result, $error, $handoff,
                     $planId, $taskKey, $dependsOn)
                ON CONFLICT(Id) DO UPDATE SET
                    AgentId=excluded.AgentId,
                    Description=excluded.Description,
                    Status=excluded.Status,
                    UpdatedUtc=excluded.UpdatedUtc,
                    Result=excluded.Result,
                    Error=excluded.Error,
                    RequiresUserAction=excluded.RequiresUserAction,
                    PlanId=excluded.PlanId,
                    TaskKey=excluded.TaskKey,
                    DependsOnJson=excluded.DependsOnJson;
                """;
            command.Parameters.AddWithValue("$id", task.Id);
            command.Parameters.AddWithValue("$agent", task.AgentId);
            command.Parameters.AddWithValue("$description", SafeTaskLabel(task.Description));
            command.Parameters.AddWithValue("$status", task.Status.ToString());
            command.Parameters.AddWithValue("$created", task.CreatedUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$updated", task.UpdatedUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            // Tool output can contain private document text, file contents, or external data.
            // Keep durable history to lifecycle metadata and a tool-name label only.
            command.Parameters.AddWithValue("$result", DBNull.Value);
            command.Parameters.AddWithValue("$error", SafeStatusNote(task.Status));
            command.Parameters.AddWithValue("$handoff", task.RequiresUserAction ? 1 : 0);
            command.Parameters.AddWithValue("$planId", (object?)task.PlanId ?? DBNull.Value);
            command.Parameters.AddWithValue("$taskKey", (object?)task.TaskKey ?? DBNull.Value);
            command.Parameters.AddWithValue("$dependsOn", JsonSerializer.Serialize(task.DependsOn ?? Array.Empty<string>()));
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
        try
        {
            TaskHistoryChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            AppLog.Error("agent_tasks.history_notification.failed", ex);
        }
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
                    RequiresUserAction INTEGER NOT NULL DEFAULT 0,
                    PlanId TEXT NULL,
                    TaskKey TEXT NULL,
                    DependsOnJson TEXT NOT NULL DEFAULT '[]'
                );
                CREATE INDEX IF NOT EXISTS IX_AgentTasks_CreatedUtc ON AgentTasks(CreatedUtc DESC);
                CREATE INDEX IF NOT EXISTS IX_AgentTasks_Status ON AgentTasks(Status);
                """;
            schema.ExecuteNonQuery();
        }

        // Upgrade databases created by earlier SHADOW builds without deleting task history.
        EnsureColumn(connection, "PlanId", "TEXT NULL");
        EnsureColumn(connection, "TaskKey", "TEXT NULL");
        EnsureColumn(connection, "DependsOnJson", "TEXT NOT NULL DEFAULT '[]'");
        using (var planIndex = connection.CreateCommand())
        {
            planIndex.CommandText = "CREATE INDEX IF NOT EXISTS IX_AgentTasks_PlanId ON AgentTasks(PlanId);";
            planIndex.ExecuteNonQuery();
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

    private static void EnsureColumn(SqliteConnection connection, string columnName, string definition)
    {
        using (var inspect = connection.CreateCommand())
        {
            inspect.CommandText = "PRAGMA table_info(AgentTasks);";
            using var reader = inspect.ExecuteReader();
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
                    return;
            }
        }

        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE AgentTasks ADD COLUMN {columnName} {definition};";
        alter.ExecuteNonQuery();
    }

    private static IReadOnlyList<string> ParseDependencies(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<string>();
        try
        {
            return JsonSerializer.Deserialize<string[]>(json) ?? Array.Empty<string>();
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }
    }

    private static string SafeTaskLabel(string description)
    {
        foreach (var line in description.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = line.Trim();
            if (candidate.StartsWith("Tool:", StringComparison.OrdinalIgnoreCase))
                return Limit(candidate, 100) ?? "Specialist task";
        }
        return "Specialist task";
    }

    private static string SafeStatusNote(AgentTaskStatus status) => status switch
    {
        AgentTaskStatus.Pending => "Awaiting execution.",
        AgentTaskStatus.Running => "In progress.",
        AgentTaskStatus.Succeeded => "Completed; output was not stored.",
        AgentTaskStatus.Failed => "Failed; diagnostic details were not stored.",
        AgentTaskStatus.Cancelled => "Cancelled or not approved.",
        _ => "Status unavailable."
    };

    private static DateTimeOffset ParseUtc(string value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed
            : DateTimeOffset.UtcNow;

    private static string? Limit(string? value, int maximum) =>
        string.IsNullOrEmpty(value) ? value : value.Length <= maximum ? value : value[..maximum];
}
