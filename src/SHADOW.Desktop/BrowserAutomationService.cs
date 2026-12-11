using System.Net;
using System.IO;
using System.Net.Sockets;
using Microsoft.Playwright;

namespace SHADOW.Desktop;

/// <summary>
/// Permission-gated automation across Playwright engines and compatible installed browsers.
/// Every network navigation is revalidated, including redirects and subresources.
/// </summary>
internal sealed class BrowserAutomationService
{
    private static readonly Lazy<BrowserAutomationService> SharedInstance = new(() => new BrowserAutomationService());
    public static BrowserAutomationService Shared => SharedInstance.Value;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private IPlaywright? _playwright;
    private IBrowser? _browser;
    private IBrowserContext? _context;
    private IPage? _page;
    private string? _activeBrowser;

    private BrowserAutomationService() { }

    public static IReadOnlyList<string> GetSupportedBrowsers() =>
        ["auto", "chrome", "edge", "firefox", "chromium", "brave", "opera", "vivaldi", "webkit"];

    public async Task<string> NavigateAsync(string rawUrl, string browser = "auto", CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var uri = await ValidatePublicWebAsync(rawUrl);
        browser = NormalizeBrowser(browser);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await EnsurePageAsync(browser);
            var page = _page!;
            return await RunPageActionAsync(page, async () =>
            {
                await page.GotoAsync(uri.AbsoluteUri, new PageGotoOptions
                {
                    WaitUntil = WaitUntilState.DOMContentLoaded,
                    Timeout = 25000
                });
                var title = await page.TitleAsync();
                return $"Opened in {DisplayBrowser(browser)}: {uri.GetLeftPart(UriPartial.Authority)}{Environment.NewLine}Page title: {Limit(title, 200)}";
            }, cancellationToken);
        }
        finally { _gate.Release(); }
    }

    public async Task<string> ReadPageTextAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            EnsureActivePage();
            var page = _page!;
            return await RunPageActionAsync(page, async () =>
            {
                var text = await page.Locator("body").InnerTextAsync(new LocatorInnerTextOptions { Timeout = 10000 });
                return $"Browser: {DisplayBrowser(_activeBrowser ?? "chromium")}{Environment.NewLine}{Limit(text, 8000)}";
            }, cancellationToken);
        }
        finally { _gate.Release(); }
    }

    public async Task<string> ClickAsync(string selector, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(selector) || selector.Length > 300)
            throw new ArgumentException("Provide a CSS selector between 1 and 300 characters.");
        await _gate.WaitAsync(cancellationToken);
        try
        {
            EnsureActivePage();
            var page = _page!;
            return await RunPageActionAsync(page, async () =>
            {
                var locator = page.Locator(selector);
                var count = await locator.CountAsync();
                if (count != 1)
                    throw new ArgumentException($"Selector must match exactly one element; it matched {count}.");

                var targetJson = await locator.EvaluateAsync<string>("el => { const target = el.closest('button,a,[role=button],[role=link],input[type=submit],input[type=image]') || el; const form = target.form || null; return JSON.stringify({ tagName: target.tagName.toLowerCase(), type: target.getAttribute('type') || '', role: target.getAttribute('role') || '', ariaLabel: target.getAttribute('aria-label') || '', title: target.getAttribute('title') || '', text: target.innerText || target.value || '', href: target.getAttribute('href') || '', formAction: target.getAttribute('formaction') || (form ? form.getAttribute('action') : '') || '' }); }");
                using var targetDocument = System.Text.Json.JsonDocument.Parse(targetJson);
                var target = targetDocument.RootElement;
                string Field(string name) => target.TryGetProperty(name, out var value) ? value.GetString() ?? string.Empty : string.Empty;
                if (BrowserClickSafetyPolicy.TryGetBlockReason(
                    Field("tagName"), Field("type"), Field("role"), Field("ariaLabel"),
                    Field("title"), Field("text"), Field("href"), Field("formAction"), out var reason))
                    throw new InvalidOperationException(reason);

                await locator.ClickAsync(new LocatorClickOptions { Timeout = 10000 });
                return "Clicked the single matching low-risk element. Review the visible browser page to confirm the result.";
            }, cancellationToken);
        }
        finally { _gate.Release(); }
    }

    public async Task<string> WaitForSelectorAsync(string selector, int timeoutMs = 10000, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(selector) || selector.Length > 300)
            throw new ArgumentException("Provide a CSS selector between 1 and 300 characters.");
        if (timeoutMs is < 500 or > 20000)
            throw new ArgumentOutOfRangeException(nameof(timeoutMs), "Wait timeout must be between 500 and 20000 milliseconds.");
        await _gate.WaitAsync(cancellationToken);
        try
        {
            EnsureActivePage();
            var page = _page!;
            return await RunPageActionAsync(page, async () =>
            {
                var locator = page.Locator(selector);
                var count = await locator.CountAsync();
                if (count != 1)
                    throw new ArgumentException($"Selector must match exactly one element; it matched {count}.");
                await locator.WaitForAsync(new LocatorWaitForOptions
                {
                    State = WaitForSelectorState.Visible,
                    Timeout = timeoutMs
                });
                return $"Verified that one matching element is visible: {selector}";
            }, cancellationToken);
        }
        finally { _gate.Release(); }
    }

    public async Task<string> FillAsync(string selector, string value, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(selector) || selector.Length > 300)
            throw new ArgumentException("Provide a CSS selector between 1 and 300 characters.");
        if (value is null || value.Length > 2000)
            throw new ArgumentException("Form value must be 2000 characters or fewer.");

        await _gate.WaitAsync(cancellationToken);
        try
        {
            EnsureActivePage();
            var page = _page!;
            return await RunPageActionAsync(page, async () =>
            {
            var locator = page.Locator(selector);
            var count = await locator.CountAsync();
            if (count != 1)
                throw new ArgumentException($"Selector must match exactly one field; it matched {count}.");

            var type = (await locator.GetAttributeAsync("type") ?? "text").Trim().ToLowerInvariant();
            var tagName = await locator.EvaluateAsync<string>("el => el.tagName.toLowerCase()");
            var name = await locator.GetAttributeAsync("name") ?? string.Empty;
            var id = await locator.GetAttributeAsync("id") ?? string.Empty;
            var placeholder = await locator.GetAttributeAsync("placeholder") ?? string.Empty;
            var label = await locator.GetAttributeAsync("aria-label") ?? string.Empty;
            var autocomplete = await locator.GetAttributeAsync("autocomplete") ?? string.Empty;
            var associatedLabels = await locator.EvaluateAsync<string>(
                "el => el.labels ? Array.from(el.labels).map(label => label.innerText).join(' ') : ''");
            var fieldDescription = string.Join(" ", type, name, id, placeholder, label, autocomplete, associatedLabels);
            var isContentEditable = string.Equals(await locator.GetAttributeAsync("contenteditable"), "true", StringComparison.OrdinalIgnoreCase);
            var supportedInputType = type is "text" or "email" or "search" or "tel" or "url" or "number";
            if (!((tagName == "input" && supportedInputType) || tagName == "textarea" || isContentEditable))
                throw new ArgumentException("Only ordinary text, email, search, telephone, URL, number, textarea, and contenteditable fields can be filled.");
            if (new[] { "password", "passcode", "secret", "otp", "one-time", "verification", "security code",
                        "credit card", "card number", "cc-number", "cc-csc", "cvv", "cvc", "bank account",
                        "routing number", "social security", "ssn", "current-password", "new-password", "one-time-code" }
                .Any(term => fieldDescription.Contains(term, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("This field appears to request a password, verification code, payment, or sensitive identity/banking detail. Enter it yourself.");

            if (!await locator.IsEditableAsync())
                throw new ArgumentException("The selected field is not editable.");
            await locator.FillAsync(value, new LocatorFillOptions { Timeout = 10000 });
            return "Filled one approved text field. SHADOW did not submit the form; review it and approve a separate click if needed.";
            }, cancellationToken);
        }
        finally { _gate.Release(); }
    }

    public async Task<string> NewTabAsync(string? rawUrl = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var uri = string.IsNullOrWhiteSpace(rawUrl) ? null : await ValidatePublicWebAsync(rawUrl);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_context is null || _browser is null || _browser.IsConnected == false)
                await EnsurePageAsync(_activeBrowser ?? "auto");
            var page = await _context!.NewPageAsync();
            page.SetDefaultTimeout(10000);
            _page = page;
            if (uri is not null)
                return await RunPageActionAsync(page, async () =>
                {
                    await page.GotoAsync(uri.AbsoluteUri, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 25000 });
                    return $"Opened browser tab {_context!.Pages.ToList().IndexOf(page) + 1}: {uri.GetLeftPart(UriPartial.Authority)}";
                }, cancellationToken);
            return $"Opened browser tab {_context!.Pages.ToList().IndexOf(page) + 1} (blank).";
        }
        finally { _gate.Release(); }
    }

    public async Task<string> ListTabsAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_context is null || _context.Pages.Count == 0)
                return "No SHADOW browser tabs are open.";
            var pages = _context.Pages;
            var lines = new List<string>();
            for (var i = 0; i < pages.Count; i++)
            {
                var page = pages[i];
                var title = page.IsClosed ? "[closed]" : Limit(await page.TitleAsync(), 100);
                var url = page.IsClosed ? string.Empty : Limit(page.Url, 180);
                lines.Add($"{(ReferenceEquals(page, _page) ? "*" : " ")}{i + 1}. {title} | {url}");
            }
            return "Browser tabs (* = active):" + Environment.NewLine + string.Join(Environment.NewLine, lines);
        }
        finally { _gate.Release(); }
    }

    public async Task<string> SwitchTabAsync(int index, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var pages = _context?.Pages;
            if (pages is null || index < 1 || index > pages.Count)
                throw new ArgumentOutOfRangeException(nameof(index), "Tab number is outside the open tab range.");
            var page = pages[index - 1];
            if (page.IsClosed)
                throw new InvalidOperationException("That browser tab is already closed.");
            _page = page;
            await page.BringToFrontAsync();
            return $"Switched to tab {index}: {Limit(await page.TitleAsync(), 120)} | {Limit(page.Url, 180)}";
        }
        finally { _gate.Release(); }
    }

    public async Task<string> CloseTabAsync(int index, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var pages = _context?.Pages;
            if (pages is null || index < 1 || index > pages.Count)
                throw new ArgumentOutOfRangeException(nameof(index), "Tab number is outside the open tab range.");
            if (pages.Count <= 1)
                throw new InvalidOperationException("SHADOW keeps the last browser tab open. Open another tab before closing this one.");
            var page = pages[index - 1];
            var wasActive = ReferenceEquals(page, _page);
            await page.CloseAsync();
            if (wasActive)
            {
                _page = _context!.Pages.LastOrDefault();
                if (_page is not null) await _page.BringToFrontAsync();
            }
            return $"Closed tab {index}. {_context!.Pages.Count} tab(s) remain.";
        }
        finally { _gate.Release(); }
    }

    public async Task<string> SaveSessionAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_context is null || _browser is not { IsConnected: true } || _page is null || _page.IsClosed)
                throw new InvalidOperationException("Open a SHADOW browser session and sign in manually before saving it.");
            var browser = _activeBrowser ?? "chromium";
            var state = await _context.StorageStateAsync();
            BrowserSessionVault.Save(browser, state);
            return $"Saved the {DisplayBrowser(browser)} session in an encrypted Windows-user-only vault. Cookies and local-storage tokens are sensitive; restore is available only to this Windows account.";
        }
        finally { _gate.Release(); }
    }

    public async Task<string> RestoreSessionAsync(string browser = "auto", CancellationToken cancellationToken = default)
    {
        browser = NormalizeBrowser(browser);
        var state = BrowserSessionVault.Load(browser);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_context is not null) { try { await _context.CloseAsync(); } catch { } }
            if (_browser is not null) { try { await _browser.CloseAsync(); } catch { } }
            _context = null;
            _browser = null;
            _page = null;
            _activeBrowser = null;
            await EnsurePageAsync(browser, state);
            return $"Restored the encrypted {DisplayBrowser(browser)} session. Websites may still require you to sign in again if the session expired.";
        }
        finally { _gate.Release(); }
    }

    public async Task<string> DeleteSavedSessionAsync(string browser = "auto", CancellationToken cancellationToken = default)
    {
        browser = NormalizeBrowser(browser);
        cancellationToken.ThrowIfCancellationRequested();
        var deleted = BrowserSessionVault.Delete(browser);
        return deleted
            ? $"Deleted the saved encrypted {DisplayBrowser(browser)} session."
            : $"No saved encrypted {DisplayBrowser(browser)} session was found.";
    }

    public async Task<string> GetSavedSessionStatusAsync(string browser = "auto", CancellationToken cancellationToken = default)
    {
        browser = NormalizeBrowser(browser);
        cancellationToken.ThrowIfCancellationRequested();
        return BrowserSessionVault.Exists(browser)
            ? $"An encrypted {DisplayBrowser(browser)} session is saved for the current Windows account."
            : $"No encrypted {DisplayBrowser(browser)} session is saved.";
    }

    public async Task<string> GetSessionStatusAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var active = _context is not null && _browser is { IsConnected: true };
            var tabs = active ? _context!.Pages.Count(page => !page.IsClosed) : 0;
            return active
                ? $"SHADOW browser session is active. Browser: {DisplayBrowser(_activeBrowser ?? "chromium")}. Open tabs: {tabs}. Session data is temporary and is not saved for reuse after the session ends."
                : "No SHADOW browser session is active. No persistent browser profile is configured.";
        }
        finally { _gate.Release(); }
    }

    public async Task<string> EndSessionAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_context is null && _browser is null)
                return "There is no active SHADOW browser session to end.";
            try { if (_context is not null) await _context.CloseAsync(); } catch { }
            try { if (_browser is not null) await _browser.CloseAsync(); } catch { }
            _context = null;
            _browser = null;
            _page = null;
            var endedBrowser = _activeBrowser;
            _activeBrowser = null;
            return $"Ended the SHADOW browser session{(endedBrowser is null ? "." : " (" + DisplayBrowser(endedBrowser) + ").")} Temporary session cookies and page state were discarded.";
        }
        finally { _gate.Release(); }
    }

    private async Task EnsurePageAsync(string browser, string? storageState = null)
    {
        if (BrowserSessionRecoveryPolicy.CanReuseSession(
            _page is { IsClosed: false }, _browser is { IsConnected: true }, _context is not null) &&
            string.Equals(_activeBrowser, browser, StringComparison.OrdinalIgnoreCase))
            return;

        if (_browser is not null)
        {
            try { if (_context is not null) await _context.CloseAsync(); } catch { }
            try { await _browser.CloseAsync(); } catch { }
            _browser = null;
            _context = null;
            _page = null;
        }

        _playwright ??= await Playwright.CreateAsync();
        var options = new BrowserTypeLaunchOptions { Headless = false };
        IBrowserType browserType;
        switch (browser)
        {
            case "chrome":
                browserType = _playwright.Chromium;
                options.Channel = "chrome";
                break;
            case "edge":
                browserType = _playwright.Chromium;
                options.Channel = "msedge";
                break;
            case "firefox":
                browserType = _playwright.Firefox;
                break;
            case "webkit":
                browserType = _playwright.Webkit;
                break;
            case "brave":
            case "opera":
            case "vivaldi":
                browserType = _playwright.Chromium;
                options.ExecutablePath = FindBrowserExecutable(browser);
                break;
            default:
                browserType = _playwright.Chromium;
                break;
        }

        try
        {
            _browser = await browserType.LaunchAsync(options);
        }
        catch (PlaywrightException ex) when (ex.Message.Contains("Executable doesn't exist", StringComparison.OrdinalIgnoreCase))
        {
            var installTarget = browser == "firefox" ? "firefox" : browser == "webkit" ? "webkit" : "chromium";
            var exitCode = await Task.Run(() => Microsoft.Playwright.Program.Main(["install", installTarget]));
            if (exitCode != 0)
                throw new InvalidOperationException($"{DisplayBrowser(browser)} browser engine installation failed. Check internet access and retry.");
            _browser = await browserType.LaunchAsync(options);
        }

        _activeBrowser = browser;
        _context = await _browser.NewContextAsync(new BrowserNewContextOptions
        {
            AcceptDownloads = false,
            IgnoreHTTPSErrors = false,
            StorageState = storageState
        });
        await _context.RouteAsync("**/*", async route =>
        {
            try
            {
                var requestUrl = route.Request.Url;
                if (requestUrl.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
                    requestUrl.StartsWith("blob:", StringComparison.OrdinalIgnoreCase) ||
                    requestUrl.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
                {
                    await route.ContinueAsync();
                    return;
                }
                await ValidatePublicWebAsync(requestUrl);
                await route.ContinueAsync();
            }
            catch
            {
                await route.AbortAsync("blockedbyclient");
            }
        });
        _page = await _context.NewPageAsync();
        _page.SetDefaultTimeout(10000);
    }

    private static string FindBrowserExecutable(string browser)
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        };
        var relativePaths = browser switch
        {
            "brave" => new[] { @"BraveSoftware\Brave-Browser\Application\brave.exe" },
            "opera" => new[] { @"Programs\Opera\opera.exe", @"Opera\launcher.exe" },
            "vivaldi" => new[] { @"Vivaldi\Application\vivaldi.exe", @"Programs\Vivaldi\Application\vivaldi.exe" },
            _ => Array.Empty<string>()
        };
        foreach (var root in roots.Where(p => !string.IsNullOrWhiteSpace(p)))
            foreach (var relative in relativePaths)
            {
                var path = Path.Combine(root, relative);
                if (File.Exists(path)) return path;
            }
        throw new InvalidOperationException($"{DisplayBrowser(browser)} is not installed in a standard Windows location. Install it or use Chrome, Edge, Firefox, or Chromium.");
    }

    private static string NormalizeBrowser(string browser)
    {
        var value = (browser ?? "auto").Trim().ToLowerInvariant();
        if (!GetSupportedBrowsers().Contains(value))
            throw new ArgumentException("Unsupported browser. Choose auto, chrome, edge, firefox, chromium, brave, opera, vivaldi, or webkit.");
        if (value == "auto")
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (File.Exists(Path.Combine(pf, "Google", "Chrome", "Application", "chrome.exe")) ||
                File.Exists(Path.Combine(local, "Google", "Chrome", "Application", "chrome.exe"))) return "chrome";
            if (File.Exists(Path.Combine(pf, "Microsoft", "Edge", "Application", "msedge.exe"))) return "edge";
            return "chromium";
        }
        return value;
    }

    private static string DisplayBrowser(string browser) => browser switch
    {
        "chrome" => "Google Chrome",
        "edge" => "Microsoft Edge",
        "firefox" => "Mozilla Firefox",
        "brave" => "Brave",
        "opera" => "Opera",
        "vivaldi" => "Vivaldi",
        "webkit" => "WebKit",
        _ => "Chromium"
    };

    private async Task<T> RunPageActionAsync<T>(IPage page, Func<Task<T>> action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var operation = action();
        try
        {
            return await operation.WaitAsync(cancellationToken);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // Playwright page methods do not accept CancellationToken. Closing the context
            // interrupts the in-flight protocol command and prevents it becoming orphaned.
            // The next browser request can create a fresh session through EnsurePageAsync.
            try { if (_context is not null) await _context.CloseAsync(); } catch { }
            try { if (_browser is not null) await _browser.CloseAsync(); } catch { }
            _context = null;
            _browser = null;
            _page = null;
            _activeBrowser = null;
            try { await operation; } catch { }
            throw new OperationCanceledException("The active browser operation was cancelled and its temporary session was closed.", cancellationToken);
        }
        catch (PlaywrightException ex)
        {
            await ResetBrowserSessionAsync();
            throw new InvalidOperationException(
                "The browser session stopped unexpectedly. SHADOW closed the stale session; retry this step to reopen a clean browser session.",
                ex);
        }
    }

    private async Task ResetBrowserSessionAsync()
    {
        try { if (_context is not null) await _context.CloseAsync(); } catch { }
        try { if (_browser is not null) await _browser.CloseAsync(); } catch { }
        _context = null;
        _browser = null;
        _page = null;
        _activeBrowser = null;
    }

    private void EnsureActivePage()
    {
        if (_page is null || _page.IsClosed)
            throw new InvalidOperationException("No active SHADOW browser page. Navigate to an HTTPS website first.");
    }

    internal static async Task<Uri> ValidatePublicWebAsync(string rawUrl)
    {
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
            string.IsNullOrWhiteSpace(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo))
            throw new ArgumentException("Browser automation accepts only valid public HTTP or HTTPS URLs without embedded credentials.");

        if (uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Localhost and local-network destinations are blocked.");

        var host = uri.Host.Trim('[', ']');
        if (IPAddress.TryParse(host, out var address) && IsNonPublic(address))
            throw new ArgumentException("Private, reserved, multicast, or non-routable IP destinations are blocked.");

        if (!IPAddress.TryParse(host, out _))
        {
            var addresses = await Dns.GetHostAddressesAsync(host);
            if (addresses.Length == 0 || addresses.Any(IsNonPublic))
                throw new ArgumentException("The destination does not resolve exclusively to public IP addresses.");
        }
        return uri;
    }

    internal static bool IsNonPublic(IPAddress address)
    {
        // IPv4-mapped IPv6 addresses must use the IPv4 policy too; otherwise
        // ::ffff:127.0.0.1 and mapped RFC1918 targets can bypass the IP check.
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) ||
            address.Equals(IPAddress.IPv6Any) || address.IsIPv6LinkLocal ||
            address.IsIPv6SiteLocal || address.IsIPv6Multicast)
            return true;

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return b[0] == 0 || b[0] == 10 || b[0] == 127 || b[0] >= 224 ||
                   (b[0] == 100 && b[1] is >= 64 and <= 127) ||
                   (b[0] == 169 && b[1] == 254) ||
                   (b[0] == 172 && b[1] is >= 16 and <= 31) ||
                   (b[0] == 192 && (b[1] == 168 || b[1] == 0 || (b[1] == 88 && b[2] == 99))) ||
                   (b[0] == 198 && (b[1] == 18 || b[1] == 19 || (b[1] == 51 && b[2] == 100))) ||
                   (b[0] == 203 && b[1] == 0 && b[2] == 113);
        }

        // Only IPv6 global-unicast space (2000::/3) is accepted. Also block
        // documentation, benchmarking, and transition ranges that are not
        // suitable public browser destinations.
        var bytes = address.GetAddressBytes();
        var globalUnicast = (bytes[0] & 0xE0) == 0x20;
        var documentation = bytes[0] == 0x20 && bytes[1] == 0x01 &&
                            bytes[2] == 0x0D && bytes[3] == 0xB8;
        var benchmarking = bytes[0] == 0x20 && bytes[1] == 0x01 &&
                           bytes[2] == 0x00 && bytes[3] == 0x02;
        var sixToFour = bytes[0] == 0x20 && bytes[1] == 0x02;
        return !globalUnicast || documentation || benchmarking || sixToFour;
    }

    private static string Limit(string value, int max) =>
        value.Length <= max ? value : value[..max] + Environment.NewLine + "[content truncated]";
}
