using System.Windows;
using System.Windows.Controls;

namespace SHADOW.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        AppLog.Info("app.started");
        RefreshProviderStatus();
    }

    private void RefreshProviderStatus()
    {
        try
        {
            var savedKey = WindowsCredentialStore.Read();
            var environmentKey = Environment.GetEnvironmentVariable("SHADOW_API_KEY");
            var configured = !string.IsNullOrWhiteSpace(savedKey) || !string.IsNullOrWhiteSpace(environmentKey);
            ProviderStatus.Text = configured ? "AI provider: configured" : "AI provider: not configured";
        }
        catch (Exception ex)
        {
            AppLog.Error("dashboard.provider_status.failed", ex);
            ProviderStatus.Text = "AI provider: status unavailable";
        }
    }

    private void Navigate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string destination)
            return;

        if (destination == "Files")
        {
            var files = new FilesWindow { Owner = this };
            files.ShowDialog();
            FooterStatus.Text = "Files window closed. File search and previews are local and read-only.";
            return;
        }

        if (destination == "Voice")
        {
            var voice = new VoiceWindow { Owner = this };
            voice.ShowDialog();
            FooterStatus.Text = "Voice tools closed. Speech recognition runs locally on this PC.";
            return;
        }

        if (destination == "AI Chat")
        {
            var chat = new ChatWindow { Owner = this };
            chat.ShowDialog();
            FooterStatus.Text = "AI Chat closed. Conversation history is saved locally on this PC.";
            return;
        }

        if (destination == "Settings")
        {
            var settings = new SettingsWindow { Owner = this };
            settings.ShowDialog();
            RefreshProviderStatus();
            FooterStatus.Text = "Provider settings checked. Open AI Chat to use them.";
            return;
        }

        PageTitle.Text = destination.ToUpperInvariant();
        FooterStatus.Text = destination switch
        {
            "Computer Control" => "Computer actions remain disabled until permission checks and an audit log are implemented.",
            "Files" => "File tools are planned; no files are accessed by this preview.",
            "Memory" => "Long-term assistant memory is planned; AI Chat conversations are saved locally.",
            _ => "SHADOW desktop foundation is running."
        };
    }
}
