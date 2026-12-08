using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace SHADOW.Desktop;

public partial class FileRecoveryWindow : Window
{
    private readonly string _rootFolder;
    private readonly ObservableCollection<QuarantinedFile> _items = new();

    public FileRecoveryWindow(string rootFolder)
    {
        InitializeComponent();
        _rootFolder = Path.GetFullPath(rootFolder);
        RootPathText.Text = _rootFolder;
        RecoveryGrid.ItemsSource = _items;
        RecoveryGrid.SelectionChanged += RecoveryGrid_SelectionChanged;
        LoadHistory();
    }

    private void LoadHistory()
    {
        _items.Clear();
        try
        {
            foreach (var item in SafeFileOperationService.ListQuarantinedFilesRecursive(_rootFolder))
                _items.Add(item);

            SummaryText.Text = _items.Count == 0
                ? "No recoverable files were found in this folder or its subfolders."
                : $"Found {_items.Count:N0} recoverable file(s). Select any one to restore it.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            AppLog.Error("files.recovery.history_load_failed", ex);
            SummaryText.Text = "Could not read recovery history: " + ex.Message;
        }

        RestoreButton.IsEnabled = RecoveryGrid.SelectedItem is QuarantinedFile;
    }

    private void RecoveryGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        RestoreButton.IsEnabled = RecoveryGrid.SelectedItem is QuarantinedFile;

    private void Refresh_Click(object sender, RoutedEventArgs e) => LoadHistory();

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (RecoveryGrid.SelectedItem is not QuarantinedFile item)
            return;

        var answer = MessageBox.Show(
            this,
            $"Restore this file to its original location?\n\n{item.OriginalPath}\n\nSHADOW will not overwrite an existing file.",
            "Confirm file recovery",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            SafeFileOperationService.Restore(item);
            AppLog.Info("files.quarantine.restore_completed");
            LoadHistory();
            SummaryText.Text = "File restored successfully. " + SummaryText.Text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            AppLog.Error("files.quarantine.restore_failed", ex);
            MessageBox.Show(this, ex.Message, "Restore failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            LoadHistory();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}