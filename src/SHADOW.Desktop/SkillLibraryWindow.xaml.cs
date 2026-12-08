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
        _ = LoadPracticeHistoryAsync(skill.Id);
    }

    private async Task LoadPracticeHistoryAsync(long skillId)
    {
        try
        {
            var reviews = await new SkillPracticeStore().SearchAsync(skillId, 30);
            PracticeHistoryList.ItemsSource = reviews.Select(review =>
                $"{review.CreatedUtc.ToLocalTime():yyyy-MM-dd HH:mm} | {review.Outcome.ToUpperInvariant()} | {review.Rating}/5\\n{review.Task}\\n{review.Feedback}").ToArray();
        }
        catch (Exception ex) { PracticeHistoryList.ItemsSource = new[] { "Could not load practice history: " + ex.Message }; }
    }

    private void CreatePracticePlan_Click(object sender, RoutedEventArgs e)
    {
        if (SkillList.SelectedItem is not LearnedSkill skill)
        {
            StatusText.Text = "Select a skill before creating a practice plan.";
            return;
        }
        try
        {
            var plan = SkillPracticePlanner.Create(skill);
            PracticePlanOutput.Text = plan.Task + Environment.NewLine + Environment.NewLine +
                "SUCCESS CRITERIA" + Environment.NewLine +
                string.Join(Environment.NewLine, plan.SuccessCriteria.Select((item, index) => $"{index + 1}. {item}")) +
                Environment.NewLine + Environment.NewLine + plan.ReviewGuidance;
            PracticeTaskInput.Text = plan.Task;
            StatusText.Text = "Practice plan prepared. It will not run or modify your project automatically.";
        }
        catch (Exception ex)
        {
            PracticePlanOutput.Text = "";
            StatusText.Text = "Could not create practice plan: " + ex.Message;
        }
    }

    private async void SavePractice_Click(object sender, RoutedEventArgs e)
    {
        if (SkillList.SelectedItem is not LearnedSkill skill)
        {
            StatusText.Text = "Select a skill before recording practice.";
            return;
        }
        var task = PracticeTaskInput.Text.Trim();
        var feedback = PracticeFeedbackInput.Text.Trim();
        if (task.Length == 0 || feedback.Length == 0)
        {
            StatusText.Text = "Enter both the task and feedback.";
            return;
        }
        var outcome = (PracticeOutcomeInput.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "success";
        var ratingText = (PracticeRatingInput.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "5";
        if (!int.TryParse(ratingText, out var rating))
        {
            StatusText.Text = "Choose a rating from 1 to 5.";
            return;
        }
        try
        {
            await new SkillPracticeStore().SaveAsync(skill.Id, task, outcome, rating, feedback);
            PracticeTaskInput.Clear();
            PracticeFeedbackInput.Clear();
            await LoadPracticeHistoryAsync(skill.Id);
            StatusText.Text = "Practice review saved. The original skill was not modified.";
        }
        catch (Exception ex) { StatusText.Text = "Could not save practice review: " + ex.Message; }
    }

    private void ClearDetails()
    {
        DetailName.Text = "Select a skill";
        PracticeHistoryList.ItemsSource = null;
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