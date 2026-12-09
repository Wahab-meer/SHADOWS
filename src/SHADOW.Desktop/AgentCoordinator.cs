using System.Collections.Concurrent;

namespace SHADOW.Desktop;

/// <summary>
/// Lightweight, bounded coordinator for specialist profiles. It delegates only to
/// explicitly registered handlers; no agent can invoke another agent or arbitrary tool.
/// Read-only tasks may run concurrently; write-capable tasks execute exclusively.
/// </summary>
internal sealed class AgentCoordinator
{
    private const int MaxTasksPerRequest = 5;
    private const int MaxResultCharacters = 16_000;
    private const int MaxErrorCharacters = 4_000;
    private readonly IReadOnlyDictionary<string, AgentProfile> _profiles;
    private readonly IReadOnlyDictionary<string, Func<AgentTask, string?, CancellationToken, Task<AgentExecutionResult>>> _handlers;
    private readonly ConcurrentDictionary<string, AgentTask> _tasks = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly SemaphoreSlim _parallelGate;
    private readonly int _maxParallel;
    private readonly Func<AgentProfile, AgentTask, bool> _approve;
    private readonly TimeSpan _executionTimeout;
    private readonly AgentTaskStore _taskStore;

    public AgentCoordinator(
        IEnumerable<AgentProfile> profiles,
        IReadOnlyDictionary<string, Func<AgentTask, string?, CancellationToken, Task<AgentExecutionResult>>> handlers,
        Func<AgentProfile, AgentTask, bool> approve,
        int maxParallel = 2,
        TimeSpan? executionTimeout = null,
        AgentTaskStore? taskStore = null)
    {
        if (maxParallel is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(maxParallel));
        _executionTimeout = executionTimeout ?? TimeSpan.FromMinutes(2);
        if (_executionTimeout < TimeSpan.FromMilliseconds(100) || _executionTimeout > TimeSpan.FromMinutes(15))
            throw new ArgumentOutOfRangeException(nameof(executionTimeout), "Execution timeout must be between 100 ms and 15 minutes.");

        _maxParallel = maxParallel;
        _taskStore = taskStore ?? AgentTaskStore.Shared;
        _profiles = profiles.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
        _handlers = handlers ?? throw new ArgumentNullException(nameof(handlers));
        _approve = approve ?? throw new ArgumentNullException(nameof(approve));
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

    /// <summary>Tasks created by this coordinator instance.</summary>
    public IReadOnlyList<AgentTask> GetTasks() =>
        _tasks.Values.OrderByDescending(task => task.CreatedUtc).ToArray();

    /// <summary>Recent task history shared by SHADOW across coordinator instances and restarts.</summary>
    public IReadOnlyList<AgentTask> GetTaskHistory(int limit = 100) => _taskStore.ListTasks(limit);

    public Task<IReadOnlyList<AgentTask>> DelegateAsync(
        IEnumerable<(string AgentId, string Description)> requests,
        CancellationToken cancellationToken = default)
    {
        var items = requests?.Select(item => new AgentDelegationRequest(item.AgentId, item.Description)).ToArray()
            ?? throw new ArgumentNullException(nameof(requests));
        return DelegateAsync(items, cancellationToken);
    }

    public async Task<IReadOnlyList<AgentTask>> DelegateAsync(
        IEnumerable<AgentDelegationRequest> requests,
        CancellationToken cancellationToken = default)
    {
        var items = requests?.ToArray() ?? throw new ArgumentNullException(nameof(requests));
        if (items.Length is < 1 or > MaxTasksPerRequest)
            throw new ArgumentOutOfRangeException(nameof(requests), $"A delegation must contain 1 to {MaxTasksPerRequest} tasks.");

        var planned = new List<(AgentProfile Profile, AgentTask Task, string? InputJson)>();
        foreach (var item in items)
        {
            if (!_profiles.TryGetValue(item.AgentId, out var profile))
                throw new InvalidOperationException($"Agent '{item.AgentId}' is not registered.");
            if (string.IsNullOrWhiteSpace(item.Description) || item.Description.Length > 4000)
                throw new ArgumentException("Task descriptions must contain 1 to 4000 characters.", nameof(requests));
            if (item.InputJson?.Length > 32_000)
                throw new ArgumentException("Specialist task input must be 32,000 characters or fewer.", nameof(requests));
            var now = DateTimeOffset.UtcNow;
            var task = new AgentTask(Guid.NewGuid().ToString("N"), profile.Id,
                item.Description.Trim(), AgentTaskStatus.Pending, now, now);
            planned.Add((profile, task, item.InputJson));
            _tasks[task.Id] = task;
            _taskStore.SaveTask(task);
        }

        // Obtain approval before any specialist handler starts. Never leave queued tasks pending
        // if cancellation or an approval callback failure interrupts this phase.
        var approved = new List<(AgentProfile Profile, AgentTask Task, string? InputJson)>();
        try
        {
            foreach (var item in planned)
            {
                cancellationToken.ThrowIfCancellationRequested();
                bool isApproved;
                try
                {
                    isApproved = _approve(item.Profile, item.Task);
                }
                catch (Exception ex)
                {
                    SetStatus(item.Task, AgentTaskStatus.Failed,
                        error: "Approval callback failed: " + Limit(ex.Message, MaxErrorCharacters));
                    CancelPending(planned, "Not started because approval failed.");
                    throw new InvalidOperationException("Specialist approval could not be completed.", ex);
                }

                if (isApproved)
                    approved.Add(item);
                else
                    SetStatus(item.Task, AgentTaskStatus.Cancelled, error: "User approval was not granted.");
            }
        }
        catch (OperationCanceledException)
        {
            CancelPending(planned, "Request was cancelled before execution.");
            throw;
        }

        await Task.WhenAll(approved.Select(item =>
            ExecuteApprovedAsync(item.Profile, item.Task, item.InputJson, cancellationToken))).ConfigureAwait(false);
        return planned.Select(p => _tasks[p.Task.Id]).ToArray();
    }

    private async Task ExecuteApprovedAsync(
        AgentProfile profile,
        AgentTask task,
        string? inputJson,
        CancellationToken cancellationToken)
    {
        var parallelSlotsHeld = 0;
        var writeHeld = false;
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(_executionTimeout);
        var taskToken = timeoutSource.Token;

        try
        {
            if (profile.CanWrite)
            {
                await _writeGate.WaitAsync(taskToken).ConfigureAwait(false);
                writeHeld = true;
                // A writer reserves every execution slot: it cannot overlap a reader or writer.
                for (var slot = 0; slot < _maxParallel; slot++)
                {
                    await _parallelGate.WaitAsync(taskToken).ConfigureAwait(false);
                    parallelSlotsHeld++;
                }
            }
            else
            {
                await _parallelGate.WaitAsync(taskToken).ConfigureAwait(false);
                parallelSlotsHeld++;
            }

            SetStatus(task, AgentTaskStatus.Running);
            var result = await _handlers[profile.Id](task, inputJson, taskToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (timeoutSource.IsCancellationRequested)
            {
                SetStatus(task, AgentTaskStatus.Failed,
                    error: $"Task exceeded its {_executionTimeout.TotalSeconds:0.###}-second execution time limit.");
                return;
            }

            SetStatus(task, result.Success ? AgentTaskStatus.Succeeded : AgentTaskStatus.Failed,
                Limit(result.Output, MaxResultCharacters),
                result.Error is null ? null : Limit(result.Error, MaxErrorCharacters),
                result.RequiresUserAction);
        }
        catch (OperationCanceledException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                SetStatus(task, AgentTaskStatus.Cancelled, error: "Task was cancelled by the caller.");
                throw;
            }

            SetStatus(task, AgentTaskStatus.Failed,
                error: $"Task exceeded its {_executionTimeout.TotalSeconds:0.###}-second execution time limit.");
        }
        catch (Exception ex)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                SetStatus(task, AgentTaskStatus.Cancelled, error: "Task was cancelled by the caller.");
                throw new OperationCanceledException(cancellationToken);
            }

            if (timeoutSource.IsCancellationRequested)
                SetStatus(task, AgentTaskStatus.Failed,
                    error: $"Task exceeded its {_executionTimeout.TotalSeconds:0.###}-second execution time limit.");
            else
                SetStatus(task, AgentTaskStatus.Failed, error: Limit(ex.Message, MaxErrorCharacters));
        }
        finally
        {
            for (var slot = 0; slot < parallelSlotsHeld; slot++)
                _parallelGate.Release();
            if (writeHeld) _writeGate.Release();
        }
    }

    private void CancelPending(IEnumerable<(AgentProfile Profile, AgentTask Task, string? InputJson)> planned, string reason)
    {
        foreach (var item in planned)
        {
            if (_tasks.TryGetValue(item.Task.Id, out var current) && current.Status == AgentTaskStatus.Pending)
                SetStatus(item.Task, AgentTaskStatus.Cancelled, error: reason);
        }
    }

    private static string Limit(string? value, int maximum)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Length <= maximum ? value : value[..maximum] + "… [truncated]";
    }

    private void SetStatus(
        AgentTask task,
        AgentTaskStatus status,
        string? result = null,
        string? error = null,
        bool requiresUserAction = false)
    {
        var updated = task with
        {
            Status = status,
            UpdatedUtc = DateTimeOffset.UtcNow,
            Result = result,
            Error = error,
            RequiresUserAction = requiresUserAction
        };
        _tasks[task.Id] = updated;
        _taskStore.SaveTask(updated);
    }
}
