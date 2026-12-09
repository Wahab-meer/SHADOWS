using System.Windows;

namespace SHADOW.Desktop;

public partial class SubAgentsWindow : Window
{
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

    private void RefreshHistory()
    {
        try
        {
            var tasks = AgentTaskStore.Shared.ListTasks(100);
            HistoryList.ItemsSource = tasks.Select(task => new TaskHistoryRow(
                task.AgentId switch
                {
                    "research" => "Research",
                    "programmer" => "Programmer",
                    "computer" => "Computer",
                    "files" => "Files",
                    "testing" => "Testing",
                    _ => task.AgentId
                },
                task.Description,
                task.Status.ToString(),
                task.UpdatedUtc.ToString("yyyy-MM-dd HH:mm:ss"),
                task.Error ?? (task.RequiresUserAction ? "Waiting for user action." : "Details not stored.")))
                .ToArray();
            TaskCountText.Text = $"{tasks.Count} of 500 retained tasks";
        }
        catch (Exception ex)
        {
            AppLog.Error("sub_agents.history_load.failed", ex);
            HistoryList.ItemsSource = Array.Empty<TaskHistoryRow>();
            TaskCountText.Text = "Task history unavailable";
            MessageBox.Show(this,
                "SHADOW could not load local task history. No task data was changed.\n\n" + ex.Message,
                "Task history unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private sealed record AgentCard(string Name, string Focus, string Mode);
    private sealed record TaskHistoryRow(string Agent, string Task, string Status, string Updated, string Note);
}
