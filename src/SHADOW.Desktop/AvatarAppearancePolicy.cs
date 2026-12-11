using System.Windows.Media;

namespace SHADOW.Desktop;

internal static class AvatarAppearancePolicy
{
    public static readonly Color DefaultAccent = Color.FromRgb(97, 217, 255);

    public static Color ResolveAccent(string? description)
    {
        var style = description?.Trim().ToLowerInvariant() ?? string.Empty;
        if (style.Contains("violet") || style.Contains("purple") || style.Contains("magenta"))
            return Color.FromRgb(179, 145, 255);
        if (style.Contains("emerald") || style.Contains("green") || style.Contains("teal"))
            return Color.FromRgb(103, 230, 178);
        if (style.Contains("gold") || style.Contains("amber") || style.Contains("warm"))
            return Color.FromRgb(255, 196, 107);
        if (style.Contains("crimson") || style.Contains("red") || style.Contains("ruby"))
            return Color.FromRgb(255, 120, 135);
        if (style.Contains("blue") || style.Contains("cyan") || style.Contains("holographic"))
            return DefaultAccent;
        return DefaultAccent;
    }
}
