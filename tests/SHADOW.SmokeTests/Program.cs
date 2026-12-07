using System.IO;
using Microsoft.Data.Sqlite;
using SHADOW.Desktop;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("FAIL: " + message);
    Console.WriteLine("PASS: " + message);
}

static async Task CheckThrowsAsync<TException>(Func<Task> action, string message)
    where TException : Exception
{
    try { await action(); }
    catch (TException) { Console.WriteLine("PASS: " + message); return; }
    throw new InvalidOperationException("FAIL: " + message);
}

var tempDirectory = Path.Combine(Path.GetTempPath(), "SHADOW-SMOKE-" + Guid.NewGuid().ToString("N"));
try
{
    var store = new MemoryStore(tempDirectory);
    Check((await store.ListAsync()).Count == 0, "new memory store starts empty");

    var id = await store.AddAsync("  Personal  ", "  User-selected test memory  ");
    var entries = await store.ListAsync();
    Check(entries.Count == 1, "memory add is persisted and listed");
    Check(entries[0].Id == id && entries[0].Category == "Personal" &&
          entries[0].Content == "User-selected test memory", "memory values are trimmed and preserved");

    await store.DeleteAsync(id);
    Check((await store.ListAsync()).Count == 0, "memory delete removes the selected entry");

    await store.AddAsync("", "General category fallback");
    Check((await store.ListAsync()).Single().Category == "General", "blank category defaults to General");

    await CheckThrowsAsync<ArgumentException>(
        () => store.AddAsync("General", new string('x', 2001)),
        "oversized memory content is rejected");

    Check(!ComputerControlPolicy.TryResolveExecutable("powershell.exe", out _, out _),
        "unapproved executable is rejected");
    Check(!ComputerControlPolicy.TryResolveExecutable(@"..\notepad.exe", out _, out _),
        "path traversal is rejected");
    Check(ComputerControlPolicy.TryResolveExecutable("notepad.exe", out var name, out var path),
        "allow-listed Notepad resolves from Windows system directory");
    Check(name == "Notepad" &&
          string.Equals(Path.GetDirectoryName(path), Environment.GetFolderPath(Environment.SpecialFolder.System),
              StringComparison.OrdinalIgnoreCase),
        "resolved app path is confined to Windows system directory");
}
finally
{
    // Microsoft.Data.Sqlite pools connections by default; clear idle pooled handles
    // before removing the temporary database directory on Windows.
    SqliteConnection.ClearAllPools();
    if (Directory.Exists(tempDirectory))
        Directory.Delete(tempDirectory, recursive: true);
}

Console.WriteLine("SHADOW memory/computer-control smoke tests passed.");
