namespace SHADOW.Desktop;

internal static class SpeechLanguageSupport
{
    public static bool IsRecognizerAvailable(string requestedCulture, IEnumerable<string> installedCultures) =>
        installedCultures.Any(culture => string.Equals(culture, requestedCulture, StringComparison.OrdinalIgnoreCase));

    public static bool IsVoiceAvailable(string requestedCulture, IEnumerable<string> installedCultures) =>
        installedCultures.Any(culture => string.Equals(culture, requestedCulture, StringComparison.OrdinalIgnoreCase));

    public static string ToTranscriptionLanguageCode(string speechCulture)
    {
        if (string.IsNullOrWhiteSpace(speechCulture))
            throw new ArgumentException("A speech culture is required.", nameof(speechCulture));

        try
        {
            var code = System.Globalization.CultureInfo.GetCultureInfo(speechCulture.Trim()).TwoLetterISOLanguageName;
            if (code.Length != 2 || code.Equals("iv", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The selected speech culture has no supported ISO-639-1 language code.", nameof(speechCulture));
            return code.ToLowerInvariant();
        }
        catch (System.Globalization.CultureNotFoundException ex)
        {
            throw new ArgumentException("The selected speech culture is not valid.", nameof(speechCulture), ex);
        }
    }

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
