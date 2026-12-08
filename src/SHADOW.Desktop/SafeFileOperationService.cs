using System.IO;
using System.Text.Json;

namespace SHADOW.Desktop;

internal sealed record QuarantinedFile(string OriginalPath, string QuarantinedPath, DateTimeOffset MovedAtUtc = default);

internal static class SafeFileOperationService
{
    internal const string QuarantineFolderName = ".shadow-recycle-bin";
    private const string HistoryFileName = "history.json";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static QuarantinedFile MoveToQuarantine(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        var parent = Path.GetDirectoryName(fullPath)
            ?? throw new ArgumentException("A file path with a parent folder is required.", nameof(filePath));

        if (string.Equals(Path.GetFileName(parent), QuarantineFolderName, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A quarantined file cannot be quarantined again.", nameof(filePath));

        var info = new FileInfo(fullPath);
        if (!info.Exists)
            throw new FileNotFoundException("The selected file no longer exists.", fullPath);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("Links and reparse-point files are not changed.");

        var quarantineFolder = Path.Combine(parent, QuarantineFolderName);
        Directory.CreateDirectory(quarantineFolder);
        var quarantinedPath = Path.Combine(quarantineFolder, Guid.NewGuid().ToString("N") + "_" + Path.GetFileName(fullPath));
        var item = new QuarantinedFile(fullPath, quarantinedPath, DateTimeOffset.UtcNow);

        File.Move(fullPath, quarantinedPath);
        try
        {
            SaveHistory(quarantineFolder, LoadHistory(quarantineFolder).Append(item));
        }
        catch
        {
            // Keep the operation atomic from the user's perspective if history cannot be saved.
            if (!File.Exists(fullPath) && File.Exists(quarantinedPath))
                File.Move(quarantinedPath, fullPath);
            throw;
        }

        return item;
    }

    public static IReadOnlyList<QuarantinedFile> ListQuarantinedFiles(string originalFolder)
    {
        var folder = Path.Combine(Path.GetFullPath(originalFolder), QuarantineFolderName);
        return LoadHistory(folder)
            .Where(item => File.Exists(item.QuarantinedPath))
            .OrderByDescending(item => item.MovedAtUtc)
            .ToArray();
    }

    public static IReadOnlyList<QuarantinedFile> ListQuarantinedFilesRecursive(string rootFolder)
    {
        var root = Path.GetFullPath(rootFolder);
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException("The selected recovery root does not exist.");

        var found = new List<QuarantinedFile>();
        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            var current = pending.Pop();
            var currentInfo = new DirectoryInfo(current);
            if ((currentInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                continue;

            var binFolder = Path.Combine(current, QuarantineFolderName);
            if (Directory.Exists(binFolder))
                found.AddRange(LoadHistory(binFolder).Where(item => File.Exists(item.QuarantinedPath)));

            foreach (var child in Directory.EnumerateDirectories(current))
            {
                if (string.Equals(Path.GetFileName(child), QuarantineFolderName, StringComparison.OrdinalIgnoreCase))
                    continue;
                var childInfo = new DirectoryInfo(child);
                if ((childInfo.Attributes & FileAttributes.ReparsePoint) == 0)
                    pending.Push(child);
            }
        }

        return found.OrderByDescending(item => item.MovedAtUtc).ToArray();
    }

    public static void Restore(QuarantinedFile item)
    {
        var originalPath = Path.GetFullPath(item.OriginalPath);
        var quarantinedPath = Path.GetFullPath(item.QuarantinedPath);
        var expectedQuarantineFolder = Path.Combine(Path.GetDirectoryName(originalPath)!, QuarantineFolderName);

        if (!string.Equals(Path.GetDirectoryName(quarantinedPath), expectedQuarantineFolder, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("The restore path is outside the expected SHADOW recycle folder.");
        if (!File.Exists(quarantinedPath))
            throw new FileNotFoundException("The quarantined file is no longer available.", quarantinedPath);
        if (File.Exists(originalPath) || Directory.Exists(originalPath))
            throw new IOException("The original path is already occupied. The file was not overwritten.");

        var info = new FileInfo(quarantinedPath);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("Links and reparse-point files are not restored.");

        File.Move(quarantinedPath, originalPath);
        var folder = Path.GetDirectoryName(quarantinedPath)!;
        SaveHistory(folder, LoadHistory(folder).Where(entry =>
            !string.Equals(Path.GetFullPath(entry.QuarantinedPath), quarantinedPath, StringComparison.OrdinalIgnoreCase)));
    }

    private static List<QuarantinedFile> LoadHistory(string folder)
    {
        var path = Path.Combine(folder, HistoryFileName);
        if (!File.Exists(path)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<QuarantinedFile>>(File.ReadAllText(path)) ?? [];
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("SHADOW quarantine history is damaged. The quarantined files were left untouched.", ex);
        }
    }

    private static void SaveHistory(string folder, IEnumerable<QuarantinedFile> items)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, HistoryFileName);
        var temporaryPath = path + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(items.ToArray(), JsonOptions));
        File.Move(temporaryPath, path, overwrite: true);
    }
}
