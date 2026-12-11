namespace SHADOW.Desktop;

/// <summary>
/// Conservative guard for browser clicks. Generic click approval is not sufficient
/// authorization for purchases, payments, destructive actions, or external submissions.
/// </summary>
internal static class BrowserClickSafetyPolicy
{
    private static readonly string[] HighImpactTerms =
    [
        "buy", "purchase", "pay", "payment", "checkout", "place order", "order now",
        "delete", "remove", "erase", "destroy", "close account", "cancel subscription",
        "unsubscribe", "transfer", "withdraw", "send", "publish", "post", "submit",
        "confirm", "book now", "reserve now", "accept offer"
    ];

    public static bool TryGetBlockReason(
        string tagName,
        string type,
        string role,
        string ariaLabel,
        string title,
        string visibleText,
        string href,
        string formAction,
        out string reason)
    {
        var normalizedTag = (tagName ?? string.Empty).Trim().ToLowerInvariant();
        var normalizedType = (type ?? string.Empty).Trim().ToLowerInvariant();
        if ((normalizedTag == "button" && normalizedType == "submit") ||
            (normalizedTag == "input" && normalizedType is "submit" or "image"))
        {
            reason = "SHADOW blocked this form submission. Review the page and submit it yourself; sensitive or external actions need a separate explicit confirmation.";
            return true;
        }

        var description = string.Join(" ", role, ariaLabel, title, visibleText, href, formAction);
        if (HighImpactTerms.Any(term => description.Contains(term, StringComparison.OrdinalIgnoreCase)))
        {
            reason = "SHADOW blocked a potentially destructive, financial, or externally visible browser action. Complete it manually after reviewing the exact consequences.";
            return true;
        }

        reason = string.Empty;
        return false;
    }
}
