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
        var terms = NormalizeSearchText(task).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(term => term.Length >= 3)
            .SelectMany(term => RomanUrduAliases.TryGetValue(term, out var aliases)
                ? new[] { term }.Concat(aliases)
                : new[] { term })
            .Distinct(StringComparer.Ordinal)
            .Take(32)
            .ToArray();
        if (terms.Length == 0) return Array.Empty<LearnedSkill>();

        // Normalize both Urdu/Arabic letter variants and Unicode combining marks before
        // comparing. SQLite's lower()/instr() does not provide reliable Urdu matching.
        var candidates = await SearchAsync(limit: 100);
        return candidates
            .Select(skill =>
            {
                var searchable = NormalizeSearchText(string.Join(" ", skill.Name, skill.Category,
                    skill.Summary, skill.Techniques, skill.Examples));
                var score = terms.Count(term => searchable.Contains(term, StringComparison.Ordinal));
                return (Skill: skill, Score: score);
            })
            .Where(match => match.Score > 0)
            .OrderByDescending(match => match.Score)
            .ThenByDescending(match => match.Skill.UpdatedUtc)
            .Take(limit)
            .Select(match => match.Skill)
            .ToArray();
    }

    internal async Task DeleteAsync(long id)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM LearnedSkills WHERE Id=$id;";
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync();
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

    // Small, explicit cross-script vocabulary for common assistant tasks.
    // It is a retrieval aid, not a claim of complete Urdu transliteration.
    private static readonly IReadOnlyDictionary<string, string[]> RomanUrduAliases =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["urdu"] = ["اردو"], ["اردو"] = ["urdu"],
            ["awaz"] = ["آواز"], ["awaaz"] = ["آواز"], ["آواز"] = ["awaz", "awaaz"],
            ["samajhna"] = ["سمجھنا"], ["سمجھنا"] = ["samajhna"],
            ["seekhna"] = ["سیکھنا"], ["سیکھنا"] = ["seekhna"],
            ["bolna"] = ["بولنا"], ["بولنا"] = ["bolna"],
            ["likhna"] = ["لکھنا"], ["لکھنا"] = ["likhna"],
            ["zaban"] = ["زبان"], ["zubaan"] = ["زبان"], ["زبان"] = ["zaban", "zubaan"],
            ["kaam"] = ["کام"], ["کام"] = ["kaam"],
            ["madad"] = ["مدد"], ["مدد"] = ["madad"],
            ["yaad"] = ["یاد"], ["یاد"] = ["yaad"],
            ["computer"] = ["کمپیوٹر"], ["کمپیوٹر"] = ["computer"],
            ["file"] = ["فائل"], ["فائل"] = ["file"],
            ["video"] = ["ویڈیو"], ["ویڈیو"] = ["video"],
            ["maharat"] = ["مہارت"], ["مہارت"] = ["maharat"]
        };

    private static string NormalizeSearchText(string value)
    {
        value = (value ?? "").Normalize(System.Text.NormalizationForm.FormKC).ToLowerInvariant()
            .Replace('ك', 'ک').Replace('ي', 'ی').Replace('ى', 'ی')
            .Replace('ۀ', 'ہ').Replace('ة', 'ہ').Replace('\u0640', ' ');
        var normalized = new System.Text.StringBuilder(value.Length);
        foreach (var character in value)
        {
            var category = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(character);
            if (category is System.Globalization.UnicodeCategory.NonSpacingMark or
                System.Globalization.UnicodeCategory.SpacingCombiningMark or
                System.Globalization.UnicodeCategory.EnclosingMark)
                continue;
            normalized.Append(char.IsLetterOrDigit(character) ? character : ' ');
        }
        return string.Join(" ", normalized.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static DateTime ParseDate(string value) =>
        DateTime.TryParse(value, out var date) ? date : DateTime.UtcNow;
}
