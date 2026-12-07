using System.Windows;
using System.Windows.Controls;

namespace SHADOW.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private void Navigate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string destination)
            return;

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
            FooterStatus.Text = "Provider settings updated. Open AI Chat to use them.";
            return;
        }

        PageTitle.Text = destination.ToUpperInvariant();
        FooterStatus.Text = destination switch
        {
            "Voice" => "Voice services are planned; microphone access is not enabled yet.",
            "Computer Control" => "Computer actions remain disabled until permission checks and an audit log are implemented.",
            "Files" => "File tools are planned; no files are accessed by this preview.",
            "Memory" => "Long-term assistant memory is planned; AI Chat conversations are saved locally.",
            _ => "SHADOW desktop foundation is running."
        };
    }
}
