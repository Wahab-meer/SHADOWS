using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace SHADOW.Desktop;

public partial class FilesWindow : Window
{
    private static readonly HashSet<string> PreviewExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".json", ".xml", ".csv", ".log", ".cs", ".py",
        ".html", ".htm", ".css", ".js", ".yml", ".yaml", ".ini", ".config", ".pdf", ".docx"
    };

    private readonly FileSearchService _searchService = new();
    private CancellationTokenSource? _searchCts;
    private FileSearchResult? _selectedFile;
    private QuarantinedFile? _lastQuarantinedFile;

    public FilesWindow()
    {
        InitializeComponent();
        RootFolderInput.Text = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        RefreshUndoState();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose a folder for local file search",
            InitialDirectory = Directory.Exists(RootFolderInput.Text)
                ? RootFolderInput.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };

        if (dialog.ShowDialog(this) == true)
        {
            RootFolderInput.Text = dialog.FolderName;
            RefreshUndoState();
        }
    }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        var root = RootFolderInput.Text.Trim();
        if (!Directory.Exists(root))
        {
            StatusText.Text = "Choose an existing folder first.";
            return;
        }

        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var token = _searchCts.Token;

        SearchButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        ResultsGrid.ItemsSource = null;
        PreviewTextBox.Clear();
        SelectedPathText.Text = "Searching…";
        _selectedFile = null;
        QuarantineButton.IsEnabled = false;
        StatusText.Text = string.IsNullOrWhiteSpace(ContentFilterInput.Text)
            ? "Searching file names locally (maximum 500 results)…"
            : "Searching names and supported text contents locally (bounded file sizes)…";
        AppLog.Info("files.search.started");

        try
        {
            var results = await _searchService.SearchAsync(root, NameFilterInput.Text.Trim(), ContentFilterInput.Text.Trim(), token);
            ResultsGrid.ItemsSource = results;
            StatusText.Text = results.Count == 500
                ? "Showing the first 500 matches. Narrow the file name filter for more specific results."
                : $"Search complete • {results.Count} file(s) found.";
            AppLog.Info("files.search.completed", $"results={results.Count}");
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Search cancelled.";
            AppLog.Info("files.search.cancelled");
        }
        catch (Exception ex)
        {
            AppLog.Error("files.search.failed", ex);
            StatusText.Text = "Search failed: " + ex.Message;
        }
        finally
        {
            SearchButton.IsEnabled = true;
            CancelButton.IsEnabled = false;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _searchCts?.Cancel();

    private void RefreshUndoState()
    {
        try
        {
            UndoButton.IsEnabled = Directory.Exists(RootFolderInput.Text) &&
                SafeFileOperationService.ListQuarantinedFilesRecursive(RootFolderInput.Text).Count > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            UndoButton.IsEnabled = false;
            AppLog.Error("files.quarantine.history_load_failed", ex);
        }
    }

    private async void ResultsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ResultsGrid.SelectedItem is not FileSearchResult selected)
        {
            _selectedFile = null;
            QuarantineButton.IsEnabled = false;
            return;
        }

        _selectedFile = selected;
        SelectedPathText.Text = selected.FullPath;
        PreviewTextBox.Clear();
        QuarantineButton.IsEnabled = true;

        var extension = Path.GetExtension(selected.FullPath);
        if (!PreviewExtensions.Contains(extension))
        {
            PreviewTextBox.Text = "Preview is available for common text files only. Use Open file to view this file in its normal Windows application.";
            return;
        }

        var isDocument = extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase) ||
                         extension.Equals(".docx", StringComparison.OrdinalIgnoreCase);
        var previewLimit = isDocument ? 10_000_000L : 1_000_000L;
        if (selected.SizeBytes > previewLimit)
        {
            PreviewTextBox.Text = isDocument
                ? "This document is larger than 10 MB. Open it in its normal application instead of previewing it here."
                : "This file is larger than 1 MB. Open it in its normal application instead of previewing it here.";
            return;
        }

        try
        {
            if (isDocument)
            {
                var extracted = await Task.Run(() => DocumentTextExtractor.Extract(selected.FullPath));
                PreviewTextBox.Text = extracted.Text.Length == 0
                    ? extracted.Note
                    : extracted.Note + Environment.NewLine + Environment.NewLine + extracted.Text;
            }
            else
            {
                PreviewTextBox.Text = await File.ReadAllTextAsync(selected.FullPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   InvalidDataException or FormatException or ArgumentException)
        {
            AppLog.Error("files.preview.failed", ex);
            PreviewTextBox.Text = "This file cannot be previewed: " + ex.Message;
        }
    }

    private void Quarantine_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFile is null) return;

        var answer = MessageBox.Show(
            this,
            $"Move this file into a recoverable SHADOW folder?\n\n{_selectedFile.FullPath}\n\nThe file will not be permanently deleted. You can restore it later from the selected folder’s SHADOW history.",
            "Confirm safe file move",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (answer != MessageBoxResult.Yes) return;

        try
        {
            _lastQuarantinedFile = SafeFileOperationService.MoveToQuarantine(_selectedFile.FullPath);
            UndoButton.IsEnabled = true;
            QuarantineButton.IsEnabled = false;
            StatusText.Text = "File moved safely. Its recovery record is saved in the folder’s SHADOW history.";
            AppLog.Info("files.quarantine.completed");
            Search_Click(sender, e);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            AppLog.Error("files.quarantine.failed", ex);
            StatusText.Text = "File was not moved: " + ex.Message;
        }
    }

    private void RecoveryHistory_Click(object sender, RoutedEventArgs e)
    {
        var root = RootFolderInput.Text.Trim();
        if (!Directory.Exists(root))
        {
            StatusText.Text = "Choose an existing folder before opening recovery history.";
            return;
        }

        var recovery = new FileRecoveryWindow(root) { Owner = this };
        recovery.ShowDialog();
        RefreshUndoState();
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var item = _lastQuarantinedFile ?? SafeFileOperationService.ListQuarantinedFilesRecursive(RootFolderInput.Text.Trim()).FirstOrDefault();
            if (item is null)
            {
                StatusText.Text = "No recoverable SHADOW history was found in the selected folder or its subfolders.";
                UndoButton.IsEnabled = false;
                return;
            }
            SafeFileOperationService.Restore(item);
            _lastQuarantinedFile = null;
            UndoButton.IsEnabled = SafeFileOperationService.ListQuarantinedFilesRecursive(RootFolderInput.Text.Trim()).Count > 0;
            StatusText.Text = "File restored to its original location. Nested folder history was searched.";
            AppLog.Info("files.quarantine.undo_completed");
            Search_Click(sender, e);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            AppLog.Error("files.quarantine.undo_failed", ex);
            StatusText.Text = "Undo could not be completed: " + ex.Message;
        }
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFile is null) return;
        try
        {
            var extension = Path.GetExtension(_selectedFile.FullPath);
            var executableExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".exe", ".msi", ".bat", ".cmd", ".ps1", ".com", ".scr"
            };

            if (executableExtensions.Contains(extension) &&
                MessageBox.Show(this,
                    "This file can run a program or script. Do you trust this file and want to open it?",
                    "Confirm executable file", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            Process.Start(new ProcessStartInfo(_selectedFile.FullPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("files.open_file.failed", ex);
            StatusText.Text = "Could not open file: " + ex.Message;
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFile is null) return;
        try
        {
            Process.Start(new ProcessStartInfo(_selectedFile.Folder) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("files.open_folder.failed", ex);
            StatusText.Text = "Could not open folder: " + ex.Message;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        base.OnClosed(e);
    }
}
