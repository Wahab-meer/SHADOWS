using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SHADOW.Desktop;

public partial class ChatWindow : Window
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(90) };
    private readonly List<ChatMessage> _history = [];
    private readonly ChatHistoryStore _historyStore = new();

    public ChatWindow()
    {
        InitializeComponent();
        PromptInput.Focus();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        SendButton.IsEnabled = false;
        ClearHistoryButton.IsEnabled = false;
        StatusText.Text = "Loading local conversation history…";

        var savedMessages = await _historyStore.LoadAsync();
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
        if (prompt.Length == 0 || SendButton.IsEnabled == false) return;

        string? apiKey;
        try
        {
            apiKey = WindowsCredentialStore.Read();
        }
        catch (Exception ex)
        {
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
            StatusText.Text = "Invalid API URL. Use HTTPS, or localhost for a local compatible server.";
            return;
        }

        PromptInput.Clear();
        AddMessage("YOU", prompt, true);
        _history.Add(new ChatMessage("user", prompt));
        TrimHistory();
        await SaveHistorySafelyAsync();

        SendButton.IsEnabled = false;
        ClearHistoryButton.IsEnabled = false;
        StatusText.Text = "Connecting to AI provider…";

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            request.Content = JsonContent.Create(new
            {
                model,
                messages = _history.TakeLast(40)
                    .Select(x => new { role = x.Role, content = x.Content })
                    .ToArray(),
                temperature = 0.7
            });

            using var response = await Http.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                RemoveLastUserMessage();
                await SaveHistorySafelyAsync();
                AddMessage("SHADOW", $"Provider error ({(int)response.StatusCode}): {Limit(body, 700)}", false);
                StatusText.Text = "The provider returned an error.";
                return;
            }

            using var json = JsonDocument.Parse(body);
            var answer = json.RootElement.GetProperty("choices")[0]
                .GetProperty("message").GetProperty("content").GetString();

            if (string.IsNullOrWhiteSpace(answer))
                throw new InvalidOperationException("The provider returned an empty response.");

            _history.Add(new ChatMessage("assistant", answer));
            TrimHistory();
            AddMessage("SHADOW", answer, false);

            if (await SaveHistorySafelyAsync())
                StatusText.Text = $"Connected • {_history.Count / 2} message pair(s) • History saved on this PC.";
        }
        catch (TaskCanceledException)
        {
            RemoveLastUserMessage();
            await SaveHistorySafelyAsync();
            AddMessage("SHADOW", "The request timed out. Check your connection and try again.", false);
            StatusText.Text = "Request timed out.";
        }
        catch (Exception ex)
        {
            RemoveLastUserMessage();
            await SaveHistorySafelyAsync();
            AddMessage("SHADOW", $"Could not complete the request: {Limit(ex.Message, 500)}", false);
            StatusText.Text = "Connection failed.";
        }
        finally
        {
            SendButton.IsEnabled = true;
            ClearHistoryButton.IsEnabled = true;
            PromptInput.Focus();
        }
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
