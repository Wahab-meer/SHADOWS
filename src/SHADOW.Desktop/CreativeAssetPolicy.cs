using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace SHADOW.Desktop;

internal static class CreativeAssetPolicy
{
    private const int MaximumSvgCharacters = 128 * 1024;
    private const int MaximumElements = 5000;
    private static readonly XNamespace SvgNamespace = "http://www.w3.org/2000/svg";
    private static readonly Regex FragmentUrl = new(
        @"url\(\s*#[A-Za-z0-9_.:-]+\s*\)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly HashSet<string> BlockedElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "foreignObject", "iframe", "object", "embed", "image", "feImage",
        "audio", "video", "animate", "animateMotion", "animateTransform", "set"
    };

    public static string ValidateSvg(string? svg)
    {
        if (string.IsNullOrWhiteSpace(svg))
            throw new ArgumentException("SVG content is required.", nameof(svg));
        if (svg.Length > MaximumSvgCharacters)
            throw new ArgumentException("SVG content exceeds the 128 KB limit.", nameof(svg));

        XDocument document;
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaximumSvgCharacters
            };
            using var input = new StringReader(svg);
            using var reader = XmlReader.Create(input, settings);
            document = XDocument.Load(reader, LoadOptions.None);
        }
        catch (XmlException ex)
        {
            throw new ArgumentException("SVG content must be well-formed XML without a DTD.", nameof(svg), ex);
        }

        if (document.Nodes().Any(node => node is XProcessingInstruction))
            throw new ArgumentException("SVG processing instructions are not allowed.", nameof(svg));

        var root = document.Root;
        if (root is null || root.Name != SvgNamespace + "svg")
            throw new ArgumentException("The document root must be an SVG element in the standard SVG namespace.", nameof(svg));

        var elements = root.DescendantsAndSelf().ToArray();
        if (elements.Length > MaximumElements)
            throw new ArgumentException("SVG content contains too many elements.", nameof(svg));

        foreach (var element in elements)
        {
            if (element.Name.Namespace != SvgNamespace || BlockedElements.Contains(element.Name.LocalName))
                throw new ArgumentException($"SVG element '{element.Name.LocalName}' is not allowed.", nameof(svg));

            if (element.Name.LocalName.Equals("style", StringComparison.OrdinalIgnoreCase))
                ValidateActiveContent("style", element.Value);

            foreach (var attribute in element.Attributes())
            {
                if (attribute.IsNamespaceDeclaration) continue;

                var name = attribute.Name.LocalName;
                var value = attribute.Value.Trim();
                if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase) && name.Length > 2)
                    throw new ArgumentException("SVG event-handler attributes are not allowed.", nameof(svg));

                if (name.Equals("href", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("src", StringComparison.OrdinalIgnoreCase))
                {
                    if (!value.StartsWith('#'))
                        throw new ArgumentException("SVG references must point to an internal fragment; external resources are blocked.", nameof(svg));
                }

                ValidateActiveContent(name, value);
            }
        }

        ValidateRootDimensions(root);
        return svg.Trim();
    }

    private static void ValidateActiveContent(string location, string value)
    {
        var decoded = Uri.UnescapeDataString(value);
        foreach (var token in new[] { "javascript:", "vbscript:", "data:", "http://", "https://", "file://", "ftp://", "@import", "expression(" })
        {
            if (decoded.Contains(token, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"SVG {location} contains active or external content ('{token}').");
        }

        var withoutInternalUrls = FragmentUrl.Replace(decoded, string.Empty);
        if (withoutInternalUrls.Contains("url(", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"SVG {location} contains an external or invalid URL reference.");
    }

    private static void ValidateRootDimensions(XElement root)
    {
        foreach (var name in new[] { "width", "height" })
        {
            var value = (string?)root.Attribute(name);
            if (value is not null && !IsSafeDimension(value))
                throw new ArgumentException($"SVG {name} must be a positive pixel value or percentage no larger than 8192 pixels / 1000 percent.");
        }

        var viewBox = (string?)root.Attribute("viewBox");
        if (viewBox is null) return;
        var parts = viewBox.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 4 ||
            !parts.All(part => double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)) ||
            !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var width) ||
            !double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var height) ||
            width <= 0 || height <= 0 || width > 8192 || height > 8192)
            throw new ArgumentException("SVG viewBox must contain four finite values with positive dimensions no larger than 8192.");
    }

    private static bool IsSafeDimension(string raw)
    {
        var value = raw.Trim();
        var isPercent = value.EndsWith('%');
        if (isPercent) value = value[..^1];
        else if (value.EndsWith("px", StringComparison.OrdinalIgnoreCase)) value = value[..^2].Trim();

        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
               double.IsFinite(number) && number > 0 && number <= (isPercent ? 1000 : 8192);
    }
}
