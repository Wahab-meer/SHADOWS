using System.IO;
using System.Text.Json;

namespace SHADOW.Desktop;

internal sealed class AppSettings
{
    public string ApiBaseUrl { get; set; } = "https://api.openai.com/v1";
    public string Model { get; set; } = "gpt-4o-mini";
    public string SpeechRecognitionCulture { get; set; } = "ur-PK";
    public string ResponseLanguage { get; set; } = "ur-PK";
    public bool EnableCloudSpeechRecognition { get; set; }
    public string CloudSpeechModel { get; set; } = "gpt-4o-mini-transcribe";
    public string CloudSpeechSynthesisModel { get; set; } = "tts-1";
    public string CloudSpeechVoice { get; set; } = "alloy";
}

internal static class AppSettingsStore
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SHADOW",
        "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath))
                return new AppSettings();

            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath))
                   ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings)
    {
        var directory = Path.GetDirectoryName(FilePath)!;
        Directory.CreateDirectory(directory);
        var tempPath = FilePath + ".tmp";
        try
        {
            File.WriteAllText(tempPath, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tempPath, FilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }
}
