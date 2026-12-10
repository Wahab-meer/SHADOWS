using System.Windows;

namespace SHADOW.Desktop;

public partial class SoulStudioWindow : Window
{
    private readonly SoulProfileStore _store = new();
    private bool _loading;

    public SoulStudioWindow()
    {
        InitializeComponent();
        RefreshProfiles(_store.GetActiveProfile().Id);
    }

    private void RefreshProfiles(string selectedId)
    {
        _loading = true;
        try
        {
            var profiles = _store.GetProfiles();
            ProfileSelector.ItemsSource = profiles;
            ProfileSelector.SelectedItem = profiles.FirstOrDefault(x => x.Id == selectedId)
                                           ?? profiles.FirstOrDefault();
            LoadSelectedProfile();
        }
        finally
        {
            _loading = false;
        }
    }

    private void ProfileSelector_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!_loading)
            LoadSelectedProfile();
    }

    private void LoadSelectedProfile()
    {
        if (ProfileSelector.SelectedItem is not SoulProfile profile)
            return;

        NameInput.Text = profile.Name;
        PersonalityInput.Text = profile.Personality;
        ResponseStyleInput.Text = profile.ResponseStyle;
        BehaviorRulesInput.Text = profile.BehaviorRules;
        AvatarStyleInput.Text = profile.AvatarStyle;
        VoiceInput.SelectedValue = profile.Voice;
        PreviewText.Text = SoulProfileStore.BuildSystemInstruction(profile);
        StatusText.Text = profile.Id == _store.GetActiveProfile().Id
            ? "This is the active character. Its personality and style are used in new AI chat requests."
            : "Previewing a saved character. Select Save & activate to use it in new AI chat requests.";
    }

    private void NewProfile_Click(object sender, RoutedEventArgs e)
    {
        var name = $"Character {_store.GetProfiles().Count}";
        try
        {
            var profile = _store.CreateProfile(name);
            RefreshProfiles(profile.Id);
            StatusText.Text = "New profile created. Edit its fields, then select Save & activate.";
        }
        catch (Exception ex)
        {
            AppLog.Error("soul.profile.create.failed", ex);
            StatusText.Text = "Could not create the profile: " + ex.Message;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (ProfileSelector.SelectedItem is not SoulProfile selected)
        {
            StatusText.Text = "Select a character profile first.";
            return;
        }

        try
        {
            var saved = _store.SaveProfile(new SoulProfile(
                selected.Id,
                NameInput.Text,
                PersonalityInput.Text,
                ResponseStyleInput.Text,
                BehaviorRulesInput.Text,
                AvatarStyleInput.Text,
                VoiceInput.SelectedValue?.ToString() ?? "default"));
            _store.SetActiveProfile(saved.Id);
            RefreshProfiles(saved.Id);
            StatusText.Text = $"'{saved.Name}' is saved and active. New chat requests will use this profile.";
            AppLog.Info("soul.profile.activated", $"profile={saved.Id}");
        }
        catch (Exception ex)
        {
            AppLog.Error("soul.profile.save.failed", ex);
            StatusText.Text = "Could not save the profile: " + ex.Message;
        }
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (ProfileSelector.SelectedItem is not SoulProfile selected)
            return;

        var choice = MessageBox.Show(
            this,
            $"Delete the character profile '{selected.Name}'? This cannot be undone.",
            "Delete character profile",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (choice != MessageBoxResult.Yes)
            return;

        try
        {
            _store.DeleteProfile(selected.Id);
            RefreshProfiles(_store.GetActiveProfile().Id);
            StatusText.Text = "Character profile deleted. The remaining active profile is unchanged or selected automatically.";
            AppLog.Info("soul.profile.deleted", $"profile={selected.Id}");
        }
        catch (Exception ex)
        {
            AppLog.Error("soul.profile.delete.failed", ex);
            StatusText.Text = "Could not delete the profile: " + ex.Message;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
