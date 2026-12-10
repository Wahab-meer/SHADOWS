using System.IO;

namespace SHADOW.Desktop;

internal static class AppLog
{
    private static readonly object Sync = new();
    private static readonly string LogDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SHADOW",
        "Logs");
    private const long MaxFileBytes = 1_000_000;
    private const int BackupCount = 3;

    public static string GetLogDirectoryPath() => LogDirectory;

    public static void Info(string eventName, string details = "") => Write("INFO", eventName, details, null);
    public static void Warning(string eventName, Exception? exception = null) => Write("WARN", eventName, "", exception);
    public static void Error(string eventName, Exception exception) => Write("ERROR", eventName, "", exception);

    private static void Write(string level, string eventName, string details, Exception? exception)
    {
        var safeEvent = Clean(eventName);
        var safeDetails = Clean(details);
        var exceptionType = exception?.GetType().FullName ?? "";
        var exceptionCode = exception is null ? "" : $"0x{exception.HResult:X8}";
        // Stack traces identify the failing code path without writing exception messages,
        // which can contain user input, request data, or provider details.
        var stackTrace = exception is null ? "" : Clean(exception.StackTrace ?? "stack trace unavailable");
        var line = $"{DateTimeOffset.Now:O}\t{level}\t{safeEvent}\t{safeDetails}\t{exceptionType}\t{exceptionCode}\t{stackTrace}{Environment.NewLine}";

        lock (Sync)
        {
            try
            {
                Directory.CreateDirectory(LogDirectory);
                var path = Path.Combine(LogDirectory, $"shadow-{DateTime.Now:yyyyMMdd}.log");
                RotateIfNeeded(path);
                File.AppendAllText(path, line);
            }
            catch
            {
                // Logging must never crash or block the assistant.
            }
        }
    }

    private static void RotateIfNeeded(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length < MaxFileBytes)
            return;

        var oldest = path + "." + BackupCount;
        if (File.Exists(oldest))
            File.Delete(oldest);

        for (var index = BackupCount - 1; index >= 1; index--)
        {
            var source = path + "." + index;
            if (File.Exists(source))
                File.Move(source, path + "." + (index + 1), overwrite: true);
        }

        File.Move(path, path + ".1", overwrite: true);
    }

    private static string Clean(string value) =>
        value.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
}
