using System.Windows;

namespace SHADOW.Desktop;

public partial class MemoryWindow : Window
{
    private readonly MemoryStore _store = new();

    public MemoryWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await RefreshAsync();
    }

    private async Task RefreshAsync(string? searchTerm = null)
    {
        try
        {
            MemoryList.ItemsSource = await _store.ListAsync(searchTerm);
            var term = searchTerm?.Trim();
            StatusText.Text = string.IsNullOrWhiteSpace(term)
                ? $"Loaded {MemoryList.Items.Count} local memories"
                : $"Found {MemoryList.Items.Count} memories for “{term}”";
        }
        catch (Exception ex)
        {
            AppLog.Error("memory.list.failed", ex);
            StatusText.Text = "Could not load local memories. See diagnostic log.";
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var content = ContentInput.Text.Trim();
            if (content.Length == 0)
            {
                MessageBox.Show(this, "Write the information you want to save first.", "Memory",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            await _store.AddAsync(CategoryInput.Text, content);
            ContentInput.Clear();
            await RefreshAsync(SearchInput.Text);
            StatusText.Text = "Memory saved locally.";
            AppLog.Info("memory.entry.added");
        }
        catch (Exception ex)
        {
            AppLog.Error("memory.add.failed", ex);
            MessageBox.Show(this, ex.Message, "Could not save memory", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (MemoryList.SelectedItem is not MemoryEntry entry) return;
        var answer = MessageBox.Show(this, "Delete the selected memory permanently from this PC?",
            "Confirm memory deletion", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;
        try
        {
            await _store.DeleteAsync(entry.Id);
            await RefreshAsync(SearchInput.Text);
            StatusText.Text = "Selected memory deleted.";
            AppLog.Info("memory.entry.deleted");
        }
        catch (Exception ex)
        {
            AppLog.Error("memory.delete.failed", ex);
            StatusText.Text = "Could not delete the selected memory.";
        }
    }

    private async void Search_Click(object sender, RoutedEventArgs e) =>
        await RefreshAsync(SearchInput.Text);

    private async void ShowAll_Click(object sender, RoutedEventArgs e)
    {
        SearchInput.Clear();
        await RefreshAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) =>
        await RefreshAsync(SearchInput.Text);
}
