namespace SHADOW.Desktop;

internal static class BrowserHumanHandoffPolicy
{
    public static string NormalizeReason(string reason) =>
        (reason ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "captcha" => "CAPTCHA or visual verification",
            "otp" => "one-time verification code",
            "payment" => "payment or purchase confirmation",
            _ => throw new ArgumentException(
                "Choose captcha, otp, or payment as the handoff reason.",
                nameof(reason))
        };
}
