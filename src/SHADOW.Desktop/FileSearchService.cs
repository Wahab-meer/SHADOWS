using System.IO;

namespace SHADOW.Desktop;

internal sealed record FileSearchResult(string Name, string FullPath, string Folder, long SizeBytes, DateTime LastModified);

internal sealed class FileSearchService
{
    public Task<IReadOnlyList<FileSearchResult>> SearchAsync(
        string rootFolder,
        string nameFilter,
        string contentFilter,
        CancellationToken cancellationToken,
        int maximumResults = 500)
    {
        return Task.Run<IReadOnlyList<FileSearchResult>>(() =>
        {
            var results = new List<FileSearchResult>();
            var folders = new Stack<string>();
            var textExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".txt", ".md", ".json", ".xml", ".csv", ".log", ".cs", ".py",
                ".html", ".htm", ".css", ".js", ".yml", ".yaml", ".ini", ".config"
            };
            folders.Push(rootFolder);

            while (folders.Count > 0 && results.Count < maximumResults)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var currentFolder = folders.Pop();

                try
                {
                    foreach (var filePath in Directory.EnumerateFiles(currentFolder))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!string.IsNullOrWhiteSpace(nameFilter) &&
                            !Path.GetFileName(filePath).Contains(nameFilter, StringComparison.OrdinalIgnoreCase))
                            continue;

                        try
                        {
                            var info = new FileInfo(filePath);
                            if (!string.IsNullOrWhiteSpace(contentFilter))
                            {
                                if (info.Length > 1_000_000 || !textExtensions.Contains(info.Extension))
                                    continue;

                                var fileText = File.ReadAllText(filePath);
                                if (!fileText.Contains(contentFilter, StringComparison.OrdinalIgnoreCase))
                                    continue;
                            }

                            results.Add(new FileSearchResult(
                                info.Name,
                                info.FullName,
                                info.DirectoryName ?? currentFolder,
                                info.Length,
                                info.LastWriteTime));

                            if (results.Count >= maximumResults)
                                break;
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            // Skip files that disappear or become inaccessible during the search.
                        }
                    }

                    if (results.Count >= maximumResults)
                        break;

                    foreach (var childFolder in Directory.EnumerateDirectories(currentFolder))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            var attributes = File.GetAttributes(childFolder);
                            if ((attributes & FileAttributes.ReparsePoint) == 0)
                                folders.Push(childFolder);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            // Skip inaccessible folders and links.
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    // Continue with other folders when a folder cannot be enumerated.
                }
            }

            return results.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }, cancellationToken);
    }
}
