using System.Globalization;

namespace SHADOW.Desktop;

internal static class SpeechLanguageSupport
{
    public static string ResolveTranscriptionLanguage(string recognitionCulture)
    {
        if (string.IsNullOrWhiteSpace(recognitionCulture))
            throw new ArgumentException("A speech-recognition language must be selected.", nameof(recognitionCulture));

        return CultureInfo.GetCultureInfo(recognitionCulture).TwoLetterISOLanguageName;
    }

    public static string BuildCloudTranscriptionConsentMessage(string recognitionCulture)
    {
        if (string.IsNullOrWhiteSpace(recognitionCulture))
            throw new ArgumentException("A speech-recognition language must be selected.", nameof(recognitionCulture));

        var culture = CultureInfo.GetCultureInfo(recognitionCulture);
        return $"SHADOW will record from the selected microphone. When you press Stop & transcribe, the recording will be sent over HTTPS to the AI provider configured in Settings for {culture.EnglishName} ({culture.Name}) transcription. The audio is not sent before you press Stop. Continue?";
    }

    public static bool IsRecognizerAvailable(string requestedCulture, IEnumerable<string> installedCultures) =>
        installedCultures.Any(culture => string.Equals(culture, requestedCulture, StringComparison.OrdinalIgnoreCase));

    public static bool IsVoiceAvailable(string requestedCulture, IEnumerable<string> installedCultures) =>
        installedCultures.Any(culture => string.Equals(culture, requestedCulture, StringComparison.OrdinalIgnoreCase));

    public static string ResolveVoiceCulture(string responseLanguage, string text)
    {
        if (!string.Equals(responseLanguage, "auto", StringComparison.OrdinalIgnoreCase))
            return responseLanguage;

        var containsUrduScript = text.Any(character =>
            character is >= '\u0600' and <= '\u06FF' or
            >= '\u0750' and <= '\u077F' or
            >= '\u08A0' and <= '\u08FF');
        if (containsUrduScript)
            return "ur-PK";

        // A small conservative vocabulary catches common Roman Urdu without
        // treating every Latin-script message as Urdu.
        var romanUrduWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "assalam", "alaikum", "mera", "meri", "mujhe", "aap", "ap", "tum",
            "kaise", "kaisay", "hai", "hain", "ho", "kya", "kyun", "kyu",
            "mein", "main", "karna", "karo", "karen", "chahiye", "theek",
            "shukriya", "madad", "samajh", "samajhna", "urdu", "zara",
            "acha", "achha", "nahi", "nahin", "haan", "han", "bolo", "batayein"
        };
        var romanUrduMatches = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(word => new string(word.Where(char.IsLetter).ToArray()))
            .Count(word => romanUrduWords.Contains(word));
        return romanUrduMatches >= 2 ? "ur-PK" : "en-US";
    }
}
