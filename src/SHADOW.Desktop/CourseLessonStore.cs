using System.IO;
using Microsoft.Data.Sqlite;

namespace SHADOW.Desktop;

internal sealed record CourseLesson(long Id, string Title, string SourceUrl, string Platform,
    string Section, string Transcript, string Notes, int StartSeconds, int EndSeconds,
    DateTime CreatedUtc);

/// <summary>Stores bounded, source-attributed lesson excerpts for resumable study. It does not claim full video understanding.</summary>
internal sealed class CourseLessonStore
{
    private readonly string _directory;

    internal CourseLessonStore(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("A storage directory is required.", nameof(directory));
        _directory = Path.GetFullPath(directory);
    }

    internal CourseLessonStore() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SHADOW")) { }

    private string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = Path.Combine(_directory, "shadow.db"),
        Mode = SqliteOpenMode.ReadWriteCreate,
        Cache = SqliteCacheMode.Shared
    }.ToString();

    internal async Task<long> SaveAsync(string title, string sourceUrl, string platform, string section,
        string transcript, string notes, int startSeconds, int endSeconds)
    {
        title = Required(title, 200);
        sourceUrl = Required(sourceUrl, 2048);
        if (!Uri.TryCreate(sourceUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new ArgumentException("Lesson source must be a valid HTTPS URL.");
        platform = Required(platform, 40);
        section = Optional(section, 200);
        transcript = Required(transcript, 8000);
        notes = Optional(notes, 4000);
        if (startSeconds < 0 || endSeconds < startSeconds || endSeconds > 24 * 60 * 60)
            throw new ArgumentOutOfRangeException(nameof(startSeconds), "Provide a valid lesson time range.");

        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO CourseLessons (Title, SourceUrl, Platform, Section, Transcript, Notes, StartSeconds, EndSeconds, CreatedUtc)
            VALUES ($title, $url, $platform, $section, $transcript, $notes, $start, $end, $now);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$url", sourceUrl);
        command.Parameters.AddWithValue("$platform", platform);
        command.Parameters.AddWithValue("$section", section);
        command.Parameters.AddWithValue("$transcript", transcript);
        command.Parameters.AddWithValue("$notes", notes);
        command.Parameters.AddWithValue("$start", startSeconds);
        command.Parameters.AddWithValue("$end", endSeconds);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    internal async Task<IReadOnlyList<CourseLesson>> SearchAsync(string query = "", int limit = 20)
    {
        query = Optional(query, 200);
        limit = Math.Clamp(limit, 1, 50);
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Title, SourceUrl, Platform, Section, Transcript, Notes, StartSeconds, EndSeconds, CreatedUtc
            FROM CourseLessons
            WHERE ($query = '' OR instr(lower(Title), lower($query)) > 0
                OR instr(lower(Section), lower($query)) > 0
                OR instr(lower(Transcript), lower($query)) > 0
                OR instr(lower(Notes), lower($query)) > 0)
            ORDER BY Id DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$query", query);
        command.Parameters.AddWithValue("$limit", limit);
        var items = new List<CourseLesson>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            items.Add(new CourseLesson(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetString(6),
                reader.GetInt32(7), reader.GetInt32(8),
                DateTime.TryParse(reader.GetString(9), out var date) ? date : DateTime.UtcNow));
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
                CREATE TABLE IF NOT EXISTS CourseLessons (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Title TEXT NOT NULL, SourceUrl TEXT NOT NULL, Platform TEXT NOT NULL,
                    Section TEXT NOT NULL DEFAULT '', Transcript TEXT NOT NULL, Notes TEXT NOT NULL DEFAULT '',
                    StartSeconds INTEGER NOT NULL, EndSeconds INTEGER NOT NULL, CreatedUtc TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS IX_CourseLessons_Title ON CourseLessons(Title);
                """;
            await schema.ExecuteNonQueryAsync();
            return connection;
        }
        catch { await connection.DisposeAsync(); throw; }
    }

    private static string Required(string value, int max)
    {
        value = Optional(value, max);
        if (value.Length == 0) throw new ArgumentException("A required lesson field is empty.");
        return value;
    }

    private static string Optional(string value, int max)
    {
        value = (value ?? "").Trim();
        if (value.Length > max) throw new ArgumentException("Text exceeds the " + max + " character limit.");
        return value;
    }
}
