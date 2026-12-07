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

        PageTitle.Text = destination.ToUpperInvariant();
        FooterStatus.Text = destination switch
        {
            "Voice" => "Voice services are planned; microphone access is not enabled yet.",
            "Computer Control" => "Computer actions remain disabled until permission checks and an audit log are implemented.",
            "Files" => "File tools are planned; no files are accessed by this preview.",
            "Memory" => "Long-term assistant memory is planned; AI Chat conversations are saved locally.",
            "Settings" => "Configure AI using Windows environment variables: SHADOW_API_KEY, SHADOW_MODEL, and SHADOW_API_BASE_URL.",
            _ => "SHADOW desktop foundation is running."
        };
    }
}
