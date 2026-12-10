using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SHADOW.Desktop;

public partial class SubAgentsWindow : Window
{
    private TaskHistoryRow[] _allRows = Array.Empty<TaskHistoryRow>();
    private AgentTask[] _allTasks = Array.Empty<AgentTask>();
    private readonly Dictionary<string, string> _liveProgressByTask = new(StringComparer.OrdinalIgnoreCase);

    public SubAgentsWindow()
    {
        InitializeComponent();
        AgentsList.ItemsSource = DefaultAgentProfiles.Create()
            .Select(profile => new AgentCard(
                profile.DisplayName,
                profile.Id switch
                {
                    "research" => "Research & analysis",
                    "programmer" => "Code & builds",
                    "computer" => "Apps & browser",
                    "files" => "Files & knowledge",
                    "testing" => "Diagnostics & tests",
                    _ => "Specialist tools"
                },
                profile.CanWrite ? "WRITE · APPROVAL REQUIRED" : "READ-ONLY · APPROVAL REQUIRED"))
            .ToArray();
        AgentTaskStore.TaskHistoryChanged += TaskHistoryChanged;
        AgentCoordinator.TaskProgressChanged += TaskProgressChanged;
        Closed += (_, _) =>
        {
            AgentTaskStore.TaskHistoryChanged -= TaskHistoryChanged;
            AgentCoordinator.TaskProgressChanged -= TaskProgressChanged;
        };
        RefreshHistory();
    }

    private void TaskProgressChanged(object? sender, AgentTaskProgressEventArgs e)
    {
        if (!IsVisible) return;
        void Update()
        {
            var task = _allTasks.FirstOrDefault(item =>
                string.Equals(item.Id, e.TaskId, StringComparison.OrdinalIgnoreCase));
            if (task is null || task.Status != AgentTaskStatus.Running)
                return;

            var message = LimitProgressMessage(e.Message);
            _liveProgressByTask[e.TaskId] = message;
            TaskLiveProgressText.Text = $"Live · {AgentLabel(task.AgentId)} · {message}";
            _allRows = _allRows.Select(row =>
                string.Equals(row.TaskId, e.TaskId, StringComparison.OrdinalIgnoreCase)
                    ? row with { Stage = "Running · " + message }
                    : row).ToArray();
            ApplyFilters();
        }
        if (Dispatcher.CheckAccess()) Update();
        else Dispatcher.BeginInvoke(new Action(Update));
    }

    private void TaskHistoryChanged(object? sender, EventArgs e)
    {
        if (!IsVisible)
            return;
        if (Dispatcher.CheckAccess())
            RefreshHistory();
        else
            Dispatcher.BeginInvoke(new Action(RefreshHistory));
    }

    private void HistoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        CancelSelectedTaskButton.IsEnabled =
            HistoryList.SelectedItem is TaskHistoryRow row &&
            row.CanCancel &&
            row.Status == AgentTaskStatus.Running.ToString();
    }

    private void CancelSelectedTask_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryList.SelectedItem is not TaskHistoryRow row ||
            !row.CanCancel ||
            row.Status != AgentTaskStatus.Running.ToString())
            return;

        if (AgentCoordinator.TryCancelReadOnlyTask(row.TaskId))
        {
            CancelSelectedTaskButton.IsEnabled = false;
            TaskCountText.Text = "Cancellation requested; waiting for the read-only task to stop…";
        }
        else
        {
            CancelSelectedTaskButton.IsEnabled = false;
            TaskCountText.Text = "This task is no longer running or cannot be cancelled individually.";
            RefreshHistory();
        }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshHistory();

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilters();

    private void StatusFilter_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyFilters();

    private void PlanSelector_SelectionChanged(object sender, SelectionChangedEventArgs e) => DrawDependencyGraph();

    private void RefreshHistory()
    {
        try
        {
            var tasks = AgentTaskStore.Shared.ListTasks(100);
            _allTasks = tasks.ToArray();
            var runningIds = _allTasks
                .Where(task => task.Status == AgentTaskStatus.Running)
                .Select(task => task.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var taskId in _liveProgressByTask.Keys.Where(id => !runningIds.Contains(id)).ToArray())
                _liveProgressByTask.Remove(taskId);
            var activeProgressTask = _allTasks.FirstOrDefault(task =>
                task.Status == AgentTaskStatus.Running && _liveProgressByTask.ContainsKey(task.Id));
            TaskLiveProgressText.Text = activeProgressTask is not null
                ? $"Live · {AgentLabel(activeProgressTask.AgentId)} · {_liveProgressByTask[activeProgressTask.Id]}"
                : _allTasks.Any(task => task.Status == AgentTaskStatus.Running)
                    ? "Running · waiting for the next tool progress update"
                    : "No live activity";

            _allRows = tasks.Select(task => new TaskHistoryRow(
                task.AgentId switch
                {
                    "research" => "Research",
                    "programmer" => "Programmer",
                    "computer" => "Computer",
                    "files" => "Files",
                    "testing" => "Testing",
                    _ => task.AgentId
                },
                task.PlanId is { Length: > 0 } planId ? (planId.Length > 8 ? planId[..8] : planId) : "—",
                task.TaskKey is { Length: > 0 } taskKey ? $"{taskKey} · {task.Description}" : task.Description,
                task.DependsOn is { Count: > 0 } dependencies ? string.Join(", ", dependencies) : "—",
                task.Status.ToString(),
                task.Status == AgentTaskStatus.Running && _liveProgressByTask.TryGetValue(task.Id, out var liveStage)
                    ? "Running · " + liveStage
                    : TaskStage(task),
                task.UpdatedUtc.ToString("yyyy-MM-dd HH:mm:ss"),
                task.RequiresUserAction ? "Waiting for user action." : task.Error ?? "Details not stored.",
                task.Id,
                IsSafeCancelableTask(task)))
                .ToArray();

            TotalCountText.Text = tasks.Count.ToString();
            PendingCountText.Text = tasks.Count(task => task.Status == AgentTaskStatus.Pending).ToString();
            RunningCountText.Text = tasks.Count(task => task.Status == AgentTaskStatus.Running).ToString();
            SucceededCountText.Text = tasks.Count(task => task.Status == AgentTaskStatus.Succeeded).ToString();
            StoppedCountText.Text = tasks.Count(task => task.Status is AgentTaskStatus.Failed or AgentTaskStatus.Cancelled).ToString();
            PopulatePlanSelector();
            ApplyFilters();
        }
        catch (Exception ex)
        {
            AppLog.Error("sub_agents.history_load.failed", ex);
            _allRows = Array.Empty<TaskHistoryRow>();
            _allTasks = Array.Empty<AgentTask>();
            PopulatePlanSelector();
            ApplyFilters();
            TaskCountText.Text = "Task history unavailable";
            MessageBox.Show(this,
                "SHADOW could not load local task history. No task data was changed.\n\n" + ex.Message,
                "Task history unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ApplyFilters()
    {
        var query = SearchBox?.Text?.Trim() ?? string.Empty;
        var selected = (StatusFilter?.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "All statuses";
        var filtered = _allRows.Where(row =>
            (selected == "All statuses" || string.Equals(row.Status, selected, StringComparison.OrdinalIgnoreCase)) &&
            (query.Length == 0 ||
             row.Agent.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             row.Plan.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             row.Task.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             row.Dependencies.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             row.Note.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        HistoryList.ItemsSource = filtered;
        TaskCountText.Text = $"{filtered.Length} shown · {_allRows.Length} loaded · 500 retained maximum";
    }

    private void PopulatePlanSelector()
    {
        var plans = _allTasks
            .Where(task => !string.IsNullOrWhiteSpace(task.PlanId))
            .GroupBy(task => task.PlanId!, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Max(task => task.UpdatedUtc))
            .Select(group => new PlanOption(
                group.Key,
                $"{(group.Key.Length > 8 ? group.Key[..8] : group.Key)} · {group.Count()} tasks"))
            .ToArray();

        var previousPlanId = (PlanSelector.SelectedItem as PlanOption)?.Id;
        PlanSelector.ItemsSource = plans;
        PlanSelector.SelectedItem = plans.FirstOrDefault(plan =>
            string.Equals(plan.Id, previousPlanId, StringComparison.OrdinalIgnoreCase))
            ?? plans.FirstOrDefault();
        if (plans.Length == 0)
            DrawDependencyGraph();
    }

    private void DrawDependencyGraph()
    {
        GraphCanvas.Children.Clear();
        if (PlanSelector.SelectedItem is not PlanOption selectedPlan)
        {
            GraphCanvas.Width = 800;
            GraphCanvas.Height = 420;
            GraphSummaryText.Text = "No saved dependency plan is available yet.";
            return;
        }

        var tasks = _allTasks
            .Where(task => string.Equals(task.PlanId, selectedPlan.Id, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (tasks.Length == 0)
        {
            GraphSummaryText.Text = "This plan has no retained tasks.";
            return;
        }

        var keyByTaskId = tasks.ToDictionary(
            task => task.Id,
            task => string.IsNullOrWhiteSpace(task.TaskKey) ? task.Id : task.TaskKey!,
            StringComparer.OrdinalIgnoreCase);
        var taskByKey = tasks.ToDictionary(
            task => keyByTaskId[task.Id],
            StringComparer.OrdinalIgnoreCase);
        var depths = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        int GetDepth(string key, HashSet<string> visiting)
        {
            if (depths.TryGetValue(key, out var knownDepth))
                return knownDepth;
            if (!visiting.Add(key))
                return 0;

            var maxParentDepth = -1;
            var task = taskByKey[key];
            foreach (var dependency in task.DependsOn ?? Array.Empty<string>())
            {
                if (taskByKey.ContainsKey(dependency))
                    maxParentDepth = Math.Max(maxParentDepth, GetDepth(dependency, visiting));
            }

            visiting.Remove(key);
            var depth = maxParentDepth + 1;
            depths[key] = depth;
            return depth;
        }

        foreach (var key in taskByKey.Keys)
            GetDepth(key, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        const double nodeWidth = 205;
        const double nodeHeight = 94;
        const double columnGap = 72;
        const double rowGap = 28;
        const double left = 30;
        const double top = 30;

        var grouped = taskByKey.Keys
            .GroupBy(key => depths[key])
            .OrderBy(group => group.Key)
            .ToArray();
        var positions = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase);
        var maxRows = 1;
        foreach (var group in grouped)
        {
            var orderedKeys = group.OrderBy(key => key, StringComparer.OrdinalIgnoreCase).ToArray();
            maxRows = Math.Max(maxRows, orderedKeys.Length);
            for (var index = 0; index < orderedKeys.Length; index++)
                positions[orderedKeys[index]] = new Point(
                    left + group.Key * (nodeWidth + columnGap),
                    top + index * (nodeHeight + rowGap));
        }

        GraphCanvas.Width = Math.Max(800, left * 2 + (grouped.Length * nodeWidth) + Math.Max(0, grouped.Length - 1) * columnGap);
        GraphCanvas.Height = Math.Max(420, top * 2 + maxRows * nodeHeight + Math.Max(0, maxRows - 1) * rowGap);

        // Draw prerequisite connectors first so the task cards remain in the foreground.
        foreach (var pair in taskByKey)
        {
            var childKey = pair.Key;
            var childPoint = positions[childKey];
            foreach (var dependency in pair.Value.DependsOn ?? Array.Empty<string>())
            {
                if (!positions.TryGetValue(dependency, out var parentPoint))
                    continue;

                var start = new Point(parentPoint.X + nodeWidth, parentPoint.Y + nodeHeight / 2);
                var end = new Point(childPoint.X, childPoint.Y + nodeHeight / 2);
                var connector = new Polyline
                {
                    Points = new PointCollection
                    {
                        start,
                        new(start.X + 24, start.Y),
                        new(end.X - 24, end.Y),
                        end
                    },
                    Stroke = ToBrush("#3D789B"),
                    StrokeThickness = 2
                };
                GraphCanvas.Children.Add(connector);
                GraphCanvas.Children.Add(new Polygon
                {
                    Points = new PointCollection
                    {
                        end,
                        new(end.X - 11, end.Y - 6),
                        new(end.X - 11, end.Y + 6)
                    },
                    Fill = ToBrush("#63D8FF")
                });
            }
        }

        foreach (var pair in taskByKey)
        {
            var key = pair.Key;
            var task = pair.Value;
            var (background, outline, accent) = StatusPalette(task.Status);
            var card = new Border
            {
                Width = nodeWidth,
                Height = nodeHeight,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10),
                Background = ToBrush(background),
                BorderBrush = ToBrush(outline),
                BorderThickness = new Thickness(1)
            };
            var content = new StackPanel();
            content.Children.Add(new TextBlock
            {
                Text = $"{key} · {AgentLabel(task.AgentId)}",
                Foreground = ToBrush("#EAF1FA"),
                FontWeight = FontWeights.SemiBold,
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            content.Children.Add(new TextBlock
            {
                Text = task.Status.ToString(),
                Foreground = ToBrush(accent),
                FontWeight = FontWeights.Bold,
                FontSize = 11,
                Margin = new Thickness(0, 5, 0, 3)
            });
            content.Children.Add(new TextBlock
            {
                Text = TaskStage(task),
                Foreground = ToBrush(accent),
                FontSize = 10,
                Margin = new Thickness(0, 0, 0, 3)
            });
            content.Children.Add(new TextBlock
            {
                Text = task.DependsOn is { Count: > 0 }
                    ? "Needs: " + string.Join(", ", task.DependsOn)
                    : "No prerequisites",
                Foreground = ToBrush("#AAB8CC"),
                FontSize = 10,
                TextWrapping = TextWrapping.Wrap
            });
            card.Child = content;
            Canvas.SetLeft(card, positions[key].X);
            Canvas.SetTop(card, positions[key].Y);
            GraphCanvas.Children.Add(card);
        }

        GraphSummaryText.Text =
            $"{tasks.Length} tasks · prerequisite arrows show execution order only; earlier tool output is not automatically passed to later tasks.";
    }

    private static bool IsSafeCancelableTask(AgentTask task)
    {
        const string prefix = "Tool:";
        if (!task.Description.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;
        var toolName = task.Description[prefix.Length..].Trim();
        return AgentToolEngine.IsSafeReadOnlyCancellationTool(task.AgentId, toolName);
    }

    private static string LimitProgressMessage(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return "Working";
        var safe = message.Trim();
        return safe.Length <= 100 ? safe : safe[..100] + "…";
    }

    private static string TaskStage(AgentTask task)
    {
        if (task.RequiresUserAction)
            return "Waiting for user action";

        return task.Status switch
        {
            AgentTaskStatus.Pending => "Queued · approval or prerequisite pending",
            AgentTaskStatus.Running => "Executing approved tool",
            AgentTaskStatus.Succeeded => "Completed",
            AgentTaskStatus.Failed => "Stopped · error",
            AgentTaskStatus.Cancelled => "Stopped · cancelled or not approved",
            _ => "Status unavailable"
        };
    }

    private static string AgentLabel(string agentId) => agentId switch
    {
        "research" => "Research",
        "programmer" => "Programmer",
        "computer" => "Computer",
        "files" => "Files",
        "testing" => "Testing",
        _ => agentId
    };

    private static (string Background, string Outline, string Accent) StatusPalette(AgentTaskStatus status) => status switch
    {
        AgentTaskStatus.Succeeded => ("#102A27", "#286C5A", "#6DE2B2"),
        AgentTaskStatus.Running => ("#10263A", "#28648A", "#63D8FF"),
        AgentTaskStatus.Pending => ("#30291B", "#806A36", "#E9C46A"),
        AgentTaskStatus.Failed => ("#321F25", "#87424F", "#E7A1A1"),
        AgentTaskStatus.Cancelled => ("#202838", "#46536B", "#AAB8CC"),
        _ => ("#202838", "#46536B", "#AAB8CC")
    };

    private static SolidColorBrush ToBrush(string color) =>
        new((Color)ColorConverter.ConvertFromString(color));

    private sealed record PlanOption(string Id, string Label);
    private sealed record AgentCard(string Name, string Focus, string Mode);
    private sealed record TaskHistoryRow(string Agent, string Plan, string Task, string Dependencies, string Status, string Stage, string Updated, string Note, string TaskId, bool CanCancel);
}
