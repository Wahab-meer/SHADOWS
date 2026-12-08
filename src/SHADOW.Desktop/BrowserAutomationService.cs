using System.Net;
using Microsoft.Playwright;

namespace SHADOW.Desktop;

/// <summary>
/// A shared, visible Chromium session for explicitly approved browser actions.
/// Each tool action is scoped to HTTPS pages; login, payment, CAPTCHA and OTP handling are not automated.
/// </summary>
internal sealed class BrowserAutomationService
{
    private static readonly Lazy<BrowserAutomationService> SharedInstance = new(() => new BrowserAutomationService());
    public static BrowserAutomationService Shared => SharedInstance.Value;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private IPlaywright? _playwright;
    private IBrowser? _browser;
    private IPage? _page;

    private BrowserAutomationService() { }

    public async Task<string> NavigateAsync(string rawUrl)
    {
        var uri = await ValidatePublicHttpsAsync(rawUrl);
        await _gate.WaitAsync();
        try
        {
            await EnsurePageAsync();
            await _page!.GotoAsync(uri.AbsoluteUri, new PageGotoOptions
            {
                WaitUntil = WaitUntil.DOMContentLoaded,
                Timeout = 25000
            });
            var title = await _page.TitleAsync();
            return $"Opened: {uri.GetLeftPart(UriPartial.Authority)}{Environment.NewLine}Page title: {Limit(title, 200)}";
        }
        finally { _gate.Release(); }
    }

    public async Task<string> ReadPageTextAsync()
    {
        await _gate.WaitAsync();
        try
        {
            EnsureActivePage();
            var text = await _page!.Locator("body").InnerTextAsync(new LocatorInnerTextOptions { Timeout = 10000 });
            return Limit(text, 8000);
        }
        finally { _gate.Release(); }
    }

    public async Task<string> ClickAsync(string selector)
    {
        if (string.IsNullOrWhiteSpace(selector) || selector.Length > 300)
            throw new ArgumentException("Provide a CSS selector between 1 and 300 characters.");
        await _gate.WaitAsync();
        try
        {
            EnsureActivePage();
            var locator = _page!.Locator(selector);
            var count = await locator.CountAsync();
            if (count != 1)
                throw new ArgumentException($"Selector must match exactly one element; it matched {count}.");
            await locator.ClickAsync(new LocatorClickOptions { Timeout = 10000 });
            return "Clicked the single matching element. Review the visible browser page to confirm the result.";
        }
        finally { _gate.Release(); }
    }

    private async Task EnsurePageAsync()
    {
        if (_page is { IsClosed: false }) return;
        if (_browser is null || !_browser.IsConnected)
        {
            _playwright ??= await Playwright.CreateAsync();
            try
            {
                _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
                {
                    Headless = false,
                    Args = ["--disable-background-networking"]
                });
            }
            catch (PlaywrightException ex) when (ex.Message.Contains("Executable doesn't exist", StringComparison.OrdinalIgnoreCase))
            {
                var exitCode = await Task.Run(() => Microsoft.Playwright.Program.Main(["install", "chromium"]));
                if (exitCode != 0)
                    throw new InvalidOperationException("Chromium installation failed. Check internet access and retry.");
                _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = false });
            }
        }

        var context = await _browser.NewContextAsync(new BrowserNewContextOptions
        {
            AcceptDownloads = false,
            IgnoreHTTPSErrors = false
        });
        _page = await context.NewPageAsync();
        _page.SetDefaultTimeout(10000);
    }

    private void EnsureActivePage()
    {
        if (_page is null || _page.IsClosed)
            throw new InvalidOperationException("No active SHADOW browser page. Navigate to an HTTPS website first.");
    }

    private static async Task<Uri> ValidatePublicHttpsAsync(string rawUrl)
    {
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrWhiteSpace(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo))
            throw new ArgumentException("Browser automation accepts only valid HTTPS URLs without embedded credentials.");

        if (uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Localhost and local-network destinations are blocked.");

        if (IPAddress.TryParse(uri.Host, out var address) && IsNonPublic(address))
            throw new ArgumentException("Private or loopback IP destinations are blocked.");

        if (!IPAddress.TryParse(uri.Host, out _))
        {
            var addresses = await Dns.GetHostAddressesAsync(uri.Host);
            if (addresses.Length == 0 || addresses.Any(IsNonPublic))
                throw new ArgumentException("The destination does not resolve exclusively to public IP addresses.");
        }
        return uri;
    }

    private static bool IsNonPublic(IPAddress address)
    {
        if (IPAddress.IsLoopback(address) || address.IsIPv6LinkLocal || address.IsIPv6SiteLocal)
            return true;
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return b[0] == 10 || b[0] == 127 || b[0] == 0 ||
                   (b[0] == 169 && b[1] == 254) ||
                   (b[0] == 172 && b[1] is >= 16 and <= 31) ||
                   (b[0] == 192 && b[1] == 168) ||
                   (b[0] == 100 && b[1] is >= 64 and <= 127);
        }
        return address.IsIPv6UniqueLocal;
    }

    private static string Limit(string value, int max) =>
        value.Length <= max ? value : value[..max] + Environment.NewLine + "[content truncated]";
}
