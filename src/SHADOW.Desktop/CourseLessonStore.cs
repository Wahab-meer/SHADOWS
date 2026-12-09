using System.IO;
using Microsoft.Data.Sqlite;

namespace SHADOW.Desktop;

internal sealed record CourseLesson(long Id, string Title, string SourceUrl, string Platform,
    string Section, string Transcript, string Notes, int StartSeconds, int EndSeconds,
    DateTime CreatedUtc);

internal sealed record CourseStudy(long Id, string Title, string SourceUrl, string Platform,
    int LastCompletedSeconds, string Status, string Notes, DateTime UpdatedUtc);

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

    internal async Task<CourseStudy> StartOrResumeAsync(string title, string sourceUrl, string platform)
    {
        title = Required(title, 200);
        sourceUrl = Required(sourceUrl, 2048);
        if (!Uri.TryCreate(sourceUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new ArgumentException("Course source must be a valid HTTPS URL.");
        platform = Required(platform, 40);
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO CourseStudies (Title, SourceUrl, Platform, LastCompletedSeconds, Status, Notes, UpdatedUtc)
            VALUES ($title, $url, $platform, 0, 'active', '', $now)
            ON CONFLICT(SourceUrl) DO UPDATE SET Title=excluded.Title, Platform=excluded.Platform,
                Status=CASE WHEN CourseStudies.Status='completed' THEN 'completed' ELSE 'active' END,
                UpdatedUtc=excluded.UpdatedUtc;
            SELECT Id, Title, SourceUrl, Platform, LastCompletedSeconds, Status, Notes, UpdatedUtc
            FROM CourseStudies WHERE SourceUrl=$url;
            """;
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$url", sourceUrl);
        command.Parameters.AddWithValue("$platform", platform);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) throw new InvalidOperationException("Course progress could not be loaded.");
        return ReadStudy(reader);
    }

    internal async Task<CourseStudy> UpdateProgressAsync(long id, int completedSeconds, string status, string notes)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
        if (completedSeconds < 0 || completedSeconds > 24 * 60 * 60)
            throw new ArgumentOutOfRangeException(nameof(completedSeconds));
        status = Required(status, 20).ToLowerInvariant();
        if (status is not ("active" or "paused" or "completed"))
            throw new ArgumentException("Status must be active, paused, or completed.");
        notes = Optional(notes, 1000);
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE CourseStudies SET LastCompletedSeconds=MAX(LastCompletedSeconds, $seconds),
                Status=$status, Notes=$notes, UpdatedUtc=$now WHERE Id=$id;
            SELECT Id, Title, SourceUrl, Platform, LastCompletedSeconds, Status, Notes, UpdatedUtc
            FROM CourseStudies WHERE Id=$id;
            """;
        command.Parameters.AddWithValue("$seconds", completedSeconds);
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$notes", notes);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) throw new ArgumentException("Course ID was not found.");
        return ReadStudy(reader);
    }

    internal async Task<IReadOnlyList<CourseStudy>> SearchStudiesAsync(string query = "", int limit = 20)
    {
        query = Optional(query, 200);
        limit = Math.Clamp(limit, 1, 50);
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Title, SourceUrl, Platform, LastCompletedSeconds, Status, Notes, UpdatedUtc
            FROM CourseStudies
            WHERE ($query='' OR instr(lower(Title),lower($query))>0 OR instr(lower(Notes),lower($query))>0)
            ORDER BY UpdatedUtc DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$query", query);
        command.Parameters.AddWithValue("$limit", limit);
        var items = new List<CourseStudy>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) items.Add(ReadStudy(reader));
        return items;
    }

    private static CourseStudy ReadStudy(SqliteDataReader reader) =>
        new(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
            reader.GetInt32(4), reader.GetString(5), reader.GetString(6),
            DateTime.TryParse(reader.GetString(7), out var date) ? date : DateTime.UtcNow);

    internal async Task<CourseLesson?> GetByIdAsync(long id)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Title, SourceUrl, Platform, Section, Transcript, Notes, StartSeconds, EndSeconds, CreatedUtc
            FROM CourseLessons WHERE Id=$id LIMIT 1;
            """;
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;
        return new CourseLesson(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
            reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetString(6),
            reader.GetInt32(7), reader.GetInt32(8),
            DateTime.TryParse(reader.GetString(9), out var date) ? date : DateTime.UtcNow);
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
                CREATE TABLE IF NOT EXISTS CourseStudies (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT, Title TEXT NOT NULL, SourceUrl TEXT NOT NULL UNIQUE,
                    Platform TEXT NOT NULL, LastCompletedSeconds INTEGER NOT NULL DEFAULT 0,
                    Status TEXT NOT NULL DEFAULT 'active', Notes TEXT NOT NULL DEFAULT '', UpdatedUtc TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS IX_CourseStudies_UpdatedUtc ON CourseStudies(UpdatedUtc);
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
