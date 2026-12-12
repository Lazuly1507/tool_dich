using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityTextAssetTranslator.Translation;

public sealed class GoogleCloudTranslationProvider : ITranslationProvider
{
    public const string ApiKeyEnvironmentVariable = "GOOGLE_TRANSLATE_API_KEY";
    private const string Endpoint = "https://translation.googleapis.com/language/translate/v2";
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    private readonly HttpClient _httpClient;
    private readonly string? _apiKey;

    public GoogleCloudTranslationProvider(HttpClient httpClient, string? apiKey)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _apiKey = apiKey;
    }

    public string Name => "google";
    public string? CredentialEnvironmentVariable => ApiKeyEnvironmentVariable;

    public static GoogleCloudTranslationProvider FromEnvironment(HttpClient httpClient) =>
        new(httpClient, Environment.GetEnvironmentVariable(ApiKeyEnvironmentVariable));

    public async Task<IReadOnlyList<string>> TranslateBatchAsync(
        IReadOnlyList<string> texts,
        string sourceLanguage,
        string targetLanguage,
        CancellationToken cancellationToken)
    {
        ValidateRequest(texts, sourceLanguage, targetLanguage);
        var apiKey = RequireApiKey(_apiKey);
        var payload = JsonSerializer.SerializeToUtf8Bytes(new GoogleRequest
        {
            Query = texts,
            Source = sourceLanguage,
            Target = targetLanguage,
            Format = "text"
        });

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{Endpoint}?key={Uri.EscapeDataString(apiKey)}")
        {
            Content = new ByteArrayContent(payload)
        };
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json")
        {
            CharSet = "utf-8"
        };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        try
        {
            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                throw TranslationProviderException.FromStatus(Name, response.StatusCode);
            }

            var responseText = await response.Content.ReadAsStringAsync(timeout.Token);
            return ParseResponse(responseText, texts.Count);
        }
        catch (HttpRequestException)
        {
            throw new TranslationProviderException("Google translation request failed due to a temporary network issue.", TranslationFailureKind.Transient);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TranslationProviderException("Google translation request timed out.", TranslationFailureKind.Transient);
        }
    }

    private IReadOnlyList<string> ParseResponse(string responseText, int expectedCount)
    {
        try
        {
            using var document = JsonDocument.Parse(responseText);
            var translations = document.RootElement
                .GetProperty("data")
                .GetProperty("translations");
            if (translations.ValueKind != JsonValueKind.Array || translations.GetArrayLength() != expectedCount)
            {
                throw new TranslationProviderException("Google returned an unexpected number of translations.", TranslationFailureKind.ProviderError);
            }

            var result = new string[expectedCount];
            for (var index = 0; index < result.Length; index++)
            {
                var translated = translations[index].GetProperty("translatedText");
                if (translated.ValueKind != JsonValueKind.String)
                {
                    throw new TranslationProviderException("Google returned an invalid translation result.", TranslationFailureKind.ProviderError);
                }

                result[index] = translated.GetString()!;
            }

            return result;
        }
        catch (JsonException)
        {
            throw new TranslationProviderException("Google returned an invalid response.", TranslationFailureKind.ProviderError);
        }
        catch (KeyNotFoundException)
        {
            throw new TranslationProviderException("Google returned an incomplete response.", TranslationFailureKind.ProviderError);
        }
        catch (InvalidOperationException)
        {
            throw new TranslationProviderException("Google returned an incomplete response.", TranslationFailureKind.ProviderError);
        }
    }

    private static void ValidateRequest(IReadOnlyList<string> texts, string sourceLanguage, string targetLanguage)
    {
        ArgumentNullException.ThrowIfNull(texts);
        if (texts.Count is < 1 or > 128 ||
            texts.Any(string.IsNullOrWhiteSpace) ||
            string.IsNullOrWhiteSpace(sourceLanguage) ||
            string.IsNullOrWhiteSpace(targetLanguage))
        {
            throw new TranslationProviderException("Google translation request has invalid input.", TranslationFailureKind.InvalidRequest);
        }
    }

    private static string RequireApiKey(string? apiKey)
    {
        if (string.IsNullOrWhiteSpace(apiKey) || apiKey.Any(char.IsControl))
        {
            throw new TranslationProviderException(
                $"Set environment variable {ApiKeyEnvironmentVariable} before using Google translation.",
                TranslationFailureKind.Authentication);
        }

        return apiKey;
    }

    private sealed class GoogleRequest
    {
        [JsonPropertyName("q")]
        public IReadOnlyList<string> Query { get; init; } = [];

        [JsonPropertyName("source")]
        public string Source { get; init; } = string.Empty;

        [JsonPropertyName("target")]
        public string Target { get; init; } = string.Empty;

        [JsonPropertyName("format")]
        public string Format { get; init; } = string.Empty;
    }
}
