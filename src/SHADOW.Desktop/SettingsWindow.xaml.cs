using System;
using System.Windows;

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

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var baseUrl = ApiBaseUrlInput.Text.Trim().TrimEnd('/');
        var model = ModelInput.Text.Trim();

        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
        {
            StatusText.Text = "Enter a valid HTTPS API base URL, or a localhost URL for a local provider.";
            return;
        }

        if (string.IsNullOrWhiteSpace(model))
        {
            StatusText.Text = "Model name cannot be empty.";
            return;
        }

        try
        {
            AppSettingsStore.Save(new AppSettings
            {
                ApiBaseUrl = baseUrl,
                Model = model,
                SpeechRecognitionCulture = SpeechRecognitionCultureInput.SelectedValue?.ToString() ?? "ur-PK",
                ResponseLanguage = ResponseLanguageInput.SelectedValue?.ToString() ?? "ur-PK"
            });
            if (!string.IsNullOrWhiteSpace(ApiKeyInput.Password))
            {
                WindowsCredentialStore.Save(ApiKeyInput.Password);
                ApiKeyInput.Clear();
                KeyStatusText.Text = "API key securely saved in Windows Credential Manager.";
            }
            AppLog.Info("settings.saved", "provider configuration updated");
            StatusText.Text = "Settings saved. Close and reopen AI Chat to use the new configuration.";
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
