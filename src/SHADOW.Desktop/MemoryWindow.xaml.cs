using System.Windows;

namespace SHADOW.Desktop;

public partial class MemoryWindow : Window
{
    private readonly MemoryStore _store = new();
    private long? _editingMemoryId;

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
        if (_editingMemoryId is not null)
        {
            await UpdateSelectedAsync();
            return;
        }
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
            ResetEditor();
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

    private void NewMemory_Click(object sender, RoutedEventArgs e)
    {
        ResetEditor();
        StatusText.Text = "Ready for a new memory. Nothing is saved until you select Add memory.";
    }

    private void MemoryList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (MemoryList.SelectedItem is not MemoryEntry entry)
        {
            _editingMemoryId = null;
            MemorySaveButton.Content = "Add memory";
            return;
        }
        _editingMemoryId = entry.Id;
        CategoryInput.Text = entry.Category;
        ContentInput.Text = entry.Content;
        MemorySaveButton.Content = "Update memory";
        StatusText.Text = "Editing selected memory. Save changes or clear the editor to add a new memory.";
    }

    private async void Update_Click(object sender, RoutedEventArgs e) => await UpdateSelectedAsync();

    private async Task UpdateSelectedAsync()
    {
        if (_editingMemoryId is not long id) return;
        try
        {
            var updated = await _store.UpdateAsync(id, CategoryInput.Text, ContentInput.Text);
            if (!updated)
            {
                StatusText.Text = "This memory no longer exists. Refresh the list and try again.";
                ResetEditor();
                await RefreshAsync(SearchInput.Text);
                return;
            }
            ResetEditor();
            await RefreshAsync(SearchInput.Text);
            StatusText.Text = "Memory updated locally.";
            AppLog.Info("memory.entry.updated");
        }
        catch (Exception ex)
        {
            AppLog.Error("memory.update.failed", ex);
            MessageBox.Show(this, ex.Message, "Could not update memory", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ResetEditor()
    {
        _editingMemoryId = null;
        MemoryList.SelectedItem = null;
        CategoryInput.Text = "General";
        ContentInput.Clear();
        MemorySaveButton.Content = "Add memory";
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
