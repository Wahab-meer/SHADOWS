using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SHADOW.Desktop;

/// <summary>
/// Lightweight, bounded coordinator for specialist profiles. It delegates only to
/// explicitly registered handlers; no agent can invoke another agent or arbitrary tool.
/// Dependency-ready read-only tasks may run concurrently; write-capable tasks execute exclusively.
/// </summary>
internal sealed class AgentCoordinator
{
    internal static event EventHandler<AgentTaskProgressEventArgs>? TaskProgressChanged;

    internal static void ReportProgress(AgentTask task, string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        var safeMessage = message.Length <= 120 ? message : message[..120];
        try { TaskProgressChanged?.Invoke(null, new AgentTaskProgressEventArgs(task.Id, safeMessage)); }
        catch (Exception ex) { AppLog.Error("agent_tasks.progress_notification.failed", ex); }
    }

    private const int MaxTasksPerRequest = 5;
    private const long LowMemoryParallelismThresholdBytes = 6L * 1024 * 1024 * 1024;

    /// <summary>Use one concurrent read-only specialist on memory-constrained PCs.</summary>
    internal static int GetRecommendedParallelism(long totalAvailableMemoryBytes) =>
        totalAvailableMemoryBytes <= LowMemoryParallelismThresholdBytes ? 1 : 2;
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
    private static readonly ConcurrentDictionary<string, ActiveReadOnlyCancellation> ActiveReadOnlyTasks =
        new(StringComparer.OrdinalIgnoreCase);

    public static bool TryCancelReadOnlyTask(string taskId)
    {
        if (string.IsNullOrWhiteSpace(taskId) ||
            !ActiveReadOnlyTasks.TryGetValue(taskId, out var cancellation))
            return false;
        return cancellation.TryCancel();
    }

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

        var keys = items.Select((item, index) =>
            string.IsNullOrWhiteSpace(item.TaskKey) ? $"task-{index + 1}" : item.TaskKey.Trim()).ToArray();
        var keySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (keys.Any(key => !IsValidTaskKey(key) || !keySet.Add(key)))
            throw new ArgumentException("Task IDs must be unique and contain only letters, numbers, dots, underscores, or hyphens (1–40 characters).", nameof(requests));

        var dependencies = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < items.Length; index++)
        {
            var requestedDependencies = items[index].DependsOn?.ToArray() ?? Array.Empty<string>();
            if (requestedDependencies.Length > 4 ||
                requestedDependencies.Any(dependency => !IsValidTaskKey(dependency)) ||
                requestedDependencies.Distinct(StringComparer.OrdinalIgnoreCase).Count() != requestedDependencies.Length)
                throw new ArgumentException("Each task may have up to four unique, non-empty dependencies.", nameof(requests));
            if (requestedDependencies.Any(dependency =>
                    !keySet.Contains(dependency) || dependency.Equals(keys[index], StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException($"Task '{keys[index]}' references an unknown or self dependency.", nameof(requests));
            dependencies[keys[index]] = requestedDependencies;
        }
        ValidateAcyclic(keys, dependencies);

        // Result handoffs are explicit, bounded, and may read only a direct prerequisite.
        // Destination fields must already exist as strings in the target tool arguments.
        var resultInputs = new Dictionary<string, AgentResultInput[]>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < items.Length; index++)
        {
            var mappings = items[index].ResultInputs?.ToArray() ?? Array.Empty<AgentResultInput>();
            if (mappings.Length > 4)
                throw new ArgumentException("Each task may receive at most four prerequisite result fields.", nameof(requests));
            var destinations = new HashSet<string>(StringComparer.Ordinal);
            foreach (var mapping in mappings)
            {
                if (mapping is null ||
                    !dependencies[keys[index]].Contains(mapping.FromTask, StringComparer.OrdinalIgnoreCase) ||
                    string.IsNullOrWhiteSpace(mapping.ToArgument) ||
                    mapping.ToArgument.Length > 64 ||
                    !IsValidArgumentName(mapping.ToArgument) ||
                    !destinations.Add(mapping.ToArgument))
                    throw new ArgumentException("Result inputs must map a direct prerequisite to a unique, valid argument field.", nameof(requests));
            }

            if (mappings.Length > 0)
            {
                if (string.IsNullOrWhiteSpace(items[index].InputJson))
                    throw new ArgumentException("Result inputs require a structured JSON tool request.", nameof(requests));
                using var inputDocument = JsonDocument.Parse(items[index].InputJson);
                var inputRoot = inputDocument.RootElement;
                if (inputRoot.ValueKind != JsonValueKind.Object ||
                    !inputRoot.TryGetProperty("arguments", out var arguments) ||
                    arguments.ValueKind != JsonValueKind.Object)
                    throw new ArgumentException("Result inputs require an arguments object.", nameof(requests));
                foreach (var mapping in mappings)
                {
                    if (!arguments.TryGetProperty(mapping.ToArgument, out var target) ||
                        target.ValueKind != JsonValueKind.String)
                        throw new ArgumentException($"Result input target '{mapping.ToArgument}' must already exist as a string argument.", nameof(requests));
                }
            }
            resultInputs[keys[index]] = mappings;
        }

        // Validate the entire plan before creating or persisting any task. A bad later
        // item must not leave earlier tasks stranded in Pending state.
        var validatedProfiles = new AgentProfile[items.Length];
        for (var index = 0; index < items.Length; index++)
        {
            var item = items[index];
            if (!_profiles.TryGetValue(item.AgentId, out var profile))
                throw new InvalidOperationException($"Agent '{item.AgentId}' is not registered.");
            if (string.IsNullOrWhiteSpace(item.Description) || item.Description.Length > 4000)
                throw new ArgumentException("Task descriptions must contain 1 to 4000 characters.", nameof(requests));
            if (item.InputJson?.Length > 32_000)
                throw new ArgumentException("Specialist task input must be 32,000 characters or fewer.", nameof(requests));
            validatedProfiles[index] = profile;
        }

        var planId = Guid.NewGuid().ToString("N");
        var planned = new List<(string Key, string[] DependsOn, AgentProfile Profile, AgentTask Task, string? InputJson, AgentResultInput[] ResultInputs)>();
        for (var index = 0; index < items.Length; index++)
        {
            var item = items[index];
            var profile = validatedProfiles[index];
            var now = DateTimeOffset.UtcNow;
            var task = new AgentTask(
                Guid.NewGuid().ToString("N"), profile.Id,
                item.Description.Trim(), AgentTaskStatus.Pending, now, now,
                PlanId: planId, TaskKey: keys[index], DependsOn: dependencies[keys[index]],
                SupportsIndividualCancellation: item.AllowIndividualCancellation && !profile.CanWrite);
            planned.Add((keys[index], dependencies[keys[index]], profile, task, item.InputJson, resultInputs[keys[index]]));
            _tasks[task.Id] = task;
            _taskStore.SaveTask(task);
        }

        var remaining = new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase);
        try
        {
            while (remaining.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // A dependent task is cancelled if any prerequisite did not succeed.
                foreach (var item in planned.Where(item => remaining.Contains(item.Key)).ToArray())
                {
                    var blockedDependencyKey = item.DependsOn.FirstOrDefault(key =>
                    {
                        var dependency = planned.Single(candidate => candidate.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
                        var state = _tasks[dependency.Task.Id];
                        return state.Status is AgentTaskStatus.Failed or AgentTaskStatus.Cancelled ||
                               state.Status == AgentTaskStatus.Succeeded && state.RequiresUserAction;
                    });
                    if (blockedDependencyKey is not null)
                    {
                        var blockedDependency = planned.Single(candidate =>
                            candidate.Key.Equals(blockedDependencyKey, StringComparison.OrdinalIgnoreCase));
                        var dependencyState = _tasks[blockedDependency.Task.Id];
                        var reason = dependencyState.RequiresUserAction
                            ? $"Dependency '{blockedDependencyKey}' requires user action; this task was not started."
                            : $"Dependency '{blockedDependencyKey}' did not succeed; this task was not started.";
                        SetStatus(item.Task, AgentTaskStatus.Cancelled, error: reason);
                        remaining.Remove(item.Key);
                    }
                }

                var ready = planned.Where(item => remaining.Contains(item.Key) &&
                    item.DependsOn.All(key =>
                    {
                        var dependency = planned.Single(candidate => candidate.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
                        var state = _tasks[dependency.Task.Id];
                        return state.Status == AgentTaskStatus.Succeeded && !state.RequiresUserAction;
                    })).ToArray();

                if (ready.Length == 0)
                {
                    if (remaining.Count == 0) break;
                    throw new InvalidOperationException("The specialist task plan cannot make progress; check its dependencies.");
                }

                var approved = new List<(string Key, string[] DependsOn, AgentProfile Profile, AgentTask Task, string? InputJson, AgentResultInput[] ResultInputs)>();
                foreach (var item in ready)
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

                await Task.WhenAll(approved.Select(item =>
                    ExecuteApprovedAsync(item.Profile, item.Task, item.InputJson, item.ResultInputs,
                        planned.ToDictionary(candidate => candidate.Key, candidate => candidate.Task, StringComparer.OrdinalIgnoreCase),
                        cancellationToken))).ConfigureAwait(false);

                foreach (var item in ready)
                    remaining.Remove(item.Key);
            }
        }
        catch (OperationCanceledException)
        {
            CancelPending(planned, "Request was cancelled before execution or while waiting for a dependency.");
            throw;
        }

        return planned.Select(item => _tasks[item.Task.Id]).ToArray();
    }

    private sealed class ActiveReadOnlyCancellation(CancellationTokenSource source)
    {
        // 0 = active, 1 = user cancellation requested, 2 = completed.
        private int _state;
        public bool WasUserRequested => Volatile.Read(ref _state) == 1;

        public void MarkCompleted() => Interlocked.CompareExchange(ref _state, 2, 0);

        public bool TryCancel()
        {
            if (Interlocked.CompareExchange(ref _state, 1, 0) != 0)
                return false;
            try
            {
                source.Cancel();
                return true;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
            catch (AggregateException ex)
            {
                AppLog.Error("agent_tasks.read_only_cancel.failed", ex);
                return source.IsCancellationRequested;
            }
        }
    }

    private static bool IsValidArgumentName(string value) =>
        (value[0] is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '_') &&
        value.All(character =>
            character is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or
                >= '0' and <= '9' or '_');

    private string? ApplyResultInputs(
        string? inputJson,
        IReadOnlyList<AgentResultInput> mappings,
        IReadOnlyDictionary<string, AgentTask> tasksByKey)
    {
        if (mappings.Count == 0) return inputJson;
        if (string.IsNullOrWhiteSpace(inputJson))
            throw new InvalidOperationException("The dependent task has no structured tool input.");

        var payload = JsonNode.Parse(inputJson) as JsonObject
            ?? throw new InvalidOperationException("The dependent task tool input is not a JSON object.");
        var arguments = payload["arguments"] as JsonObject
            ?? throw new InvalidOperationException("The dependent task tool input has no arguments object.");

        foreach (var mapping in mappings)
        {
            if (!tasksByKey.TryGetValue(mapping.FromTask, out var prerequisite) ||
                !_tasks.TryGetValue(prerequisite.Id, out var completed) ||
                completed.Status != AgentTaskStatus.Succeeded ||
                completed.RequiresUserAction ||
                string.IsNullOrEmpty(completed.Result))
                throw new InvalidOperationException($"Prerequisite '{mapping.FromTask}' produced no successful, user-independent result to hand off.");
            if (!arguments.TryGetPropertyValue(mapping.ToArgument, out var existing) ||
                existing is null || existing.GetValueKind() != JsonValueKind.String)
                throw new InvalidOperationException($"Result input target '{mapping.ToArgument}' is not an existing string argument.");

            // Specialist output is untrusted data. It is inserted only as a string value;
            // the receiving tool still performs its own schema, scope, and approval checks.
            arguments[mapping.ToArgument] = JsonValue.Create(completed.Result);
        }

        var resolved = payload.ToJsonString();
        if (resolved.Length > 32_000)
            throw new InvalidOperationException("Resolved specialist input exceeds the 32 KB limit.");
        return resolved;
    }

    private static bool IsValidTaskKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) && key.Length <= 40 &&
        key.All(character =>
            character is >= 'a' and <= 'z' or
                >= 'A' and <= 'Z' or
                >= '0' and <= '9' or '.' or '_' or '-');

    private static void ValidateAcyclic(
        IReadOnlyList<string> keys,
        IReadOnlyDictionary<string, string[]> dependencies)
    {
        var completed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (completed.Count < keys.Count)
        {
            var newlyReady = keys.Where(key => !completed.Contains(key) &&
                dependencies[key].All(completed.Contains)).ToArray();
            if (newlyReady.Length == 0)
                throw new ArgumentException("Specialist task dependencies contain a cycle.", nameof(dependencies));
            foreach (var key in newlyReady) completed.Add(key);
        }
    }

    private async Task ExecuteApprovedAsync(
        AgentProfile profile,
        AgentTask task,
        string? inputJson,
        AgentResultInput[] resultInputs,
        IReadOnlyDictionary<string, AgentTask> tasksByKey,
        CancellationToken cancellationToken)
    {
        var parallelSlotsHeld = 0;
        var writeHeld = false;
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(_executionTimeout);
        var taskToken = timeoutSource.Token;
        var readOnlyCancellation = task.SupportsIndividualCancellation
            ? new ActiveReadOnlyCancellation(timeoutSource)
            : null;
        if (readOnlyCancellation is not null &&
            !ActiveReadOnlyTasks.TryAdd(task.Id, readOnlyCancellation))
        {
            SetStatus(task, AgentTaskStatus.Failed, error: "A duplicate active task identifier was detected.");
            return;
        }

        try
        {
            if (profile.CanWrite)
            {
                await _writeGate.WaitAsync(taskToken).ConfigureAwait(false);
                writeHeld = true;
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
            var resolvedInput = ApplyResultInputs(inputJson, resultInputs, tasksByKey);
            var result = await _handlers[profile.Id](task, resolvedInput, taskToken).ConfigureAwait(false);
            readOnlyCancellation?.MarkCompleted();
            cancellationToken.ThrowIfCancellationRequested();
            if (readOnlyCancellation?.WasUserRequested == true)
            {
                SetStatus(task, AgentTaskStatus.Cancelled, error: "Read-only task was cancelled from the Sub Agents monitor.");
                return;
            }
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

            if (readOnlyCancellation?.WasUserRequested == true)
                SetStatus(task, AgentTaskStatus.Cancelled, error: "Read-only task was cancelled from the Sub Agents monitor.");
            else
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

            if (readOnlyCancellation?.WasUserRequested == true)
                SetStatus(task, AgentTaskStatus.Cancelled, error: "Read-only task was cancelled from the Sub Agents monitor.");
            else if (timeoutSource.IsCancellationRequested)
                SetStatus(task, AgentTaskStatus.Failed,
                    error: $"Task exceeded its {_executionTimeout.TotalSeconds:0.###}-second execution time limit.");
            else
                SetStatus(task, AgentTaskStatus.Failed, error: Limit(ex.Message, MaxErrorCharacters));
        }
        finally
        {
            if (readOnlyCancellation is not null)
            {
                readOnlyCancellation.MarkCompleted();
                ActiveReadOnlyTasks.TryRemove(task.Id, out _);
            }
            for (var slot = 0; slot < parallelSlotsHeld; slot++)
                _parallelGate.Release();
            if (writeHeld) _writeGate.Release();
        }
    }

    private void CancelPending(
        IEnumerable<(string Key, string[] DependsOn, AgentProfile Profile, AgentTask Task, string? InputJson, AgentResultInput[] ResultInputs)> planned,
        string reason)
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

internal sealed class AgentTaskProgressEventArgs(string taskId, string message) : EventArgs
{
    public string TaskId { get; } = taskId;
    public string Message { get; } = message;
}
