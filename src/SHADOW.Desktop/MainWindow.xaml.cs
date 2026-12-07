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

        PageTitle.Text = destination.ToUpperInvariant();
        FooterStatus.Text = destination switch
        {
            "AI Chat" => "Chat interface milestone is planned; no AI provider is connected yet.",
            "Voice" => "Voice services are not installed or configured yet.",
            "Computer Control" => "Computer actions are disabled until the permission and audit system is implemented.",
            "Files" => "File tools are not connected yet.",
            "Memory" => "Persistent memory will be added with the local database milestone.",
            "Settings" => "Provider and privacy settings will be added in a later milestone.",
            _ => "Foundation preview — dashboard shell is running."
        };
    }
}
