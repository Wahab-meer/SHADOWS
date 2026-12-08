using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace SHADOW.Desktop;

public partial class CourseLibraryWindow : Window
{
    private readonly CourseLessonStore _store = new();
    private CourseStudy? _selectedStudy;
    private CourseLesson? _selectedLesson;

    public CourseLibraryWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync(string query = "")
    {
        try
        {
            var studies = await _store.SearchStudiesAsync(query, 50);
            var lessons = await _store.SearchAsync(query, 50);
            StudyList.ItemsSource = studies;
            LessonList.ItemsSource = lessons;
            StatusText.Text = $"Loaded {studies.Count} course(s) and {lessons.Count} lesson excerpt(s). Stored locally.";
            if (studies.Count == 0) ClearStudy();
            if (lessons.Count == 0) ClearLesson();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not load course library: " + ex.Message;
        }
    }

    private async void Search_Click(object sender, RoutedEventArgs e) => await LoadAsync(SearchInput.Text.Trim());

    private async void ShowAll_Click(object sender, RoutedEventArgs e)
    {
        SearchInput.Clear();
        await LoadAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync(SearchInput.Text.Trim());

    private void StudyList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedStudy = StudyList.SelectedItem as CourseStudy;
        if (_selectedStudy is null) { ClearStudy(); return; }
        StudyTitle.Text = _selectedStudy.Title;
        StudyMeta.Text = $"{_selectedStudy.Platform} • {_selectedStudy.Status} • Updated UTC {_selectedStudy.UpdatedUtc:yyyy-MM-dd HH:mm}";
        StudyUrl.Text = _selectedStudy.SourceUrl;
        StudyNotes.Text = string.IsNullOrWhiteSpace(_selectedStudy.Notes) ? "No notes saved yet." : _selectedStudy.Notes;
        CheckpointInput.Text = _selectedStudy.LastCompletedSeconds.ToString(CultureInfo.InvariantCulture);
    }

    private void ClearStudy()
    {
        _selectedStudy = null;
        StudyTitle.Text = "Select a course";
        StudyMeta.Text = StudyUrl.Text = StudyNotes.Text = "";
        CheckpointInput.Text = "0";
    }

    private void LessonList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedLesson = LessonList.SelectedItem as CourseLesson;
        if (_selectedLesson is null) { ClearLesson(); return; }
        LessonTitle.Text = _selectedLesson.Title;
        LessonMeta.Text = $"{_selectedLesson.Platform} • {_selectedLesson.Section} • {_selectedLesson.StartSeconds}s–{_selectedLesson.EndSeconds}s";
        LessonUrl.Text = _selectedLesson.SourceUrl;
        LessonNotes.Text = string.IsNullOrWhiteSpace(_selectedLesson.Notes) ? "No notes saved." : _selectedLesson.Notes;
        LessonTranscript.Text = _selectedLesson.Transcript;
    }

    private void ClearLesson()
    {
        _selectedLesson = null;
        LessonTitle.Text = "Select a saved lesson excerpt";
        LessonMeta.Text = LessonUrl.Text = LessonNotes.Text = LessonTranscript.Text = "";
    }

    private void OpenCourse_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedStudy is null) { StatusText.Text = "Select a course first."; return; }
        OpenHttps(_selectedStudy.SourceUrl);
    }

    private void OpenLessonSource_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedLesson is null) { StatusText.Text = "Select a lesson excerpt first."; return; }
        OpenHttps(_selectedLesson.SourceUrl);
    }

    private void OpenHttps(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            StatusText.Text = "Blocked: source is not a valid HTTPS URL.";
            return;
        }
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) { StatusText.Text = "Could not open source: " + ex.Message; }
    }

    private void BrowseCaptions_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select an SRT or WebVTT caption file",
            Filter = "Caption files (*.srt;*.vtt)|*.srt;*.vtt|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) == true)
            CaptionPath.Text = dialog.FileName;
    }

    private async void ImportCaptions_Click(object sender, RoutedEventArgs e)
    {
        var title = ImportTitle.Text.Trim();
        var sourceUrl = ImportUrl.Text.Trim();
        var platform = ImportPlatform.Text.Trim();
        var filePath = CaptionPath.Text.Trim();
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(sourceUrl) ||
            string.IsNullOrWhiteSpace(platform) || string.IsNullOrWhiteSpace(filePath))
        {
            StatusText.Text = "Enter the course title, HTTPS source URL, platform, and select a caption file.";
            return;
        }

        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists || info.Length > 2_000_000)
                throw new ArgumentException("Caption file must exist and be no larger than 2 MB.");
            var content = await File.ReadAllTextAsync(filePath);
            var chunks = TranscriptImportService.Parse(content);
            var study = await _store.StartOrResumeAsync(title, sourceUrl, platform);
            var imported = 0;
            foreach (var chunk in chunks)
            {
                await _store.SaveAsync(title, sourceUrl, platform, chunk.Section, chunk.Text,
                    "Imported from " + Path.GetFileName(filePath), chunk.StartSeconds, chunk.EndSeconds);
                imported++;
            }

            await LoadAsync();
            StatusText.Text = $"Imported {imported} timestamped excerpt(s). Course checkpoint is at {study.LastCompletedSeconds} seconds.";
            LessonList.SelectedIndex = 0;
        }
        catch (Exception ex)
        {
            StatusText.Text = "Caption import failed: " + ex.Message;
        }
    }

    private async void SaveCheckpoint_Click(object sender, RoutedEventArgs e) => await UpdateSelectedAsync("active");
    private async void Pause_Click(object sender, RoutedEventArgs e) => await UpdateSelectedAsync("paused");
    private async void Complete_Click(object sender, RoutedEventArgs e) => await UpdateSelectedAsync("completed");

    private async Task UpdateSelectedAsync(string status)
    {
        if (_selectedStudy is null) { StatusText.Text = "Select a course first."; return; }
        if (!int.TryParse(CheckpointInput.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) ||
            seconds < 0 || seconds > 86400)
        {
            StatusText.Text = "Checkpoint must be a whole number from 0 to 86400 seconds.";
            return;
        }
        try
        {
            var updated = await _store.UpdateProgressAsync(_selectedStudy.Id, seconds, status, _selectedStudy.Notes);
            await LoadAsync(SearchInput.Text.Trim());
            var refreshed = (StudyList.ItemsSource as IReadOnlyList<CourseStudy>)?.FirstOrDefault(x => x.Id == updated.Id);
            if (refreshed is not null) StudyList.SelectedItem = refreshed;
            StatusText.Text = $"Saved {status} checkpoint at {updated.LastCompletedSeconds} seconds. Progress never moves backwards.";
        }
        catch (Exception ex) { StatusText.Text = "Could not save checkpoint: " + ex.Message; }
    }
}