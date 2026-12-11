using System.IO;
using Microsoft.Data.Sqlite;

namespace SHADOW.Desktop;

internal sealed record LearnedSkill(long Id, string Name, string Category, string Source, string Summary,
    string Techniques, string Examples, DateTime CreatedUtc, DateTime UpdatedUtc);

/// <summary>
/// Stores user-approved, reusable skill notes distilled from lessons and demonstrations.
/// This is a persistent knowledge library, not a model-weight update.
/// </summary>
internal sealed class SkillLibraryStore
{
    private readonly string _directory;

    internal SkillLibraryStore(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new ArgumentException("A storage directory is required.", nameof(directory));
        _directory = Path.GetFullPath(directory);
    }

    internal SkillLibraryStore()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SHADOW"))
    {
    }

    private string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = Path.Combine(_directory, "shadow.db"),
        Mode = SqliteOpenMode.ReadWriteCreate,
        Cache = SqliteCacheMode.Shared
    }.ToString();

    internal async Task<long> SaveAsync(string name, string category, string source, string summary,
        string techniques, string examples = "")
    {
        name = Required(name, nameof(name), 120);
        category = Required(category, nameof(category), 60);
        source = Optional(source, 500);
        summary = Required(summary, nameof(summary), 4000);
        techniques = Required(techniques, nameof(techniques), 8000);
        examples = Optional(examples, 8000);

        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO LearnedSkills (Name, Category, Source, Summary, Techniques, Examples, CreatedUtc, UpdatedUtc)
            VALUES ($name, $category, $source, $summary, $techniques, $examples, $now, $now);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$category", category);
        command.Parameters.AddWithValue("$source", source);
        command.Parameters.AddWithValue("$summary", summary);
        command.Parameters.AddWithValue("$techniques", techniques);
        command.Parameters.AddWithValue("$examples", examples);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    internal async Task<IReadOnlyList<LearnedSkill>> SearchAsync(string query = "", string? category = null, int limit = 20)
    {
        query = Optional(query, 200);
        category = Optional(category ?? "", 60);
        limit = Math.Clamp(limit, 1, 100);
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Name, Category, Source, Summary, Techniques, Examples, CreatedUtc, UpdatedUtc
            FROM LearnedSkills
            WHERE ($query = '' OR instr(lower(Name), lower($query)) > 0
                OR instr(lower(Category), lower($query)) > 0
                OR instr(lower(Summary), lower($query)) > 0
                OR instr(lower(Techniques), lower($query)) > 0
                OR instr(lower(Examples), lower($query)) > 0)
              AND ($category = '' OR lower(Category) = lower($category))
            ORDER BY UpdatedUtc DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$query", query);
        command.Parameters.AddWithValue("$category", category);
        command.Parameters.AddWithValue("$limit", limit);
        var items = new List<LearnedSkill>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            items.Add(new LearnedSkill(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetString(6),
                ParseDate(reader.GetString(7)), ParseDate(reader.GetString(8))));
        return items;
    }

    internal async Task<IReadOnlyList<LearnedSkill>> SearchRelevantAsync(string task, int limit = 5)
    {
        task = Optional(task, 4000);
        limit = Math.Clamp(limit, 1, 10);
        var terms = task.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(term => new string(term.Where(char.IsLetterOrDigit).ToArray()))
            .Where(term => term.Length >= 4)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToArray();
        if (terms.Length == 0) return Array.Empty<LearnedSkill>();

        var matches = new Dictionary<long, LearnedSkill>();
        foreach (var term in terms)
        {
            foreach (var skill in await SearchAsync(term, limit: limit))
                matches.TryAdd(skill.Id, skill);
        }

        return matches.Values
            .OrderByDescending(skill => terms.Count(term =>
                (skill.Name + " " + skill.Category + " " + skill.Summary + " " + skill.Techniques + " " + skill.Examples)
                .Contains(term, StringComparison.OrdinalIgnoreCase)))
            .ThenByDescending(skill => skill.UpdatedUtc)
            .Take(limit)
            .ToArray();
    }

    internal async Task DeleteAsync(long id)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
        await using var connection = await OpenAsync();
        await using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            DELETE FROM SkillPracticeReviews WHERE SkillId=$id;
            DELETE FROM LearnedSkills WHERE Id=$id;
            """;
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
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
                CREATE TABLE IF NOT EXISTS LearnedSkills (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name TEXT NOT NULL,
                    Category TEXT NOT NULL,
                    Source TEXT NOT NULL DEFAULT '',
                    Summary TEXT NOT NULL,
                    Techniques TEXT NOT NULL,
                    Examples TEXT NOT NULL DEFAULT '',
                    CreatedUtc TEXT NOT NULL,
                    UpdatedUtc TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS IX_LearnedSkills_UpdatedUtc ON LearnedSkills(UpdatedUtc);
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

    private static string Required(string value, string field, int max)
    {
        value = Optional(value, max);
        if (value.Length == 0) throw new ArgumentException(field + " cannot be empty.", field);
        return value;
    }

    private static string Optional(string value, int max)
    {
        value = (value ?? "").Trim();
        if (value.Length > max) throw new ArgumentException("Text exceeds the " + max + " character limit.");
        return value;
    }

    private static DateTime ParseDate(string value) =>
        DateTime.TryParse(value, out var date) ? date : DateTime.UtcNow;
}
