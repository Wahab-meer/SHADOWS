using System.Collections.ObjectModel;
using System.IO;
using System.Windows;

namespace SHADOW.Desktop;

public partial class AuditLogWindow : Window
{
    private const int MaximumDisplayedEntries = 5000;
    private readonly ObservableCollection<AuditEntry> _entries = new();

    private sealed record AuditEntry(string Timestamp, string Result, string Action);

    public AuditLogWindow()
    {
        InitializeComponent();
        AuditGrid.ItemsSource = _entries;
        LoadEntries();
    }

    private void LoadEntries()
    {
        _entries.Clear();
        try
        {
            if (!File.Exists(ComputerControlWindow.AuditPath))
            {
                SummaryText.Text = "No computer-control actions have been recorded yet.";
                return;
            }

            var lines = File.ReadLines(ComputerControlWindow.AuditPath)
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .TakeLast(MaximumDisplayedEntries)
                .ToArray();

            foreach (var line in lines)
            {
                var parts = line.Split('\t', 3);
                if (parts.Length == 3)
                    _entries.Add(new AuditEntry(parts[0], parts[1], parts[2]));
            }

            SummaryText.Text = $"Showing {_entries.Count:N0} recent audit entries (maximum {MaximumDisplayedEntries:N0}).";
        }
        catch (Exception ex)
        {
            AppLog.Error("computer_control.audit_review.failed", ex);
            SummaryText.Text = "Could not read the local audit history. Check file permissions and diagnostic logs.";
        }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => LoadEntries();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}