using System.IO;

namespace SHADOW.Desktop;

internal sealed record QuarantinedFile(string OriginalPath, string QuarantinedPath);

internal static class SafeFileOperationService
{
    internal const string QuarantineFolderName = ".shadow-recycle-bin";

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

        var quarantinedPath = Path.Combine(
            quarantineFolder,
            Guid.NewGuid().ToString("N") + "_" + Path.GetFileName(fullPath));

        File.Move(fullPath, quarantinedPath);
        return new QuarantinedFile(fullPath, quarantinedPath);
    }

    public static void Restore(QuarantinedFile item)
    {
        var originalPath = Path.GetFullPath(item.OriginalPath);
        var quarantinedPath = Path.GetFullPath(item.QuarantinedPath);
        var expectedQuarantineFolder = Path.Combine(
            Path.GetDirectoryName(originalPath)!,
            QuarantineFolderName);

        if (!string.Equals(
                Path.GetDirectoryName(quarantinedPath),
                expectedQuarantineFolder,
                StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("The restore path is outside the expected SHADOW recycle folder.");

        if (!File.Exists(quarantinedPath))
            throw new FileNotFoundException("The quarantined file is no longer available.", quarantinedPath);
        if (File.Exists(originalPath) || Directory.Exists(originalPath))
            throw new IOException("The original path is already occupied. The file was not overwritten.");

        var info = new FileInfo(quarantinedPath);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("Links and reparse-point files are not restored.");

        File.Move(quarantinedPath, originalPath);
    }
}
