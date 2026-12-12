using System.Net;
using System.Text;
using System.Text.Json;
using UnityTextAssetTranslator.Translation;

namespace UnityTextAssetTranslator.Tests.Translation;

public sealed class ProviderAdapterTests
{
    [Fact]
    public async Task Gemini_UsesOfficialGenerateContentRequestAndParsesIndexedResponse()
    {
        string? capturedEndpoint = null;
        string? capturedApiKey = null;
        string? capturedBody = null;
        using var client = CreateClient(async (request, cancellationToken) =>
        {
            capturedEndpoint = request.RequestUri!.ToString();
            capturedApiKey = request.Headers.GetValues("x-goog-api-key").Single();
            capturedBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return JsonResponse(HttpStatusCode.OK,
                """{"candidates":[{"content":{"parts":[{"text":"{\"translations\":[{\"index\":0,\"text\":\"Hola\"},{\"index\":1,\"text\":\"Mundo\"}]}"}]}}]}""");
        });
        var provider = new GeminiTranslationProvider(client, "synthetic-gemini-key", "gemini-test-model");

        var result = await provider.TranslateBatchAsync(["Hello", "World"], "en", "es", CancellationToken.None);

        Assert.Equal(new[] { "Hola", "Mundo" }, result);
        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1beta/models/gemini-test-model:generateContent",
            capturedEndpoint);
        Assert.Equal("synthetic-gemini-key", capturedApiKey);
        using var body = JsonDocument.Parse(capturedBody!);
        var prompt = body.RootElement.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString();
        Assert.Contains("en", prompt, StringComparison.Ordinal);
        Assert.Contains("es", prompt, StringComparison.Ordinal);
        Assert.Contains("Hello", prompt, StringComparison.Ordinal);
        Assert.Contains("World", prompt, StringComparison.Ordinal);
        Assert.Equal("application/json", body.RootElement.GetProperty("generationConfig").GetProperty("responseMimeType").GetString());
    }

    [Fact]
    public async Task Gemini_UsesDefaultModelWhenNoOverrideIsProvided()
    {
        string? capturedEndpoint = null;
        using var client = CreateClient((request, _) =>
        {
            capturedEndpoint = request.RequestUri!.ToString();
            return JsonResponse(HttpStatusCode.OK,
                """{"candidates":[{"content":{"parts":[{"text":"{\"translations\":[{\"index\":0,\"text\":\"Hola\"}]}"}]}}]}""");
        });
        var provider = new GeminiTranslationProvider(client, "synthetic-gemini-key");

        await provider.TranslateBatchAsync(["Hello"], "en", "es", CancellationToken.None);

        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1beta/models/gemini-3.5-flash-lite:generateContent",
            capturedEndpoint);
    }

    [Fact]
    public async Task Gemini_FromEnvironmentReadsTheAiStudioCredentialAndModel()
    {
        var previousKey = Environment.GetEnvironmentVariable(GeminiTranslationProvider.ApiKeyEnvironmentVariable);
        var previousModel = Environment.GetEnvironmentVariable(GeminiTranslationProvider.ModelEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(GeminiTranslationProvider.ApiKeyEnvironmentVariable, "synthetic-gemini-key");
            Environment.SetEnvironmentVariable(GeminiTranslationProvider.ModelEnvironmentVariable, "gemini-test-model");
            string? capturedEndpoint = null;
            string? capturedApiKey = null;
            using var client = CreateClient((request, _) =>
            {
                capturedEndpoint = request.RequestUri!.ToString();
                capturedApiKey = request.Headers.GetValues("x-goog-api-key").Single();
                return JsonResponse(HttpStatusCode.OK,
                    """{"candidates":[{"content":{"parts":[{"text":"{\"translations\":[{\"index\":0,\"text\":\"Hola\"}]}"}]}}]}""");
            });
            var provider = GeminiTranslationProvider.FromEnvironment(client);

            await provider.TranslateBatchAsync(["Hello"], "en", "es", CancellationToken.None);

            Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/gemini-test-model:generateContent", capturedEndpoint);
            Assert.Equal("synthetic-gemini-key", capturedApiKey);
        }
        finally
        {
            Environment.SetEnvironmentVariable(GeminiTranslationProvider.ApiKeyEnvironmentVariable, previousKey);
            Environment.SetEnvironmentVariable(GeminiTranslationProvider.ModelEnvironmentVariable, previousModel);
        }
    }

    [Fact]
    public async Task Gemini_MissingCredentialFailsBeforeSending()
    {
        var callCount = 0;
        using var client = CreateClient((_, _) =>
        {
            callCount++;
            return JsonResponse(HttpStatusCode.OK, """{"candidates":[]}""");
        });
        var provider = new GeminiTranslationProvider(client, null);

        var exception = await Assert.ThrowsAsync<TranslationProviderException>(() =>
            provider.TranslateBatchAsync(["Hello"], "en", "es", CancellationToken.None));

        Assert.Equal(0, callCount);
        Assert.Equal(TranslationFailureKind.Authentication, exception.FailureKind);
        Assert.Contains("GEMINI_API_KEY", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Gemini_RejectsReorderedResults()
    {
        using var client = CreateClient((_, _) =>
            JsonResponse(HttpStatusCode.OK,
                """{"candidates":[{"content":{"parts":[{"text":"{\"translations\":[{\"index\":1,\"text\":\"Mundo\"},{\"index\":0,\"text\":\"Hola\"}]}"}]}}]}"""));
        var provider = new GeminiTranslationProvider(client, "synthetic-gemini-key");

        var exception = await Assert.ThrowsAsync<TranslationProviderException>(() =>
            provider.TranslateBatchAsync(["Hello", "World"], "en", "es", CancellationToken.None));

        Assert.Equal(TranslationFailureKind.ProviderError, exception.FailureKind);
        Assert.DoesNotContain("Hello", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Gemini_RejectsMalformedGeneratedJson()
    {
        using var client = CreateClient((_, _) =>
            JsonResponse(HttpStatusCode.OK,
                """{"candidates":[{"content":{"parts":[{"text":"not valid json"}]}}]}"""));
        var provider = new GeminiTranslationProvider(client, "synthetic-gemini-key");

        var exception = await Assert.ThrowsAsync<TranslationProviderException>(() =>
            provider.TranslateBatchAsync(["Hello"], "en", "es", CancellationToken.None));

        Assert.Equal(TranslationFailureKind.ProviderError, exception.FailureKind);
        Assert.DoesNotContain("not valid json", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Gemini_IgnoresThoughtSummaryPartsWhenReadingTranslation()
    {
        using var client = CreateClient((_, _) =>
            JsonResponse(HttpStatusCode.OK,
                """{"candidates":[{"content":{"parts":[{"text":"internal thought","thought":true},{"text":"{\"translations\":[{\"index\":0,\"text\":\"Hola\"}]}"}]}}]}"""));
        var provider = new GeminiTranslationProvider(client, "synthetic-gemini-key");

        var result = await provider.TranslateBatchAsync(["Hello"], "en", "es", CancellationToken.None);

        Assert.Equal(["Hola"], result);
    }

    [Fact]
    public async Task Gemini_AuthenticationErrorsDoNotExposeCredentialOrRequestText()
    {
        using var client = CreateClient((_, _) =>
            JsonResponse(HttpStatusCode.Forbidden, """{"error":{"message":"synthetic-gemini-key Hello"}}"""));
        var provider = new GeminiTranslationProvider(client, "synthetic-gemini-key");

        var exception = await Assert.ThrowsAsync<TranslationProviderException>(() =>
            provider.TranslateBatchAsync(["Hello"], "en", "es", CancellationToken.None));

        Assert.Equal(TranslationFailureKind.Authentication, exception.FailureKind);
        Assert.DoesNotContain("synthetic-gemini-key", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Hello", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Gemini_RejectsModelNamesThatCouldChangeEndpointHostOrPath()
    {
        using var client = new HttpClient(new StubHandler((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"candidates":[]}"""))));

        var exception = Assert.Throws<TranslationProviderException>(() =>
            new GeminiTranslationProvider(client, "synthetic-gemini-key", "../outside"));

        Assert.Equal(TranslationFailureKind.InvalidRequest, exception.FailureKind);
    }

    [Fact]
    public async Task Google_UsesOfficialV2RequestAndPreservesResponseOrder()
    {
        string? capturedMethod = null;
        string? capturedPath = null;
        string? capturedQuery = null;
        string? capturedBody = null;
        using var client = CreateClient(async (request, cancellationToken) =>
        {
            capturedMethod = request.Method.Method;
            capturedPath = request.RequestUri!.AbsolutePath;
            capturedQuery = request.RequestUri.Query;
            capturedBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return JsonResponse(HttpStatusCode.OK,
                """{"data":{"translations":[{"translatedText":"Hola"},{"translatedText":"Mundo"}]}}""");
        });
        var provider = new GoogleCloudTranslationProvider(client, "synthetic-google-key");

        var result = await provider.TranslateBatchAsync(["Hello", "World"], "en", "es", CancellationToken.None);

        Assert.Equal(new[] { "Hola", "Mundo" }, result);
        Assert.Equal(HttpMethod.Post.Method, capturedMethod);
        Assert.Equal("/language/translate/v2", capturedPath);
        Assert.Contains("key=synthetic-google-key", capturedQuery, StringComparison.Ordinal);
        using var body = JsonDocument.Parse(capturedBody!);
        Assert.Equal(new[] { "Hello", "World" }, body.RootElement.GetProperty("q").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal("en", body.RootElement.GetProperty("source").GetString());
        Assert.Equal("es", body.RootElement.GetProperty("target").GetString());
        Assert.Equal("text", body.RootElement.GetProperty("format").GetString());
    }

    [Fact]
    public async Task Google_AuthenticationErrorsDoNotExposeCredentialOrRequestText()
    {
        using var client = CreateClient((_, _) =>
            JsonResponse(HttpStatusCode.Forbidden, """{"error":{"message":"synthetic-google-key Hello"}}"""));
        var provider = new GoogleCloudTranslationProvider(client, "synthetic-google-key");

        var exception = await Assert.ThrowsAsync<TranslationProviderException>(() =>
            provider.TranslateBatchAsync(["Hello"], "en", "es", CancellationToken.None));

        Assert.Equal(TranslationFailureKind.Authentication, exception.FailureKind);
        Assert.DoesNotContain("synthetic-google-key", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Hello", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Google_MissingCredentialFailsBeforeSending()
    {
        var callCount = 0;
        using var client = CreateClient((_, _) =>
        {
            callCount++;
            return JsonResponse(HttpStatusCode.OK, """{"data":{"translations":[]}}""");
        });
        var provider = new GoogleCloudTranslationProvider(client, null);

        var exception = await Assert.ThrowsAsync<TranslationProviderException>(() =>
            provider.TranslateBatchAsync(["Hello"], "en", "es", CancellationToken.None));

        Assert.Equal(0, callCount);
        Assert.Equal(TranslationFailureKind.Authentication, exception.FailureKind);
    }

    [Fact]
    public async Task DeepL_UsesOfficialV2RequestAndAuthorizationHeader()
    {
        string? capturedEndpoint = null;
        string? capturedAuthorization = null;
        string? capturedBody = null;
        using var client = CreateClient(async (request, cancellationToken) =>
        {
            capturedEndpoint = request.RequestUri!.ToString();
            capturedAuthorization = request.Headers.Authorization?.ToString();
            capturedBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return JsonResponse(HttpStatusCode.OK,
                """{"translations":[{"text":"Hola"},{"text":"Mundo"}]}""");
        });
        var provider = new DeepLTranslationProvider(
            client,
            "synthetic-deepl-key",
            new Uri("https://api-free.deepl.com/v2/translate"));

        var result = await provider.TranslateBatchAsync(["Hello", "World"], "en", "es", CancellationToken.None);

        Assert.Equal(new[] { "Hola", "Mundo" }, result);
        Assert.Equal("https://api-free.deepl.com/v2/translate", capturedEndpoint);
        Assert.Equal("DeepL-Auth-Key synthetic-deepl-key", capturedAuthorization);
        using var body = JsonDocument.Parse(capturedBody!);
        Assert.Equal(new[] { "Hello", "World" }, body.RootElement.GetProperty("text").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal("en", body.RootElement.GetProperty("source_lang").GetString());
        Assert.Equal("es", body.RootElement.GetProperty("target_lang").GetString());
    }

    [Fact]
    public async Task DeepL_RejectsOversizeRequestBeforeSending()
    {
        var callCount = 0;
        using var client = CreateClient((_, _) =>
        {
            callCount++;
            return JsonResponse(HttpStatusCode.OK, """{"translations":[]}""");
        });
        var provider = new DeepLTranslationProvider(client, "synthetic-deepl-key");

        var exception = await Assert.ThrowsAsync<TranslationProviderException>(() =>
            provider.TranslateBatchAsync([new string('x', 128 * 1024)], "en", "es", CancellationToken.None));

        Assert.Equal(0, callCount);
        Assert.Equal(TranslationFailureKind.InvalidRequest, exception.FailureKind);
    }

    [Fact]
    public async Task DeepL_AuthenticationErrorsDoNotExposeCredentialOrRequestText()
    {
        using var client = CreateClient((_, _) =>
            JsonResponse(HttpStatusCode.Unauthorized, "synthetic-deepl-key Hello"));
        var provider = new DeepLTranslationProvider(client, "synthetic-deepl-key");

        var exception = await Assert.ThrowsAsync<TranslationProviderException>(() =>
            provider.TranslateBatchAsync(["Hello"], "en", "es", CancellationToken.None));

        Assert.Equal(TranslationFailureKind.Authentication, exception.FailureKind);
        Assert.DoesNotContain("synthetic-deepl-key", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Hello", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeepL_RejectsNonOfficialEndpointHosts()
    {
        using var client = new HttpClient(new StubHandler((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"translations":[]}"""))));

        Assert.Throws<TranslationProviderException>(() =>
            new DeepLTranslationProvider(client, "synthetic-deepl-key", new Uri("https://example.invalid/v2/translate")));
    }

    private static HttpClient CreateClient(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> callback) =>
        new(new StubHandler((request, cancellationToken) =>
            Task.FromResult(callback(request, cancellationToken))));

    private static HttpClient CreateClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> callback) =>
        new(new StubHandler(callback));

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> callback)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            callback(request, cancellationToken);
    }
}
