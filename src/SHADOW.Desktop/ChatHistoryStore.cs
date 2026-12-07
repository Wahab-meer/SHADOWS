using System.IO;
using System.Text.Json;

namespace SHADOW.Desktop;

internal sealed record ChatMessage(string Role, string Content);

internal sealed class ChatHistoryStore
{
    private readonly string _filePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SHADOW",
        "chat-history.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public async Task<IReadOnlyList<ChatMessage>> LoadAsync()
    {
        if (!File.Exists(_filePath))
            return Array.Empty<ChatMessage>();

        try
        {
            var json = await File.ReadAllTextAsync(_filePath);
            return JsonSerializer.Deserialize<List<ChatMessage>>(json, JsonOptions)
                   ?? new List<ChatMessage>();
        }
        catch (JsonException)
        {
            return Array.Empty<ChatMessage>();
        }
        catch (IOException)
        {
            return Array.Empty<ChatMessage>();
        }
        catch (UnauthorizedAccessException)
        {
            return Array.Empty<ChatMessage>();
        }
    }

    public async Task SaveAsync(IReadOnlyCollection<ChatMessage> messages)
    {
        var directory = Path.GetDirectoryName(_filePath)!;
        Directory.CreateDirectory(directory);

        var temporaryPath = _filePath + ".tmp";
        var json = JsonSerializer.Serialize(messages, JsonOptions);

        try
        {
            await File.WriteAllTextAsync(temporaryPath, json);
            File.Move(temporaryPath, _filePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }
}
