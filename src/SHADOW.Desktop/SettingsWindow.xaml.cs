using System;
using System.Windows;
using System.Speech.Recognition;
using System.Speech.Synthesis;

namespace SHADOW.Desktop;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        var settings = AppSettingsStore.Load();
        ApiBaseUrlInput.Text = settings.ApiBaseUrl;
        ModelInput.Text = settings.Model;
        SpeechRecognitionCultureInput.SelectedValue = settings.SpeechRecognitionCulture;
        ResponseLanguageInput.SelectedValue = settings.ResponseLanguage;
        EnableCloudSpeechInput.IsChecked = settings.EnableCloudSpeechRecognition;
        CloudSpeechModelInput.Text = settings.CloudSpeechModel;
        CloudSpeechSynthesisModelInput.Text = settings.CloudSpeechSynthesisModel;
        CloudSpeechVoiceInput.SelectedValue = settings.CloudSpeechVoice;
        RefreshSpeechAvailability(settings.SpeechRecognitionCulture, settings.ResponseLanguage);

        try
        {
            KeyStatusText.Text = string.IsNullOrEmpty(WindowsCredentialStore.Read())
                ? "No API key is saved in Windows Credential Manager."
                : "An API key is securely saved in Windows Credential Manager.";
        }
        catch (Exception ex)
        {
            KeyStatusText.Text = "Could not read saved key: " + ex.Message;
        }
    }


    private void RefreshSpeechAvailability(string inputCulture, string responseLanguage)
    {
        try
        {
            var recognizers = SpeechRecognitionEngine.InstalledRecognizers()
                .Select(item => item.Culture.Name).ToArray();
            if (string.Equals(inputCulture, "auto", StringComparison.OrdinalIgnoreCase))
            {
                SpeechInputAvailabilityText.Text = "Speech input: online automatic detection can recognize Urdu, Roman Urdu, English, and mixed speech. Local Windows recognition requires one specific installed language.";
            }
            else
            {
                var inputAvailable = SpeechLanguageSupport.IsRecognizerAvailable(inputCulture, recognizers);
                SpeechInputAvailabilityText.Text = inputAvailable
                    ? $"Speech input: {inputCulture} recognizer is installed."
                    : $"Speech input: {inputCulture} recognizer is NOT installed. Local voice transcription will not work in this language yet.";
            }
        }
        catch (Exception ex)
        {
            SpeechInputAvailabilityText.Text = "Speech input availability could not be checked: " + ex.Message;
        }

        try
        {
            using var synthesizer = new SpeechSynthesizer();
            var voices = synthesizer.GetInstalledVoices()
                .Where(item => item.Enabled)
                .Select(item => item.VoiceInfo.Culture.Name).ToArray();
            var voiceCulture = responseLanguage == "auto" ? "ur-PK" : responseLanguage;
            var available = SpeechLanguageSupport.IsVoiceAvailable(voiceCulture, voices);
            var localVoiceStatus = available
                ? $"Local Windows speech output: a {voiceCulture} voice is installed."
                : $"Local Windows speech output: no {voiceCulture} voice is installed.";
            var cloudSettings = AppSettingsStore.Load();
            var cloudVoiceStatus =
                $" Cloud speech output is configured to request model '{cloudSettings.CloudSpeechSynthesisModel}' " +
                $"with voice '{cloudSettings.CloudSpeechVoice}' from the selected provider. Provider and voice " +
                "compatibility are verified when you press Speak transcript.";
            SpeechOutputAvailabilityText.Text = localVoiceStatus + cloudVoiceStatus;
        }
        catch (Exception ex)
        {
            SpeechOutputAvailabilityText.Text = "Speech output availability could not be checked: " + ex.Message;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var baseUrl = ApiBaseUrlInput.Text.Trim().TrimEnd('/');
        var model = ModelInput.Text.Trim();
        var cloudSpeechModel = CloudSpeechModelInput.Text.Trim();

        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
        {
            StatusText.Text = "Enter a valid HTTPS API base URL, or a localhost URL for a local provider.";
            return;
        }

        if (string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(cloudSpeechModel))
        {
            StatusText.Text = "Both AI model names must be filled in.";
            return;
        }

        try
        {
            AppSettingsStore.Save(new AppSettings
            {
                ApiBaseUrl = baseUrl,
                Model = model,
                SpeechRecognitionCulture = SpeechRecognitionCultureInput.SelectedValue?.ToString() ?? "ur-PK",
                ResponseLanguage = ResponseLanguageInput.SelectedValue?.ToString() ?? "ur-PK",
                EnableCloudSpeechRecognition = EnableCloudSpeechInput.IsChecked == true,
                CloudSpeechModel = cloudSpeechModel,
                CloudSpeechSynthesisModel = CloudSpeechSynthesisModelInput.Text.Trim(),
                CloudSpeechVoice = CloudSpeechVoiceInput.SelectedValue?.ToString() ?? "alloy"
            });
            if (!string.IsNullOrWhiteSpace(ApiKeyInput.Password))
            {
                WindowsCredentialStore.Save(ApiKeyInput.Password);
                ApiKeyInput.Clear();
                KeyStatusText.Text = "API key securely saved in Windows Credential Manager.";
            }
            RefreshSpeechAvailability(
                SpeechRecognitionCultureInput.SelectedValue?.ToString() ?? "ur-PK",
                ResponseLanguageInput.SelectedValue?.ToString() ?? "ur-PK");
            AppLog.Info("settings.saved", "provider and language configuration updated");
            StatusText.Text = "Settings saved. Online speech recognition is " + (EnableCloudSpeechInput.IsChecked == true ? "enabled (audio is sent only after recording and confirmation)." : "disabled.") + " Close and reopen AI Chat to use other provider changes.";
        }
        catch (Exception ex)
        {
            AppLog.Error("settings.save.failed", ex);
            StatusText.Text = "Could not save settings: " + ex.Message;
        }
    }

    private void RemoveKey_Click(object sender, RoutedEventArgs e)
    {
        var choice = MessageBox.Show(
            this,
            "Remove SHADOW's saved API key from Windows Credential Manager?",
            "Remove API key",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (choice != MessageBoxResult.Yes)
            return;

        try
        {
            WindowsCredentialStore.Delete();
            AppLog.Info("settings.api_key.removed");
            ApiKeyInput.Clear();
            KeyStatusText.Text = "No API key is saved in Windows Credential Manager.";
            StatusText.Text = "Saved API key removed.";
        }
        catch (Exception ex)
        {
            AppLog.Error("settings.api_key.remove.failed", ex);
            StatusText.Text = "Could not remove API key: " + ex.Message;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
