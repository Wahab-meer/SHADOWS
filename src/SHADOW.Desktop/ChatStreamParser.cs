using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace SHADOW.Desktop;

internal sealed record ChatStreamResult(string Content, JsonElement? ToolCalls);

internal static class ChatStreamParser
{
    public static async Task<ChatStreamResult> ReadAsync(
        HttpContent content,
        Action<string>? onTextDelta,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var mediaType = content.Headers.ContentType?.MediaType;
        if (mediaType is not null && !mediaType.Equals("text/event-stream", StringComparison.OrdinalIgnoreCase))
            return await ReadJsonResponseAsync(content, onTextDelta, cancellationToken);

        var text = new StringBuilder();
        var toolCalls = new SortedDictionary<int, ToolCallBuilder>();

        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: false);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null)
                break;
            if (!line.StartsWith("data:", StringComparison.Ordinal))
                continue;

            var data = line[5..].Trim();
            if (data.Length == 0)
                continue;
            if (data == "[DONE]")
                break;

            using var chunk = JsonDocument.Parse(data);
            if (!chunk.RootElement.TryGetProperty("choices", out var choices) ||
                choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
                continue;

            var choice = choices[0];
            if (!choice.TryGetProperty("delta", out var delta) || delta.ValueKind != JsonValueKind.Object)
                continue;

            if (delta.TryGetProperty("content", out var contentDelta) &&
                contentDelta.ValueKind == JsonValueKind.String)
            {
                var value = contentDelta.GetString() ?? string.Empty;
                if (value.Length > 0)
                {
                    text.Append(value);
                    onTextDelta?.Invoke(value);
                }
            }

            if (!delta.TryGetProperty("tool_calls", out var deltas) ||
                deltas.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var callDelta in deltas.EnumerateArray())
            {
                if (!callDelta.TryGetProperty("index", out var indexElement) ||
                    !indexElement.TryGetInt32(out var index) || index < 0 || index > 15)
                    throw new InvalidOperationException("The provider returned an invalid streamed tool-call index.");

                if (!toolCalls.TryGetValue(index, out var builder))
                {
                    builder = new ToolCallBuilder();
                    toolCalls.Add(index, builder);
                }

                AppendString(callDelta, "id", value => builder.Id.Append(value));
                if (callDelta.TryGetProperty("function", out var function) &&
                    function.ValueKind == JsonValueKind.Object)
                {
                    AppendString(function, "name", value => builder.Name.Append(value));
                    AppendString(function, "arguments", value => builder.Arguments.Append(value));
                }
            }
        }

        JsonElement? completedCalls = null;
        if (toolCalls.Count > 0)
        {
            var calls = toolCalls.Select(pair => new
            {
                id = pair.Value.Id.ToString(),
                type = "function",
                function = new
                {
                    name = pair.Value.Name.ToString(),
                    arguments = pair.Value.Arguments.ToString()
                }
            }).ToArray();

            using var document = JsonDocument.Parse(JsonSerializer.Serialize(calls));
            completedCalls = document.RootElement.Clone();
        }

        return new ChatStreamResult(text.ToString(), completedCalls);
    }

    private static async Task<ChatStreamResult> ReadJsonResponseAsync(
        HttpContent content,
        Action<string>? onTextDelta,
        CancellationToken cancellationToken)
    {
        var body = await content.ReadAsStringAsync(cancellationToken);
        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("choices", out var choices) ||
            choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0 ||
            !choices[0].TryGetProperty("message", out var message))
            throw new InvalidOperationException("The provider returned no chat-completion choice.");

        var text = message.TryGetProperty("content", out var contentElement) &&
                   contentElement.ValueKind == JsonValueKind.String
            ? contentElement.GetString() ?? string.Empty
            : string.Empty;
        if (text.Length > 0)
            onTextDelta?.Invoke(text);

        JsonElement? calls = message.TryGetProperty("tool_calls", out var toolCalls) &&
                             toolCalls.ValueKind == JsonValueKind.Array &&
                             toolCalls.GetArrayLength() > 0
            ? toolCalls.Clone()
            : null;
        return new ChatStreamResult(text, calls);
    }

    private static void AppendString(JsonElement source, string property, Action<string> append)
    {
        if (source.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String)
            append(value.GetString() ?? string.Empty);
    }

    private sealed class ToolCallBuilder
    {
        public StringBuilder Id { get; } = new();
        public StringBuilder Name { get; } = new();
        public StringBuilder Arguments { get; } = new();
    }
}
