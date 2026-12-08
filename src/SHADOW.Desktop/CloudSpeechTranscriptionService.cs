using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace SHADOW.Desktop;

internal sealed class CloudSpeechTranscriptionService
{
    private static readonly HttpClient SharedClient = new()
    {
        Timeout = TimeSpan.FromMinutes(2)
    };

    private readonly HttpClient _client;

    public CloudSpeechTranscriptionService() : this(SharedClient) { }

    internal CloudSpeechTranscriptionService(HttpClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public async Task<string> TranscribeAsync(
        string wavPath,
        string apiBaseUrl,
        string apiKey,
        string model,
        string recognitionCulture = "ur-PK",
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(wavPath))
            throw new FileNotFoundException("The recorded audio file was not found.", wavPath);
        var fileInfo = new FileInfo(wavPath);
        if (fileInfo.Length == 0)
            throw new InvalidOperationException("The recording is empty.");
        if (fileInfo.Length > 25 * 1024 * 1024)
            throw new InvalidOperationException("The recording is larger than 25 MB. Please record a shorter voice message.");
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("Save an AI provider API key in SHADOW Settings first.");
        if (string.IsNullOrWhiteSpace(model))
            throw new InvalidOperationException("The speech transcription model name is empty.");

        var baseUrl = apiBaseUrl.Trim().TrimEnd('/');
        if (!Uri.TryCreate(baseUrl + "/audio/transcriptions", UriKind.Absolute, out var endpoint) ||
            (endpoint.Scheme != Uri.UriSchemeHttps && !(endpoint.Scheme == Uri.UriSchemeHttp && endpoint.IsLoopback)))
            throw new InvalidOperationException("The speech provider URL must use HTTPS, except for localhost.");

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(model), "model");
        var languageCode = ResolveLanguageCode(recognitionCulture);
        if (languageCode is not null)
            form.Add(new StringContent(languageCode), "language");
        await using var audioStream = File.OpenRead(wavPath);
        using var audioContent = new StreamContent(audioStream);
        audioContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(audioContent, "file", Path.GetFileName(wavPath));
        request.Content = form;

        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var safeBody = responseBody.Length > 600 ? responseBody[..600] : responseBody;
            throw new HttpRequestException($"Speech provider returned {(int)response.StatusCode}: {safeBody}");
        }

        using var document = JsonDocument.Parse(responseBody);
        if (!document.RootElement.TryGetProperty("text", out var textElement) ||
            textElement.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(textElement.GetString()))
            throw new InvalidDataException("The speech provider response did not contain a transcript.");

        return textElement.GetString()!.Trim();
    }

    internal static string? ResolveLanguageCode(string recognitionCulture)
    {
        if (string.IsNullOrWhiteSpace(recognitionCulture) ||
            string.Equals(recognitionCulture.Trim(), "auto", StringComparison.OrdinalIgnoreCase))
            return null;

        try
        {
            var culture = CultureInfo.GetCultureInfo(recognitionCulture.Trim());

            // .NET can materialize unknown culture names as custom cultures (LCID 4096)
            // on some Windows globalization configurations. Those names are not
            // reliable provider language identifiers, so reject them explicitly.
            if (culture.Equals(CultureInfo.InvariantCulture) || culture.LCID == 4096 ||
                string.IsNullOrWhiteSpace(culture.Name))
                throw new CultureNotFoundException(nameof(recognitionCulture), recognitionCulture,
                    "The requested culture is not a recognized language culture.");

            return culture.TwoLetterISOLanguageName;
        }
        catch (CultureNotFoundException ex)
        {
            throw new ArgumentException("Choose a valid speech-recognition culture or Auto detect.", nameof(recognitionCulture), ex);
        }
    }
}
