using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace SHADOW.Desktop;

/// <summary>
/// Encrypts Playwright storage state with Windows DPAPI scoped to the current Windows user.
/// Saved state never leaves the local machine and is not shared with other Windows accounts.
/// </summary>
internal static class BrowserSessionVault
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("SHADOW.BrowserSession.v1");

    internal static byte[] Protect(string storageState)
    {
        if (string.IsNullOrWhiteSpace(storageState) || Encoding.UTF8.GetByteCount(storageState) > 2 * 1024 * 1024)
            throw new ArgumentException("Browser session state is empty or exceeds the 2 MB limit.");
        return ProtectedData.Protect(Encoding.UTF8.GetBytes(storageState), Entropy, DataProtectionScope.CurrentUser);
    }

    internal static string Unprotect(byte[] protectedState)
    {
        if (protectedState is null || protectedState.Length == 0 || protectedState.Length > 3 * 1024 * 1024)
            throw new ArgumentException("Encrypted browser session data is invalid or too large.");
        var clear = ProtectedData.Unprotect(protectedState, Entropy, DataProtectionScope.CurrentUser);
        try
        {
            var state = Encoding.UTF8.GetString(clear);
            if (string.IsNullOrWhiteSpace(state) || !state.TrimStart().StartsWith("{", StringComparison.Ordinal))
                throw new CryptographicException("Decrypted browser session data is not valid JSON.");
            return state;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
        }
    }

    internal static string GetPath(string browser)
    {
        var safeBrowser = browser.ToLowerInvariant();
        if (safeBrowser is not ("chrome" or "edge" or "firefox" or "chromium" or "brave" or "opera" or "vivaldi" or "webkit"))
            throw new ArgumentException("Unsupported browser session profile.");
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SHADOW", "BrowserSessions");
        Directory.CreateDirectory(root);
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("Browser session storage cannot be a linked folder.");
        return Path.Combine(root, safeBrowser + ".dpapi");
    }

    internal static void Save(string browser, string storageState)
    {
        var path = GetPath(browser);
        var protectedBytes = Protect(storageState);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, protectedBytes);
            File.Move(temporary, path, true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(protectedBytes);
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    internal static string Load(string browser)
    {
        var path = GetPath(browser);
        if (!File.Exists(path))
            throw new FileNotFoundException("No encrypted SHADOW browser session is saved for " + browser + ".");
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("Linked browser session files are blocked.");
        return Unprotect(File.ReadAllBytes(path));
    }

    internal static bool Exists(string browser) => File.Exists(GetPath(browser));

    internal static bool Delete(string browser)
    {
        var path = GetPath(browser);
        if (!File.Exists(path)) return false;
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("Linked browser session files are blocked.");
        File.Delete(path);
        return true;
    }
}
