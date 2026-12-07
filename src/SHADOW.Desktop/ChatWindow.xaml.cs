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
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(90) };
    private readonly List<(string Role, string Content)> _history = [];

    public ChatWindow()
    {
        InitializeComponent();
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

    private async Task SendMessageAsync()
    {
        var prompt = PromptInput.Text.Trim();
        if (prompt.Length == 0 || SendButton.IsEnabled == false) return;

        var apiKey = Environment.GetEnvironmentVariable("SHADOW_API_KEY");
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            StatusText.Text = "Setup required: add SHADOW_API_KEY to your Windows user environment variables, then restart SHADOW.";
            AddMessage("SHADOW", "No API key found. For safety, SHADOW does not ask you to paste secrets into chat or save them in source files.", false);
            return;
        }

        var baseUrl = Environment.GetEnvironmentVariable("SHADOW_API_BASE_URL");
        if (string.IsNullOrWhiteSpace(baseUrl)) baseUrl = "https://api.openai.com/v1";
        var model = Environment.GetEnvironmentVariable("SHADOW_MODEL");
        if (string.IsNullOrWhiteSpace(model)) model = "gpt-4o-mini";

        if (!Uri.TryCreate(baseUrl.TrimEnd('/') + "/chat/completions", UriKind.Absolute, out var endpoint) ||
            (endpoint.Scheme != Uri.UriSchemeHttps && endpoint.Host != "localhost" && endpoint.Host != "127.0.0.1"))
        {
            StatusText.Text = "Invalid API URL. Use HTTPS, or localhost for a local compatible server.";
            return;
        }

        PromptInput.Clear();
        AddMessage("YOU", prompt, true);
        _history.Add(("user", prompt));
        SendButton.IsEnabled = false;
        StatusText.Text = "Connecting to AI provider…";

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            request.Content = JsonContent.Create(new
            {
                model,
                messages = _history.Select(x => new { role = x.Role, content = x.Content }).ToArray(),
                temperature = 0.7
            });

            using var response = await Http.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                _history.RemoveAt(_history.Count - 1);
                AddMessage("SHADOW", $"Provider error ({(int)response.StatusCode}): {Limit(body, 700)}", false);
                StatusText.Text = "The provider returned an error.";
                return;
            }

            using var json = JsonDocument.Parse(body);
            var answer = json.RootElement.GetProperty("choices")[0]
                .GetProperty("message").GetProperty("content").GetString();

            if (string.IsNullOrWhiteSpace(answer))
                throw new InvalidOperationException("The provider returned an empty response.");

            _history.Add(("assistant", answer));
            AddMessage("SHADOW", answer, false);
            StatusText.Text = $"Connected • {_history.Count / 2} message(s) in this session • History is not saved yet.";
        }
        catch (TaskCanceledException)
        {
            _history.RemoveAt(_history.Count - 1);
            AddMessage("SHADOW", "The request timed out. Check your connection and try again.", false);
            StatusText.Text = "Request timed out.";
        }
        catch (Exception ex)
        {
            _history.RemoveAt(_history.Count - 1);
            AddMessage("SHADOW", $"Could not complete the request: {Limit(ex.Message, 500)}", false);
            StatusText.Text = "Connection failed.";
        }
        finally
        {
            SendButton.IsEnabled = true;
            PromptInput.Focus();
        }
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
