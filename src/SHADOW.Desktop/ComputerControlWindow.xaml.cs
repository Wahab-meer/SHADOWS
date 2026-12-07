using System.Diagnostics;
using System.IO;
using System.Windows;

namespace SHADOW.Desktop;

public partial class ComputerControlWindow : Window
{
    private static readonly IReadOnlyDictionary<string, string> AllowedApps =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["calc.exe"] = "Calculator",
            ["notepad.exe"] = "Notepad",
            ["explorer.exe"] = "File Explorer"
        };

    private static string AuditPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SHADOW", "computer-control-audit.log");

    public ComputerControlWindow() => InitializeComponent();

    private void Launch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button ||
            button.Tag is not string executable ||
            !AllowedApps.TryGetValue(executable, out var displayName))
            return;

        var answer = MessageBox.Show(this, $"Allow SHADOW to open {displayName} now?",
            "Confirm computer action", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
        {
            WriteAudit("denied", displayName);
            StatusText.Text = $"{displayName}: permission denied.";
            return;
        }

        if (!WriteAudit("approved", displayName))
        {
            StatusText.Text = "Action blocked because the audit log could not be written.";
            MessageBox.Show(this, "SHADOW could not record this action, so it was not launched.",
                "Audit log unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(executable) { UseShellExecute = true });
            WriteAudit("launched", displayName);
            StatusText.Text = $"{displayName} launch requested.";
            AppLog.Info("computer_control.app_launched", displayName);
        }
        catch (Exception ex)
        {
            WriteAudit("launch-failed", displayName);
            AppLog.Error("computer_control.launch.failed", ex);
            StatusText.Text = $"Could not open {displayName}.";
            MessageBox.Show(this, ex.Message, "Launch failed", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static bool WriteAudit(string result, string action)
    {
        try
        {
            var directory = Path.GetDirectoryName(AuditPath)!;
            Directory.CreateDirectory(directory);
            File.AppendAllText(AuditPath,
                $"{DateTime.UtcNow:O}\\t{result}\\t{action}{Environment.NewLine}");
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warning("computer_control.audit_write.failed", ex);
            return false;
        }
    }

    private void Audit_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AuditPath)!);
            if (!File.Exists(AuditPath)) File.WriteAllText(AuditPath, "SHADOW computer control audit log (UTC)\n");
            Process.Start(new ProcessStartInfo(AuditPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("computer_control.audit_open.failed", ex);
            MessageBox.Show(this, "Could not open the audit log.", "Audit log", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
