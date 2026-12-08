using System.IO;
using Microsoft.Data.Sqlite;

namespace SHADOW.Desktop;

internal sealed record SkillPracticeReview(long Id, long SkillId, string Task, string Outcome,
    int Rating, string Feedback, DateTime CreatedUtc);

/// <summary>Append-only practice evidence for reviewing skills without silently rewriting them.</summary>
internal sealed class SkillPracticeStore
{
    private readonly string _directory;

    internal SkillPracticeStore(string directory) =>
        _directory = Path.GetFullPath(string.IsNullOrWhiteSpace(directory)
            ? throw new ArgumentException("A storage directory is required.", nameof(directory))
            : directory);

    internal SkillPracticeStore() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SHADOW")) { }

    private string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = Path.Combine(_directory, "shadow.db"),
        Mode = SqliteOpenMode.ReadWriteCreate,
        Cache = SqliteCacheMode.Shared
    }.ToString();

    internal async Task<long> SaveAsync(long skillId, string task, string outcome, int rating, string feedback)
    {
        if (skillId <= 0) throw new ArgumentOutOfRangeException(nameof(skillId));
        task = Required(task, 1000, nameof(task));
        outcome = Required(outcome, 20, nameof(outcome)).ToLowerInvariant();
        if (outcome is not ("success" or "partial" or "failed"))
            throw new ArgumentException("Outcome must be success, partial, or failed.", nameof(outcome));
        if (rating is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(rating));
        feedback = Required(feedback, 3000, nameof(feedback));

        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO SkillPracticeReviews (SkillId, Task, Outcome, Rating, Feedback, CreatedUtc)
            SELECT $skillId, $task, $outcome, $rating, $feedback, $now
            WHERE EXISTS (SELECT 1 FROM LearnedSkills WHERE Id=$skillId);
            SELECT CASE WHEN changes()=1 THEN last_insert_rowid() ELSE 0 END;
            """;
        command.Parameters.AddWithValue("$skillId", skillId);
        command.Parameters.AddWithValue("$task", task);
        command.Parameters.AddWithValue("$outcome", outcome);
        command.Parameters.AddWithValue("$rating", rating);
        command.Parameters.AddWithValue("$feedback", feedback);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        var id = Convert.ToInt64(await command.ExecuteScalarAsync());
        if (id == 0) throw new ArgumentException("The referenced learned skill does not exist.", nameof(skillId));
        return id;
    }

    internal async Task<IReadOnlyList<SkillPracticeReview>> SearchAsync(long skillId, int limit = 20)
    {
        if (skillId <= 0) throw new ArgumentOutOfRangeException(nameof(skillId));
        limit = Math.Clamp(limit, 1, 50);
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, SkillId, Task, Outcome, Rating, Feedback, CreatedUtc
            FROM SkillPracticeReviews WHERE SkillId=$skillId
            ORDER BY Id DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$skillId", skillId);
        command.Parameters.AddWithValue("$limit", limit);
        var items = new List<SkillPracticeReview>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            items.Add(new SkillPracticeReview(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2),
                reader.GetString(3), reader.GetInt32(4), reader.GetString(5),
                DateTime.TryParse(reader.GetString(6), out var date) ? date : DateTime.UtcNow));
        return items;
    }

    private async Task<SqliteConnection> OpenAsync()
    {
        Directory.CreateDirectory(_directory);
        var connection = new SqliteConnection(ConnectionString);
        try
        {
            await connection.OpenAsync();
            await using var schema = connection.CreateCommand();
            schema.CommandText = """
                CREATE TABLE IF NOT EXISTS SkillPracticeReviews (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    SkillId INTEGER NOT NULL,
                    Task TEXT NOT NULL,
                    Outcome TEXT NOT NULL,
                    Rating INTEGER NOT NULL CHECK (Rating BETWEEN 1 AND 5),
                    Feedback TEXT NOT NULL,
                    CreatedUtc TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS IX_SkillPracticeReviews_SkillId
                    ON SkillPracticeReviews(SkillId, Id DESC);
                """;
            await schema.ExecuteNonQueryAsync();
            return connection;
        }
        catch { await connection.DisposeAsync(); throw; }
    }

    private static string Required(string value, int max, string field)
    {
        value = (value ?? "").Trim();
        if (value.Length == 0 || value.Length > max)
            throw new ArgumentException($"The {field} field must contain 1–{max} characters.", field);
        return value;
    }
}
