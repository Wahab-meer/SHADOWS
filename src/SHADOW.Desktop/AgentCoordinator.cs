using System.Collections.Concurrent;

namespace SHADOW.Desktop;

/// <summary>
/// Lightweight, bounded coordinator for specialist profiles. It delegates only to
/// explicitly registered handlers; no agent can invoke another agent or arbitrary tool.
/// </summary>
internal sealed class AgentCoordinator
{
    private const int MaxTasksPerRequest = 5;
    private readonly IReadOnlyDictionary<string, AgentProfile> _profiles;
    private readonly IReadOnlyDictionary<string, Func<string, CancellationToken, Task<AgentExecutionResult>>> _handlers;
    private readonly ConcurrentDictionary<string, AgentTask> _tasks = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly SemaphoreSlim _parallelGate;
    private readonly Func<AgentProfile, AgentTask, bool> _approve;
    private readonly int _maxParallel;

    public AgentCoordinator(
        IEnumerable<AgentProfile> profiles,
        IReadOnlyDictionary<string, Func<string, CancellationToken, Task<AgentExecutionResult>>> handlers,
        Func<AgentProfile, AgentTask, bool> approve,
        int maxParallel = 2)
    {
        if (maxParallel is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(maxParallel));
        _profiles = profiles.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
        _handlers = handlers ?? throw new ArgumentNullException(nameof(handlers));
        _approve = approve ?? throw new ArgumentNullException(nameof(approve));
        _maxParallel = maxParallel;
        _parallelGate = new SemaphoreSlim(maxParallel, maxParallel);
        foreach (var profile in _profiles.Values)
        {
            if (string.IsNullOrWhiteSpace(profile.Id) || string.IsNullOrWhiteSpace(profile.DisplayName))
                throw new ArgumentException("Agent profiles require an ID and display name.", nameof(profiles));
            if (!_handlers.ContainsKey(profile.Id))
                throw new ArgumentException($"No approved execution handler is registered for agent '{profile.Id}'.", nameof(handlers));
        }
    }

    public IReadOnlyList<AgentProfile> GetProfiles() => _profiles.Values.OrderBy(p => p.DisplayName).ToArray();
    public IReadOnlyList<AgentTask> GetTasks() => _tasks.Values.OrderByDescending(t => t.CreatedUtc).ToArray();

    public async Task<IReadOnlyList<AgentTask>> DelegateAsync(
        IEnumerable<(string AgentId, string Description)> requests,
        CancellationToken cancellationToken = default)
    {
        var items = requests?.ToArray() ?? throw new ArgumentNullException(nameof(requests));
        if (items.Length is < 1 or > MaxTasksPerRequest)
            throw new ArgumentOutOfRangeException(nameof(requests), $"A delegation must contain 1 to {MaxTasksPerRequest} tasks.");

        var planned = new List<(AgentProfile Profile, AgentTask Task)>();
        foreach (var item in items)
        {
            if (!_profiles.TryGetValue(item.AgentId, out var profile))
                throw new InvalidOperationException($"Agent '{item.AgentId}' is not registered.");
            if (string.IsNullOrWhiteSpace(item.Description) || item.Description.Length > 4000)
                throw new ArgumentException("Task descriptions must contain 1 to 4000 characters.", nameof(requests));
            var now = DateTimeOffset.UtcNow;
            var task = new AgentTask(Guid.NewGuid().ToString("N"), profile.Id,
                item.Description.Trim(), AgentTaskStatus.Pending, now, now);
            planned.Add((profile, task));
            _tasks[task.Id] = task;
        }

        foreach (var item in planned)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_approve(item.Profile, item.Task))
            {
                SetStatus(item.Task, AgentTaskStatus.Cancelled, error: "User approval was not granted.");
                continue;
            }
            var parallelHeld = false;
            var writeHeld = false;
            try
            {
                await _parallelGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                parallelHeld = true;
                if (item.Profile.CanWrite)
                {
                    await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                    writeHeld = true;
                }
                SetStatus(item.Task, AgentTaskStatus.Running);
                var result = await _handlers[item.Profile.Id](item.Task.Description, cancellationToken).ConfigureAwait(false);
                SetStatus(item.Task, result.Success ? AgentTaskStatus.Succeeded : AgentTaskStatus.Failed,
                    result.Output, result.Error);
            }
            catch (OperationCanceledException)
            {
                SetStatus(item.Task, AgentTaskStatus.Cancelled, error: "Task was cancelled.");
                throw;
            }
            catch (Exception ex)
            {
                SetStatus(item.Task, AgentTaskStatus.Failed, error: ex.Message);
            }
            finally
            {
                if (writeHeld) _writeGate.Release();
                if (parallelHeld) _parallelGate.Release();
            }
        }
        return planned.Select(p => _tasks[p.Task.Id]).ToArray();
    }

    private void SetStatus(AgentTask task, AgentTaskStatus status, string? result = null, string? error = null)
    {
        _tasks[task.Id] = task with
        {
            Status = status,
            UpdatedUtc = DateTimeOffset.UtcNow,
            Result = result,
            Error = error
        };
    }
}
