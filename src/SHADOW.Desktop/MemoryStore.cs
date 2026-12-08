using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace SHADOW.Desktop;

internal sealed record MemoryEntry(long Id, string Category, string Content, DateTime CreatedUtc);

internal sealed class MemoryStore
{
    private readonly string _directory;

    public MemoryStore()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SHADOW"))
    {
    }

    internal MemoryStore(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new ArgumentException("A storage directory is required.", nameof(directory));
        _directory = Path.GetFullPath(directory);
    }
    private string DatabasePath => Path.Combine(_directory, "shadow.db");
    private string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = DatabasePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Cache = SqliteCacheMode.Shared
    }.ToString();

    public async Task<IReadOnlyList<MemoryEntry>> ListAsync(string? searchTerm = null)
    {
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        var term = searchTerm?.Trim();
        if (term?.Length > 200)
            throw new ArgumentException("Memory search must be 200 characters or fewer.", nameof(searchTerm));
        if (string.IsNullOrWhiteSpace(term))
        {
            command.CommandText = "SELECT Id, Category, Content, CreatedUtc FROM MemoryEntries ORDER BY CreatedUtc DESC LIMIT 500;";
        }
        else
        {
            command.CommandText = """
                SELECT Id, Category, Content, CreatedUtc
                FROM MemoryEntries
                WHERE instr(lower(Category), lower($term)) > 0
                   OR instr(lower(Content), lower($term)) > 0
                ORDER BY CreatedUtc DESC
                LIMIT 500;
                """;
            command.Parameters.AddWithValue("$term", term);
        }

        var entries = new List<MemoryEntry>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            entries.Add(new MemoryEntry(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                DateTime.TryParse(reader.GetString(3), CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var date) ? date : DateTime.UtcNow));
        return entries;
    }

    public async Task<IReadOnlyList<MemoryEntry>> SearchRelevantAsync(string task, int limit = 5)
    {
        task = (task ?? string.Empty).Trim();
        if (task.Length > 4000)
            throw new ArgumentException("Memory relevance query must be 4,000 characters or fewer.", nameof(task));
        limit = Math.Clamp(limit, 1, 20);
        var terms = task.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(term => new string(term.Where(char.IsLetterOrDigit).ToArray()))
            .Where(term => term.Length >= 4)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToArray();
        if (terms.Length == 0) return Array.Empty<MemoryEntry>();

        var matches = new Dictionary<long, MemoryEntry>();
        foreach (var term in terms)
        {
            foreach (var entry in await ListAsync(term))
                matches.TryAdd(entry.Id, entry);
        }

        return matches.Values
            .OrderByDescending(entry => terms.Count(term =>
                (entry.Category + " " + entry.Content).Contains(term, StringComparison.OrdinalIgnoreCase)))
            .ThenByDescending(entry => entry.CreatedUtc)
            .Take(limit)
            .ToArray();
    }

    public async Task<long> AddAsync(string category, string content)
    {
        category = string.IsNullOrWhiteSpace(category) ? "General" : category.Trim();
        content = content.Trim();
        if (content.Length == 0) throw new ArgumentException("Memory content cannot be empty.", nameof(content));
        if (category.Length > 40) category = category[..40];
        if (content.Length > 2000) throw new ArgumentException("Memory content must be 2,000 characters or fewer.", nameof(content));

        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO MemoryEntries (Category, Content, CreatedUtc) VALUES ($category, $content, $now); SELECT last_insert_rowid();";
        command.Parameters.AddWithValue("$category", category);
        command.Parameters.AddWithValue("$content", content);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    public async Task DeleteAsync(long id)
    {
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM MemoryEntries WHERE Id=$id;";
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
                CREATE TABLE IF NOT EXISTS MemoryEntries (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Category TEXT NOT NULL,
                    Content TEXT NOT NULL,
                    CreatedUtc TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS IX_MemoryEntries_CreatedUtc ON MemoryEntries(CreatedUtc);
                """;
            await schema.ExecuteNonQueryAsync();
            return connection;
        }
        catch { await connection.DisposeAsync(); throw; }
    }
}
