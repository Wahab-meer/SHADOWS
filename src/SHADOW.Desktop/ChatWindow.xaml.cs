using Microsoft.Win32;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SHADOW.Desktop;

public partial class ChatWindow : Window
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(120) };
    private readonly List<ChatMessage> _history = [];
    private readonly ChatHistoryStore _historyStore = new();
    private CancellationTokenSource? _requestCts;

    public string? InitialPrompt { get; set; }

    public ChatWindow()
    {
        InitializeComponent();
        AppLog.Info("chat.window.opened");
        PromptInput.Focus();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        SendButton.IsEnabled = false;
        CancelButton.IsEnabled = false;
        ClearHistoryButton.IsEnabled = false;
        StatusText.Text = "Loading local conversation history…";

        var savedMessages = await _historyStore.LoadAsync();
        AppLog.Info("chat.history.loaded", $"count={savedMessages.Count}");
        _history.AddRange(savedMessages.TakeLast(200));

        foreach (var message in _history)
        {
            var isUser = message.Role == "user";
            AddMessage(isUser ? "YOU" : "SHADOW", message.Content, isUser);
        }

        if (_history.Count == 0)
            AddWelcomeMessage();

        StatusText.Text = _history.Count == 0
            ? "Ready • Local conversation history is enabled."
            : $"Loaded {_history.Count} saved message(s) • Stored on this PC.";

        SendButton.IsEnabled = true;
        ClearHistoryButton.IsEnabled = true;
        if (!string.IsNullOrWhiteSpace(InitialPrompt))
            PromptInput.Text = InitialPrompt;
        PromptInput.Focus();
    }

    private async void Send_Click(object sender, RoutedEventArgs e) => await SendMessageAsync();

    private async void PromptInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers != ModifierKeys.Shift)
        {
            e.Handled = true;
            await SendMessageAsync();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _requestCts?.Cancel();

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_history.Count == 0)
        {
            StatusText.Text = "There is no conversation to export yet.";
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Export SHADOW conversation",
            FileName = $"SHADOW-Chat-{DateTime.Now:yyyyMMdd-HHmm}.md",
            DefaultExt = ".md",
            Filter = "Markdown conversation (*.md)|*.md|Text file (*.txt)|*.txt",
            AddExtension = true
        };

        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            var output = new StringBuilder();
            output.AppendLine("# SHADOW conversation export");
            output.AppendLine();
            output.AppendLine($"Exported: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            output.AppendLine();
            foreach (var message in _history)
            {
                output.AppendLine(message.Role == "user" ? "## You" : "## SHADOW");
                output.AppendLine();
                output.AppendLine(message.Content);
                output.AppendLine();
                output.AppendLine("---");
                output.AppendLine();
            }

            await File.WriteAllTextAsync(dialog.FileName, output.ToString(), new UTF8Encoding(false));
            StatusText.Text = "Conversation exported to the selected file.";
            AppLog.Info("chat.history.exported", $"messages={_history.Count}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            AppLog.Error("chat.history.export.failed", ex);
            StatusText.Text = "Export failed: " + Limit(ex.Message, 180);
        }
    }

    private async void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        var choice = MessageBox.Show(
            this,
            "Permanently clear SHADOW's locally saved chat history on this PC?",
            "Clear chat history",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (choice != MessageBoxResult.Yes)
            return;

        _history.Clear();
        Messages.Children.Clear();
        AddWelcomeMessage();

        if (await SaveHistorySafelyAsync())
            StatusText.Text = "Local chat history cleared.";
    }

    private async Task SendMessageAsync()
    {
        var prompt = PromptInput.Text.Trim();
        if (prompt.Length == 0 || !SendButton.IsEnabled) return;

        string? apiKey;
        try
        {
            apiKey = WindowsCredentialStore.Read();
        }
        catch (Exception ex)
        {
            AppLog.Error("credentials.read.failed", ex);
            StatusText.Text = $"Windows Credential Manager error: {Limit(ex.Message, 180)}";
            return;
        }

        if (string.IsNullOrWhiteSpace(apiKey))
            apiKey = Environment.GetEnvironmentVariable("SHADOW_API_KEY");

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            StatusText.Text = "Setup required: open Settings and save your AI provider API key.";
            AddMessage("SHADOW", "No API key is saved. Open Settings to securely add your provider key.", false);
            return;
        }

        var settings = AppSettingsStore.Load();
        var baseUrl = Environment.GetEnvironmentVariable("SHADOW_API_BASE_URL");
        if (string.IsNullOrWhiteSpace(baseUrl)) baseUrl = settings.ApiBaseUrl;
        var model = Environment.GetEnvironmentVariable("SHADOW_MODEL");
        if (string.IsNullOrWhiteSpace(model)) model = settings.Model;

        if (!Uri.TryCreate(baseUrl.TrimEnd('/') + "/chat/completions", UriKind.Absolute, out var endpoint) ||
            (endpoint.Scheme != Uri.UriSchemeHttps && !(endpoint.Scheme == Uri.UriSchemeHttp && endpoint.IsLoopback)))
        {
            StatusText.Text = "Invalid API URL. Use HTTPS, or HTTP on localhost only.";
            return;
        }

        PromptInput.Clear();
        AddMessage("YOU", prompt, true);
        _history.Add(new ChatMessage("user", prompt));
        TrimHistory();
        await SaveHistorySafelyAsync();

        SendButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        ClearHistoryButton.IsEnabled = false;
        PromptInput.IsEnabled = false;
        StatusText.Text = "Connecting to AI provider…";
        AppLog.Info("chat.request.started", $"model={model}");

        _requestCts = new CancellationTokenSource();
        var token = _requestCts.Token;
        var streamedText = new StringBuilder();
        TextBlock? streamingBlock = null;

        try
        {
            var requestPayload = new
            {
                model,
                messages = _history.TakeLast(40)
                    .Select(x => new { role = x.Role, content = x.Content })
                    .ToArray(),
                temperature = 0.7,
                stream = true
            };

            using var response = await SendWithRetryAsync(endpoint, apiKey, requestPayload, token);
            if (!response.IsSuccessStatusCode)
            {
                AppLog.Warning("chat.provider.rejected", new HttpRequestException($"HTTP {(int)response.StatusCode}"));
                var errorBody = await response.Content.ReadAsStringAsync(token);
                RemoveLastUserMessage();
                await SaveHistorySafelyAsync();
                AddMessage("SHADOW", $"Provider error ({(int)response.StatusCode}): {Limit(errorBody, 700)}", false);
                StatusText.Text = "The provider returned an error.";
                return;
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType ?? "";
            if (mediaType.Equals("text/event-stream", StringComparison.OrdinalIgnoreCase))
            {
                streamingBlock = AddStreamingMessage();
                using var stream = await response.Content.ReadAsStreamAsync(token);
                using var reader = new StreamReader(stream);

                while (await reader.ReadLineAsync(token) is { } line)
                {
                    if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var payload = line[5..].Trim();
                    if (payload == "[DONE]")
                        break;
                    if (payload.Length == 0)
                        continue;

                    using var chunk = JsonDocument.Parse(payload);
                    if (!chunk.RootElement.TryGetProperty("choices", out var choices) ||
                        choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
                        continue;

                    var delta = choices[0].GetProperty("delta");
                    if (delta.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String)
                    {
                        var piece = content.GetString();
                        if (!string.IsNullOrEmpty(piece))
                        {
                            streamedText.Append(piece);
                            streamingBlock.Text = streamedText.ToString();
                            MessagesScroll.ScrollToEnd();
                        }
                    }
                }
            }
            else
            {
                var body = await response.Content.ReadAsStringAsync(token);
                using var json = JsonDocument.Parse(body);
                var answer = json.RootElement.GetProperty("choices")[0]
                    .GetProperty("message").GetProperty("content").GetString();
                if (!string.IsNullOrWhiteSpace(answer))
                {
                    streamedText.Append(answer);
                    AddMessage("SHADOW", answer, false);
                }
            }

            if (streamedText.Length == 0)
                throw new InvalidOperationException("The provider returned an empty response.");

            _history.Add(new ChatMessage("assistant", streamedText.ToString()));
            TrimHistory();
            if (await SaveHistorySafelyAsync())
                StatusText.Text = "Connected • Response received • Conversation saved on this PC.";
            AppLog.Info("chat.request.completed", $"status={(int)response.StatusCode} chars={streamedText.Length}");
        }
        catch (OperationCanceledException) when (_requestCts?.IsCancellationRequested == true)
        {
            AppLog.Info("chat.request.cancelled", $"partialChars={streamedText.Length}");
            if (streamedText.Length > 0)
            {
                _history.Add(new ChatMessage("assistant", streamedText.ToString()));
                TrimHistory();
                await SaveHistorySafelyAsync();
                StatusText.Text = "Response stopped • Partial answer saved.";
            }
            else
            {
                StatusText.Text = "Request cancelled.";
            }
        }
        catch (TaskCanceledException ex)
        {
            AppLog.Error("chat.request.timed_out", ex);
            RemoveLastUserMessage();
            await SaveHistorySafelyAsync();
            AddMessage("SHADOW", "The request timed out. Check your connection and try again.", false);
            StatusText.Text = "Request timed out.";
        }
        catch (Exception ex)
        {
            AppLog.Error("chat.request.failed", ex);
            if (streamedText.Length > 0)
            {
                _history.Add(new ChatMessage("assistant", streamedText.ToString()));
                TrimHistory();
                await SaveHistorySafelyAsync();
            }
            else
            {
                RemoveLastUserMessage();
                await SaveHistorySafelyAsync();
                AddMessage("SHADOW", $"Could not complete the request: {Limit(ex.Message, 500)}", false);
            }
            StatusText.Text = "Connection failed.";
        }
        finally
        {
            _requestCts?.Dispose();
            _requestCts = null;
            SendButton.IsEnabled = true;
            CancelButton.IsEnabled = false;
            ClearHistoryButton.IsEnabled = true;
            PromptInput.IsEnabled = true;
            PromptInput.Focus();
        }
    }

    private static async Task<HttpResponseMessage> SendWithRetryAsync(
        Uri endpoint,
        string apiKey,
        object payload,
        CancellationToken cancellationToken)
    {
        const int maxAttempts = 3;

        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            request.Content = JsonContent.Create(payload);

            var response = await Http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            var retryable = (int)response.StatusCode == 429 ||
                            (int)response.StatusCode >= 500;
            if (!retryable || attempt >= maxAttempts)
                return response;

            var delay = response.Headers.RetryAfter?.Delta;
            if (response.Headers.RetryAfter?.Date is { } retryDate)
                delay = retryDate - DateTimeOffset.UtcNow;

            response.Dispose();

            if (delay is null || delay.Value < TimeSpan.Zero)
                delay = TimeSpan.FromSeconds(attempt);

            if (delay > TimeSpan.FromSeconds(10))
                delay = TimeSpan.FromSeconds(10);

            await Task.Delay(delay.Value, cancellationToken);
        }
    }

    private TextBlock AddStreamingMessage()
    {
        var bubble = new Border
        {
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#142235")),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 10),
            HorizontalAlignment = HorizontalAlignment.Left,
            MaxWidth = 700
        };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = "SHADOW",
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6DE2B2")),
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 5)
        });
        var content = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White };
        stack.Children.Add(content);
        bubble.Child = stack;
        Messages.Children.Add(bubble);
        MessagesScroll.ScrollToEnd();
        return content;
    }

    private void TrimHistory()
    {
        if (_history.Count > 200)
            _history.RemoveRange(0, _history.Count - 200);
    }

    private void RemoveLastUserMessage()
    {
        if (_history.Count > 0 && _history[^1].Role == "user")
            _history.RemoveAt(_history.Count - 1);
    }

    private async Task<bool> SaveHistorySafelyAsync()
    {
        try
        {
            await _historyStore.SaveAsync(_history.TakeLast(200).ToList());
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error("chat.history.save.failed", ex);
            StatusText.Text = $"Chat works, but local history could not be saved: {Limit(ex.Message, 180)}";
            return false;
        }
    }

    private void AddWelcomeMessage()
    {
        AddMessage(
            "SHADOW",
            "Chat is ready. Open Settings to configure your AI provider and securely save its API key.",
            false);
    }

    private void AddMessage(string speaker, string text, bool isUser)
    {
        var bubble = new Border
        {
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(isUser ? "#17344A" : "#142235")),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 10),
            HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            MaxWidth = 700
        };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = speaker,
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(isUser ? "#80D8FF" : "#6DE2B2")),
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 5)
        });
        stack.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White });
        bubble.Child = stack;
        Messages.Children.Add(bubble);
        MessagesScroll.ScrollToEnd();
    }

    private static string Limit(string value, int max) =>
        value.Length <= max ? value : value[..max] + "…";
}
