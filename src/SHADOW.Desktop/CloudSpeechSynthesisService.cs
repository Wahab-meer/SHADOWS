using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace SHADOW.Desktop;

internal sealed class CloudSpeechSynthesisService
{
    private static readonly HttpClient SharedClient = new() { Timeout = TimeSpan.FromMinutes(2) };
    private readonly HttpClient _client;
    public CloudSpeechSynthesisService() : this(SharedClient) { }
    internal CloudSpeechSynthesisService(HttpClient client) =>
        _client = client ?? throw new ArgumentNullException(nameof(client));

    public async Task<byte[]> SynthesizeAsync(string text, string apiBaseUrl, string apiKey,
        string model, string voice, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new InvalidOperationException("There is no text to speak.");
        if (text.Length > 4000) throw new InvalidOperationException("Please split text longer than 4,000 characters before speaking.");
        if (string.IsNullOrWhiteSpace(apiKey)) throw new InvalidOperationException("Save an AI provider API key in SHADOW Settings first.");
        if (string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(voice))
            throw new InvalidOperationException("Choose a speech model and voice in SHADOW Settings.");
        var baseUrl = apiBaseUrl.Trim().TrimEnd('/');
        if (!Uri.TryCreate(baseUrl + "/audio/speech", UriKind.Absolute, out var endpoint) ||
            (endpoint.Scheme != Uri.UriSchemeHttps && !(endpoint.Scheme == Uri.UriSchemeHttp && endpoint.IsLoopback)))
            throw new InvalidOperationException("The speech provider URL must use HTTPS, except for localhost.");

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Content = new StringContent(JsonSerializer.Serialize(new { model, voice, input = text, response_format = "mp3" }), Encoding.UTF8, "application/json");
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new HttpRequestException($"Speech provider returned {(int)response.StatusCode}: {(body.Length > 600 ? body[..600] : body)}");
        }
        var audio = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        if (audio.Length == 0) throw new InvalidDataException("The speech provider returned an empty audio file.");
        if (audio.Length > 20 * 1024 * 1024) throw new InvalidDataException("Generated audio exceeds the 20 MB playback limit.");
        return audio;
    }
}
