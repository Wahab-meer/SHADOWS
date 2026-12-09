using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace SHADOW.Desktop;

internal sealed record VideoClipEditPlan(ProcessStartInfo StartInfo, string InputPath, string OutputPath);

internal static class VideoClipEditor
{
    private const long MaximumInputBytes = 2L * 1024 * 1024 * 1024;
    private const long MaximumOutputBytes = 1024L * 1024 * 1024;
    private const double MaximumDurationSeconds = 300;
    private const int MaximumProcessOutputCharacters = 12000;
    private static readonly HashSet<string> SupportedInputExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".mkv", ".webm", ".avi"
    };

    public static VideoClipEditPlan CreatePlan(
        string workspace,
        string inputRelativePath,
        string outputRelativePath,
        double startSeconds,
        double durationSeconds,
        string ffmpegExecutable)
    {
        var root = AgentWorkspaceService.ResolveRoot(workspace);
        if (!double.IsFinite(startSeconds) || startSeconds < 0 || startSeconds > 24 * 60 * 60)
            throw new ArgumentException("Clip start time must be between zero and 24 hours.", nameof(startSeconds));
        if (!double.IsFinite(durationSeconds) || durationSeconds <= 0 || durationSeconds > MaximumDurationSeconds)
            throw new ArgumentException("Clip duration must be greater than zero and no longer than five minutes.", nameof(durationSeconds));
        if (startSeconds > 24 * 60 * 60 - durationSeconds)
            throw new ArgumentException("The requested clip exceeds the 24-hour source limit.", nameof(durationSeconds));
        if (string.IsNullOrWhiteSpace(ffmpegExecutable) || !Path.IsPathFullyQualified(ffmpegExecutable))
            throw new ArgumentException("A resolved absolute FFmpeg executable path is required.", nameof(ffmpegExecutable));

        var inputPath = ResolveWorkspaceFile(root, inputRelativePath, mustExist: true);
        var outputPath = ResolveWorkspaceFile(root, outputRelativePath, mustExist: false);
        if (!SupportedInputExtensions.Contains(Path.GetExtension(inputPath)))
            throw new ArgumentException("Choose an MP4, MOV, MKV, WebM, or AVI input video.", nameof(inputRelativePath));
        if (!Path.GetExtension(outputPath).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Video clips are exported as MP4 files.", nameof(outputRelativePath));
        if (string.Equals(inputPath, outputPath, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The output path must be different from the source video.", nameof(outputRelativePath));

        var inputInfo = new FileInfo(inputPath);
        if (inputInfo.Length == 0 || inputInfo.Length > MaximumInputBytes)
            throw new ArgumentException("Input video must be non-empty and no larger than 2 GB.", nameof(inputRelativePath));
        if (File.Exists(outputPath) || Directory.Exists(outputPath))
            throw new IOException("The output already exists; overwrite is disabled.");

        var startInfo = new ProcessStartInfo(ffmpegExecutable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = root
        };
        foreach (var argument in new[]
        {
            "-nostdin", "-hide_banner", "-loglevel", "error",
            "-protocol_whitelist", "file,crypto,data,pipe,subfile",
            "-ss", startSeconds.ToString("0.###", CultureInfo.InvariantCulture),
            "-i", inputPath,
            "-t", durationSeconds.ToString("0.###", CultureInfo.InvariantCulture),
            "-map", "0:v:0", "-map", "0:a?",
            "-c:v", "libx264", "-preset", "ultrafast", "-crf", "23",
            "-c:a", "aac", "-movflags", "+faststart", "-map_metadata", "-1",
            "-n", "-f", "mp4", outputPath
        })
        {
            startInfo.ArgumentList.Add(argument);
        }

        return new VideoClipEditPlan(startInfo, inputPath, outputPath);
    }

    public static async Task<string> RunAsync(
        string ffmpegExecutable,
        string workspace,
        string inputRelativePath,
        string outputRelativePath,
        double startSeconds,
        double durationSeconds,
        CancellationToken cancellationToken)
    {
        var plan = CreatePlan(workspace, inputRelativePath, outputRelativePath,
            startSeconds, durationSeconds, ffmpegExecutable);
        var outputDirectory = Path.GetDirectoryName(plan.OutputPath)!;
        var temporaryDirectory = Path.Combine(outputDirectory, ".shadow-video-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporaryDirectory);
        EnsureNoReparseComponents(AgentWorkspaceService.ResolveRoot(workspace), temporaryDirectory);
        var temporaryOutput = Path.Combine(temporaryDirectory, "render.mp4");
        plan.StartInfo.ArgumentList[^1] = temporaryOutput;

        try
        {
            using var process = new Process { StartInfo = plan.StartInfo };
            if (!process.Start())
                throw new InvalidOperationException("FFmpeg could not be started.");

            var standardOutputTask = ReadBoundedAsync(process.StandardOutput);
            var standardErrorTask = ReadBoundedAsync(process.StandardError);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(10));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                await Task.WhenAll(standardOutputTask, standardErrorTask);
                if (cancellationToken.IsCancellationRequested) throw;
                throw new TimeoutException("FFmpeg exceeded the ten-minute export limit and was stopped.");
            }

            var standardOutput = await standardOutputTask;
            var standardError = await standardErrorTask;
            if (process.ExitCode != 0)
                throw new InvalidOperationException("FFmpeg failed with exit code " + process.ExitCode + ". " +
                    Limit(standardError.Length > 0 ? standardError : standardOutput, 1600));

            VerifyMp4(temporaryOutput);
            File.Move(temporaryOutput, plan.OutputPath, overwrite: false);
            VerifyMp4(plan.OutputPath);
            return "Exported and verified MP4 clip: " + plan.OutputPath + Environment.NewLine +
                   "Duration: " + durationSeconds.ToString("0.###", CultureInfo.InvariantCulture) + " seconds.";
        }
        finally
        {
            if (File.Exists(temporaryOutput)) File.Delete(temporaryOutput);
            if (Directory.Exists(temporaryDirectory)) Directory.Delete(temporaryDirectory, recursive: false);
        }
    }

    public static void VerifyMp4(string path)
    {
        if (!File.Exists(path))
            throw new IOException("FFmpeg reported success but did not create an output file.");
        var info = new FileInfo(path);
        if (info.Length < 12 || info.Length > MaximumOutputBytes)
            throw new IOException("The MP4 export is empty, incomplete, or exceeds the 1 GB output limit.");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Span<byte> header = stackalloc byte[12];
        stream.ReadExactly(header);
        if (Encoding.ASCII.GetString(header[4..8]) != "ftyp")
            throw new IOException("The exported file does not have a valid MP4 container header.");
    }

    private static string ResolveWorkspaceFile(string root, string relativePath, bool mustExist)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathFullyQualified(relativePath))
            throw new ArgumentException("Video paths must be relative to the selected workspace.");
        var fullPath = Path.GetFullPath(Path.Combine(root, relativePath));
        var relative = Path.GetRelativePath(root, fullPath);
        if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            Path.IsPathRooted(relative))
            throw new ArgumentException("Video paths must stay inside the selected workspace.");
        var parent = Path.GetDirectoryName(fullPath) ?? root;
        if (!Directory.Exists(parent))
            throw new ArgumentException("The video input and output folders must already exist inside the workspace.");
        EnsureNoReparseComponents(root, parent);
        if (mustExist)
        {
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("The selected source video was not found inside the workspace.", fullPath);
            EnsureNoReparseComponents(root, fullPath);
        }
        return fullPath;
    }

    private static void EnsureNoReparseComponents(string root, string path)
    {
        var current = root;
        var relative = Path.GetRelativePath(root, path);
        foreach (var part in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            current = Path.Combine(current, part);
            if (!File.Exists(current) && !Directory.Exists(current)) continue;
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new ArgumentException("Video operations cannot follow symbolic links or junctions.");
        }
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader)
    {
        var result = new StringBuilder();
        var buffer = new char[4096];
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory());
            if (read == 0) break;
            var remaining = MaximumProcessOutputCharacters - result.Length;
            if (remaining > 0) result.Append(buffer, 0, Math.Min(read, remaining));
        }
        return result.ToString();
    }

    private static string Limit(string value, int max) => value.Length <= max ? value : value[..max] + "â€¦";
}

