using System.Net;
using System.Text.RegularExpressions;

namespace SHADOW.Desktop;

internal sealed record TranscriptChunk(string Section, string Text, int StartSeconds, int EndSeconds);

/// <summary>Parses user-provided SRT/WebVTT captions into bounded, time-attributed lesson chunks.</summary>
internal static class TranscriptImportService
{
    private sealed record Cue(int Start, int End, string Text);
    private static readonly Regex TimestampLine = new(
        @"(?<start>(?:\d{2}:)?\d{2}:\d{2}[.,]\d{3})\s*-->\s*(?<end>(?:\d{2}:)?\d{2}:\d{2}[.,]\d{3})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Markup = new(@"<[^>]*>", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static IReadOnlyList<TranscriptChunk> Parse(string content, int maxCharactersPerChunk = 6000, int maxCuesPerChunk = 12)
    {
        if (string.IsNullOrWhiteSpace(content)) throw new ArgumentException("Caption file is empty.", nameof(content));
        if (content.Length > 2_000_000) throw new ArgumentException("Caption file exceeds the 2 MB import limit.", nameof(content));
        if (maxCharactersPerChunk is < 500 or > 8000) throw new ArgumentOutOfRangeException(nameof(maxCharactersPerChunk));
        if (maxCuesPerChunk is < 1 or > 30) throw new ArgumentOutOfRangeException(nameof(maxCuesPerChunk));

        var lines = content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var cues = new List<Cue>();
        int? start = null, end = null;
        var text = new List<string>();

        void Flush()
        {
            if (start is null || end is null) { text.Clear(); return; }
            var cleaned = Clean(string.Join(" ", text));
            if (cleaned.Length > 0) cues.Add(new Cue(start.Value, end.Value, cleaned));
            start = end = null;
            text.Clear();
        }

        foreach (var raw in lines)
        {
            var line = raw.Trim().TrimStart('\uFEFF');
            var match = TimestampLine.Match(line);
            if (match.Success)
            {
                Flush();
                start = ParseTimestamp(match.Groups["start"].Value);
                end = ParseTimestamp(match.Groups["end"].Value);
                if (end < start) { start = end = null; }
                continue;
            }
            if (start is null || line.Length == 0 || line.Equals("WEBVTT", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("NOTE", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("STYLE", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("REGION", StringComparison.OrdinalIgnoreCase) ||
                Regex.IsMatch(line, @"^\d+$"))
                continue;
            text.Add(line);
        }
        Flush();

        if (cues.Count == 0) throw new FormatException("No valid SRT/WebVTT caption cues were found.");
        var chunks = new List<TranscriptChunk>();
        var batch = new List<Cue>();
        int chars = 0;
        void Emit()
        {
            if (batch.Count == 0) return;
            var body = string.Join(" ", batch.Select(x => x.Text));
            var first = batch[0].Start;
            var last = batch[^1].End;
            chunks.Add(new TranscriptChunk($"Captions {Format(first)}–{Format(last)}", body, first, last));
            batch.Clear();
            chars = 0;
        }

        foreach (var cue in cues)
        {
            if (batch.Count > 0 && (chars + cue.Text.Length + 1 > maxCharactersPerChunk || batch.Count >= maxCuesPerChunk))
                Emit();
            batch.Add(cue);
            chars += cue.Text.Length + 1;
        }
        Emit();
        return chunks;
    }

    private static int ParseTimestamp(string value)
    {
        var normalized = value.Replace(',', '.');
        var parts = normalized.Split(':');
        int minutes;
        double seconds;
        if (parts.Length == 3)
        {
            minutes = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
            seconds = double.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture);
            if (minutes >= 60 || seconds >= 60)
                throw new FormatException("Caption minutes and seconds must be below 60 when an hour field is present.");
            seconds += int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture) * 3600d + minutes * 60d;
        }
        else if (parts.Length == 2)
        {
            minutes = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
            seconds = double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
            if (seconds >= 60)
                throw new FormatException("Caption seconds must be below 60.");
            seconds += minutes * 60d;
        }
        else throw new FormatException("Unsupported caption timestamp.");

        if (seconds < 0 || seconds > 86400)
            throw new FormatException("Caption timestamp exceeds 24 hours.");
        return (int)Math.Floor(seconds);
    }

    private static string Clean(string value)
    {
        value = Markup.Replace(value, " ");
        value = WebUtility.HtmlDecode(value);
        return Regex.Replace(value, @"\s+", " ").Trim();
    }

    private static string Format(int seconds) => $"{seconds / 3600:00}:{seconds % 3600 / 60:00}:{seconds % 60:00}";
}