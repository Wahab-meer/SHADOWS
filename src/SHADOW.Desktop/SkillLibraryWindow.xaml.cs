using System.Windows;
using System.Windows.Controls;

namespace SHADOW.Desktop;

public partial class SkillLibraryWindow : Window
{
    private readonly SkillLibraryStore _store = new();

    public SkillLibraryWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadSkillsAsync();
    }

    private async Task LoadSkillsAsync(string query = "")
    {
        try
        {
            var skills = await _store.SearchAsync(query, limit: 100);
            SkillList.ItemsSource = skills;
            StatusText.Text = $"Showing {skills.Count} saved skill(s) • Stored locally on this PC.";
            if (skills.Count == 0) ClearDetails();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not load skills: " + ex.Message;
        }
    }

    private async void Search_Click(object sender, RoutedEventArgs e) =>
        await LoadSkillsAsync(SearchInput.Text.Trim());

    private async void ShowAll_Click(object sender, RoutedEventArgs e)
    {
        SearchInput.Clear();
        await LoadSkillsAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) =>
        await LoadSkillsAsync(SearchInput.Text.Trim());

    private void SkillList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SkillList.SelectedItem is not LearnedSkill skill)
        {
            ClearDetails();
            return;
        }

        DetailName.Text = skill.Name;
        DetailCategory.Text = skill.Category;
        DetailSource.Text = string.IsNullOrWhiteSpace(skill.Source) ? "No source recorded" : skill.Source;
        DetailSummary.Text = skill.Summary;
        DetailTechniques.Text = skill.Techniques;
        DetailExamples.Text = string.IsNullOrWhiteSpace(skill.Examples) ? "No examples saved" : skill.Examples;
        DetailDates.Text = $"Created (UTC): {skill.CreatedUtc:yyyy-MM-dd HH:mm}\nUpdated (UTC): {skill.UpdatedUtc:yyyy-MM-dd HH:mm}\nSkill ID: {skill.Id}";
    }

    private void ClearDetails()
    {
        DetailName.Text = "Select a skill";
        DetailCategory.Text = DetailSource.Text = DetailSummary.Text = DetailTechniques.Text = DetailExamples.Text = DetailDates.Text = "";
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (SkillList.SelectedItem is not LearnedSkill skill)
        {
            StatusText.Text = "Select a skill to delete.";
            return;
        }

        if (MessageBox.Show(this, $"Delete the saved skill '{skill.Name}'? This cannot be undone.",
            "Delete learned skill", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        try
        {
            await _store.DeleteAsync(skill.Id);
            await LoadSkillsAsync(SearchInput.Text.Trim());
            StatusText.Text = $"Deleted skill: {skill.Name}";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Delete failed: " + ex.Message;
        }
    }
}