namespace SHADOW.Desktop;

internal static class SpeechLanguageSupport
{
    public static bool IsRecognizerAvailable(string requestedCulture, IEnumerable<string> installedCultures) =>
        installedCultures.Any(culture => string.Equals(culture, requestedCulture, StringComparison.OrdinalIgnoreCase));

    public static bool IsVoiceAvailable(string requestedCulture, IEnumerable<string> installedCultures) =>
        installedCultures.Any(culture => string.Equals(culture, requestedCulture, StringComparison.OrdinalIgnoreCase));

    public static string ResolveVoiceCulture(string responseLanguage, string text)
    {
        if (!string.Equals(responseLanguage, "auto", StringComparison.OrdinalIgnoreCase))
            return responseLanguage;

        return text.Any(character =>
            character is >= '\u0600' and <= '\u06FF' or
            >= '\u0750' and <= '\u077F' or
            >= '\u08A0' and <= '\u08FF')
            ? "ur-PK"
            : "en-US";
    }
}
