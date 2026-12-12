using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityTextAssetTranslator.Translation;

public sealed class DeepLTranslationProvider : ITranslationProvider
{
    public const string ApiKeyEnvironmentVariable = "DEEPL_AUTH_KEY";
    public const string EndpointEnvironmentVariable = "DEEPL_API_URL";
    private const int MaximumRequestBytes = 128 * 1024;
    private const int MaximumTextsPerRequest = 50;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly Uri DefaultEndpoint = new("https://api.deepl.com/v2/translate");
    private readonly HttpClient _httpClient;
    private readonly string? _apiKey;
    private readonly Uri _endpoint;

    public DeepLTranslationProvider(HttpClient httpClient, string? apiKey, Uri? endpoint = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _apiKey = apiKey;
        _endpoint = endpoint ?? DefaultEndpoint;
        ValidateEndpoint(_endpoint);
    }

    public string Name => "deepl";
    public string? CredentialEnvironmentVariable => ApiKeyEnvironmentVariable;

    public static DeepLTranslationProvider FromEnvironment(HttpClient httpClient)
    {
        var endpointValue = Environment.GetEnvironmentVariable(EndpointEnvironmentVariable);
        Uri? endpoint = null;
        if (!string.IsNullOrWhiteSpace(endpointValue))
        {
            if (!Uri.TryCreate(endpointValue, UriKind.Absolute, out endpoint))
            {
                throw new TranslationProviderException(
                    $"{EndpointEnvironmentVariable} must be an official DeepL HTTPS translation endpoint.",
                    TranslationFailureKind.InvalidRequest);
            }
        }

        return new DeepLTranslationProvider(
            httpClient,
            Environment.GetEnvironmentVariable(ApiKeyEnvironmentVariable),
            endpoint);
    }

    public async Task<IReadOnlyList<string>> TranslateBatchAsync(
        IReadOnlyList<string> texts,
        string sourceLanguage,
        string targetLanguage,
        CancellationToken cancellationToken)
    {
        ValidateRequest(texts, sourceLanguage, targetLanguage);
        var apiKey = RequireApiKey(_apiKey);
        var payload = JsonSerializer.SerializeToUtf8Bytes(new DeepLRequest
        {
            Text = texts,
            SourceLanguage = sourceLanguage,
            TargetLanguage = targetLanguage
        });
        if (payload.Length > MaximumRequestBytes)
        {
            throw new TranslationProviderException(
                "DeepL request exceeds its documented 128 KiB body limit.",
                TranslationFailureKind.InvalidRequest);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
        {
            Content = new ByteArrayContent(payload)
        };
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json")
        {
            CharSet = "utf-8"
        };
        request.Headers.TryAddWithoutValidation("Authorization", $"DeepL-Auth-Key {apiKey}");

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
            throw new TranslationProviderException("DeepL translation request failed due to a temporary network issue.", TranslationFailureKind.Transient);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TranslationProviderException("DeepL translation request timed out.", TranslationFailureKind.Transient);
        }
    }

    private IReadOnlyList<string> ParseResponse(string responseText, int expectedCount)
    {
        try
        {
            using var document = JsonDocument.Parse(responseText);
            var translations = document.RootElement.GetProperty("translations");
            if (translations.ValueKind != JsonValueKind.Array || translations.GetArrayLength() != expectedCount)
            {
                throw new TranslationProviderException("DeepL returned an unexpected number of translations.", TranslationFailureKind.ProviderError);
            }

            var result = new string[expectedCount];
            for (var index = 0; index < result.Length; index++)
            {
                var translated = translations[index].GetProperty("text");
                if (translated.ValueKind != JsonValueKind.String)
                {
                    throw new TranslationProviderException("DeepL returned an invalid translation result.", TranslationFailureKind.ProviderError);
                }

                result[index] = translated.GetString()!;
            }

            return result;
        }
        catch (JsonException)
        {
            throw new TranslationProviderException("DeepL returned an invalid response.", TranslationFailureKind.ProviderError);
        }
        catch (KeyNotFoundException)
        {
            throw new TranslationProviderException("DeepL returned an incomplete response.", TranslationFailureKind.ProviderError);
        }
        catch (InvalidOperationException)
        {
            throw new TranslationProviderException("DeepL returned an incomplete response.", TranslationFailureKind.ProviderError);
        }
    }

    private static void ValidateRequest(IReadOnlyList<string> texts, string sourceLanguage, string targetLanguage)
    {
        ArgumentNullException.ThrowIfNull(texts);
        if (texts.Count is < 1 or > MaximumTextsPerRequest ||
            texts.Any(string.IsNullOrWhiteSpace) ||
            string.IsNullOrWhiteSpace(sourceLanguage) ||
            string.IsNullOrWhiteSpace(targetLanguage))
        {
            throw new TranslationProviderException("DeepL translation request has invalid input.", TranslationFailureKind.InvalidRequest);
        }
    }

    private static string RequireApiKey(string? apiKey)
    {
        if (string.IsNullOrWhiteSpace(apiKey) || apiKey.Any(char.IsControl))
        {
            throw new TranslationProviderException(
                $"Set environment variable {ApiKeyEnvironmentVariable} before using DeepL translation.",
                TranslationFailureKind.Authentication);
        }

        return apiKey;
    }

    private static void ValidateEndpoint(Uri endpoint)
    {
        if (!endpoint.IsAbsoluteUri)
        {
            throw new TranslationProviderException(
                $"{EndpointEnvironmentVariable} must use an official DeepL HTTPS translation endpoint.",
                TranslationFailureKind.InvalidRequest);
        }

        var officialHost = endpoint.Host.Equals("api.deepl.com", StringComparison.OrdinalIgnoreCase) ||
                           endpoint.Host.Equals("api-free.deepl.com", StringComparison.OrdinalIgnoreCase);
        if (!endpoint.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !officialHost ||
            !endpoint.AbsolutePath.Equals("/v2/translate", StringComparison.Ordinal) ||
            endpoint.UserInfo.Length != 0 ||
            endpoint.Query.Length != 0 ||
            endpoint.Fragment.Length != 0 ||
            !endpoint.IsDefaultPort)
        {
            throw new TranslationProviderException(
                $"{EndpointEnvironmentVariable} must use https://api.deepl.com/v2/translate or https://api-free.deepl.com/v2/translate.",
                TranslationFailureKind.InvalidRequest);
        }
    }

    private sealed class DeepLRequest
    {
        [JsonPropertyName("text")]
        public IReadOnlyList<string> Text { get; init; } = [];

        [JsonPropertyName("source_lang")]
        public string SourceLanguage { get; init; } = string.Empty;

        [JsonPropertyName("target_lang")]
        public string TargetLanguage { get; init; } = string.Empty;
    }
}
