using System.IO;
using Microsoft.Data.Sqlite;

namespace SHADOW.Desktop;

internal sealed record LearnedSkill(long Id, string Name, string Category, string Source, string Summary,
    string Techniques, string Examples, DateTime CreatedUtc, DateTime UpdatedUtc);

internal sealed record LearnedSkillRevision(long SkillId, int Version, string Name, string Category,
    string Source, string Summary, string Techniques, string Examples, DateTime UpdatedUtc);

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
        using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO LearnedSkills (Name, Category, Source, Summary, Techniques, Examples, CreatedUtc, UpdatedUtc)
            VALUES ($name, $category, $source, $summary, $techniques, $examples, $now, $now);
            SELECT last_insert_rowid();
            """;
        var now = DateTime.UtcNow.ToString("O");
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$category", category);
        command.Parameters.AddWithValue("$source", source);
        command.Parameters.AddWithValue("$summary", summary);
        command.Parameters.AddWithValue("$techniques", techniques);
        command.Parameters.AddWithValue("$examples", examples);
        command.Parameters.AddWithValue("$now", now);
        var id = Convert.ToInt64(await command.ExecuteScalarAsync());

        await using var version = connection.CreateCommand();
        version.Transaction = transaction;
        version.CommandText = """
            INSERT INTO LearnedSkillVersions
                (SkillId, Version, Name, Category, Source, Summary, Techniques, Examples, UpdatedUtc)
            VALUES ($id, 1, $name, $category, $source, $summary, $techniques, $examples, $now);
            """;
        version.Parameters.AddWithValue("$id", id);
        version.Parameters.AddWithValue("$name", name);
        version.Parameters.AddWithValue("$category", category);
        version.Parameters.AddWithValue("$source", source);
        version.Parameters.AddWithValue("$summary", summary);
        version.Parameters.AddWithValue("$techniques", techniques);
        version.Parameters.AddWithValue("$examples", examples);
        version.Parameters.AddWithValue("$now", now);
        await version.ExecuteNonQueryAsync();
        transaction.Commit();
        return id;
    }

    internal async Task<LearnedSkill?> GetByIdAsync(long id)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Name, Category, Source, Summary, Techniques, Examples, CreatedUtc, UpdatedUtc
            FROM LearnedSkills WHERE Id=$id LIMIT 1;
            """;
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;
        return new LearnedSkill(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
            reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetString(6),
            ParseDate(reader.GetString(7)), ParseDate(reader.GetString(8)));
    }

    internal async Task<int> ReviseAsync(long id, DateTime expectedUpdatedUtc, string name, string category,
        string summary, string techniques, string examples = "")
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
        name = Required(name, nameof(name), 120);
        category = Required(category, nameof(category), 60);
        summary = Required(summary, nameof(summary), 4000);
        techniques = Required(techniques, nameof(techniques), 8000);
        examples = Optional(examples, 8000);

        var expected = expectedUpdatedUtc.ToUniversalTime().ToString("O");
        var now = DateTime.UtcNow.ToString("O");
        await using var connection = await OpenAsync();
        using var transaction = connection.BeginTransaction();

        await using var current = connection.CreateCommand();
        current.Transaction = transaction;
        current.CommandText = "SELECT Source FROM LearnedSkills WHERE Id=$id AND UpdatedUtc=$expected LIMIT 1;";
        current.Parameters.AddWithValue("$id", id);
        current.Parameters.AddWithValue("$expected", expected);
        var sourceValue = await current.ExecuteScalarAsync();
        if (sourceValue is not string source)
            throw new InvalidOperationException("This skill changed or was deleted after it was reviewed. Reload it and prepare a fresh revision.");

        await using var versionQuery = connection.CreateCommand();
        versionQuery.Transaction = transaction;
        versionQuery.CommandText = "SELECT COALESCE(MAX(Version), 0) + 1 FROM LearnedSkillVersions WHERE SkillId=$id;";
        versionQuery.Parameters.AddWithValue("$id", id);
        var nextVersion = Convert.ToInt32(await versionQuery.ExecuteScalarAsync());

        await using var update = connection.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = """
            UPDATE LearnedSkills
            SET Name=$name, Category=$category, Summary=$summary, Techniques=$techniques,
                Examples=$examples, UpdatedUtc=$now
            WHERE Id=$id AND UpdatedUtc=$expected;
            """;
        update.Parameters.AddWithValue("$name", name);
        update.Parameters.AddWithValue("$category", category);
        update.Parameters.AddWithValue("$summary", summary);
        update.Parameters.AddWithValue("$techniques", techniques);
        update.Parameters.AddWithValue("$examples", examples);
        update.Parameters.AddWithValue("$now", now);
        update.Parameters.AddWithValue("$id", id);
        update.Parameters.AddWithValue("$expected", expected);
        if (await update.ExecuteNonQueryAsync() != 1)
            throw new InvalidOperationException("This skill changed or was deleted after it was reviewed. Reload it and prepare a fresh revision.");

        await using var snapshot = connection.CreateCommand();
        snapshot.Transaction = transaction;
        snapshot.CommandText = """
            INSERT INTO LearnedSkillVersions
                (SkillId, Version, Name, Category, Source, Summary, Techniques, Examples, UpdatedUtc)
            VALUES ($id, $version, $name, $category, $source, $summary, $techniques, $examples, $now);
            """;
        snapshot.Parameters.AddWithValue("$id", id);
        snapshot.Parameters.AddWithValue("$version", nextVersion);
        snapshot.Parameters.AddWithValue("$name", name);
        snapshot.Parameters.AddWithValue("$category", category);
        snapshot.Parameters.AddWithValue("$source", source);
        snapshot.Parameters.AddWithValue("$summary", summary);
        snapshot.Parameters.AddWithValue("$techniques", techniques);
        snapshot.Parameters.AddWithValue("$examples", examples);
        snapshot.Parameters.AddWithValue("$now", now);
        await snapshot.ExecuteNonQueryAsync();
        transaction.Commit();
        return nextVersion;
    }

    internal async Task<IReadOnlyList<LearnedSkillRevision>> ListVersionsAsync(long skillId, int limit = 20)
    {
        if (skillId <= 0) throw new ArgumentOutOfRangeException(nameof(skillId));
        limit = Math.Clamp(limit, 1, 50);
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT SkillId, Version, Name, Category, Source, Summary, Techniques, Examples, UpdatedUtc
            FROM LearnedSkillVersions WHERE SkillId=$id ORDER BY Version DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$id", skillId);
        command.Parameters.AddWithValue("$limit", limit);
        var versions = new List<LearnedSkillRevision>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            versions.Add(new LearnedSkillRevision(reader.GetInt64(0), reader.GetInt32(1),
                reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetString(5),
                reader.GetString(6), reader.GetString(7), ParseDate(reader.GetString(8))));
        return versions;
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
        using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            DELETE FROM LearnedSkillVersions WHERE SkillId=$id;
            DELETE FROM LearnedSkills WHERE Id=$id;
            """;
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync();
        transaction.Commit();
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
                CREATE TABLE IF NOT EXISTS LearnedSkillVersions (
                    SkillId INTEGER NOT NULL,
                    Version INTEGER NOT NULL,
                    Name TEXT NOT NULL,
                    Category TEXT NOT NULL,
                    Source TEXT NOT NULL DEFAULT '',
                    Summary TEXT NOT NULL,
                    Techniques TEXT NOT NULL,
                    Examples TEXT NOT NULL DEFAULT '',
                    UpdatedUtc TEXT NOT NULL,
                    PRIMARY KEY (SkillId, Version)
                );
                CREATE INDEX IF NOT EXISTS IX_LearnedSkillVersions_SkillIdVersion
                    ON LearnedSkillVersions(SkillId, Version);
                INSERT OR IGNORE INTO LearnedSkillVersions
                    (SkillId, Version, Name, Category, Source, Summary, Techniques, Examples, UpdatedUtc)
                SELECT Id, 1, Name, Category, Source, Summary, Techniques, Examples, UpdatedUtc
                FROM LearnedSkills;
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
