using System.IO;
using System.Text.Json;

namespace SHADOW.Desktop;

/// <summary>
/// Keeps coding-repair limits attached to a conversation across user messages and
/// application restarts. A verification interrupted by shutdown is restored fail-closed.
/// </summary>
internal sealed class CodingAgentRetryGuardStore
{
    private readonly Dictionary<string, CodingAgentRetryGuard> _guards = new(StringComparer.Ordinal);
    private readonly string _statePath;

    public CodingAgentRetryGuardStore(string? statePath = null)
    {
        _statePath = string.IsNullOrWhiteSpace(statePath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SHADOW", "coding-repair-guards.json")
            : Path.GetFullPath(statePath);
        try
        {
            if (!File.Exists(_statePath)) return;
            var saved = JsonSerializer.Deserialize<Dictionary<string, CodingAgentRetryGuardState>>(
                File.ReadAllText(_statePath));
            if (saved is null) return;

            foreach (var (conversationId, state) in saved)
            {
                if (string.IsNullOrWhiteSpace(conversationId) || state is null) continue;
                var guard = new CodingAgentRetryGuard(state);
                Attach(guard);
                _guards[conversationId] = guard;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLog.Warning("coding.repair_guard.restore_failed", ex);
        }
    }

    public CodingAgentRetryGuard GetOrCreate(string conversationId)
    {
        if (string.IsNullOrWhiteSpace(conversationId))
            throw new ArgumentException("Conversation ID is required.", nameof(conversationId));

        if (!_guards.TryGetValue(conversationId, out var guard))
        {
            guard = new CodingAgentRetryGuard();
            Attach(guard);
            _guards.Add(conversationId, guard);
            SaveSafely();
        }

        return guard;
    }

    public bool Remove(string conversationId)
    {
        if (!_guards.Remove(conversationId)) return false;
        SaveSafely();
        return true;
    }

    private void Attach(CodingAgentRetryGuard guard) =>
        guard.StateChanged = SaveSafely;

    private void SaveSafely()
    {
        string? temporaryPath = null;
        try
        {
            var directory = Path.GetDirectoryName(_statePath)!;
            Directory.CreateDirectory(directory);
            var snapshot = _guards.ToDictionary(
                pair => pair.Key, pair => pair.Value.CaptureState(), StringComparer.Ordinal);

            // Never reuse a predictable .tmp file: it may be stale, locked, or a
            // reparse point. CreateNew plus a unique name keeps each save isolated.
            temporaryPath = Path.Combine(directory,
                Path.GetFileName(_statePath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            using (var stream = new FileStream(
                       temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, snapshot);
                stream.Flush(flushToDisk: true);
            }

            // Same-directory move keeps replacement atomic on the local volume.
            File.Move(temporaryPath, _statePath, overwrite: true);
            temporaryPath = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLog.Warning("coding.repair_guard.persist_failed", ex);
        }
        finally
        {
            if (temporaryPath is not null)
            {
                try { File.Delete(temporaryPath); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AppLog.Warning("coding.repair_guard.temp_cleanup_failed", ex);
                }
            }
        }
    }
}
