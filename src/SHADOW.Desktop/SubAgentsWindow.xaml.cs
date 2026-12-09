using System.Windows;
using System.Windows.Controls;

namespace SHADOW.Desktop;

public partial class SubAgentsWindow : Window
{
    private TaskHistoryRow[] _allRows = Array.Empty<TaskHistoryRow>();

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
        RefreshHistory();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshHistory();

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilters();

    private void StatusFilter_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyFilters();

    private void RefreshHistory()
    {
        try
        {
            var tasks = AgentTaskStore.Shared.ListTasks(100);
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
                task.UpdatedUtc.ToString("yyyy-MM-dd HH:mm:ss"),
                task.RequiresUserAction ? "Waiting for user action." : task.Error ?? "Details not stored."))
                .ToArray();

            TotalCountText.Text = tasks.Count.ToString();
            PendingCountText.Text = tasks.Count(task => task.Status == AgentTaskStatus.Pending).ToString();
            RunningCountText.Text = tasks.Count(task => task.Status == AgentTaskStatus.Running).ToString();
            SucceededCountText.Text = tasks.Count(task => task.Status == AgentTaskStatus.Succeeded).ToString();
            StoppedCountText.Text = tasks.Count(task => task.Status is AgentTaskStatus.Failed or AgentTaskStatus.Cancelled).ToString();
            ApplyFilters();
        }
        catch (Exception ex)
        {
            AppLog.Error("sub_agents.history_load.failed", ex);
            _allRows = Array.Empty<TaskHistoryRow>();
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

    private sealed record AgentCard(string Name, string Focus, string Mode);
    private sealed record TaskHistoryRow(string Agent, string Plan, string Task, string Dependencies, string Status, string Updated, string Note);
}
