using UnityTextAssetTranslator.Translation;

namespace UnityTextAssetTranslator.Tests.Translation;

public sealed class CopilotTranslationProviderTests
{
    [Fact]
    public async Task TranslateBatch_SendsOneStructuredPromptAndReturnsResultsInOrder()
    {
        var executor = new RecordingExecutor(
            """{"translations":[{"index":0,"text":"Xin chao"},{"index":1,"text":"Tam biet"}]}""");
        var provider = new CopilotTranslationProvider(executor);

        var translations = await provider.TranslateBatchAsync(["Hello", "Goodbye"], "en", "vi", CancellationToken.None);

        Assert.Equal("copilot", provider.Name);
        Assert.Null(provider.CredentialEnvironmentVariable);
        Assert.Equal(new[] { "Xin chao", "Tam biet" }, translations);
        var prompt = Assert.Single(executor.Prompts);
        Assert.Contains("en", prompt, StringComparison.Ordinal);
        Assert.Contains("vi", prompt, StringComparison.Ordinal);
        Assert.EndsWith(
            """{"texts":[{"index":0,"text":"Hello"},{"index":1,"text":"Goodbye"}]}""",
            prompt,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"translations":[{"index":0,"text":"only one"}]}""")]
    [InlineData("""{"translations":[{"index":0,"text":""},{"index":1,"text":"second"}]}""")]
    [InlineData("""{"translations":[{"index":0,"text":"one"},{"index":1,"text":"two"}],"extra":"ignored"}""")]
    [InlineData("""{"translations":[{"index":1,"text":"two"},{"index":0,"text":"one"}]}""")]
    public async Task TranslateBatch_RejectsMalformedOrIncompleteResponsesWithoutLeakingInput(string response)
    {
        var provider = new CopilotTranslationProvider(new RecordingExecutor(response));

        var exception = await Assert.ThrowsAsync<TranslationProviderException>(() =>
            provider.TranslateBatchAsync(["private source one", "private source two"], "en", "vi", CancellationToken.None));

        Assert.Equal(TranslationFailureKind.ProviderError, exception.FailureKind);
        Assert.DoesNotContain("private source", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TranslateBatch_RejectsEmptyInputBeforeLaunchingCli()
    {
        var executor = new RecordingExecutor("""{"translations":[]}""");
        var provider = new CopilotTranslationProvider(executor);

        var exception = await Assert.ThrowsAsync<TranslationProviderException>(() =>
            provider.TranslateBatchAsync([], "en", "vi", CancellationToken.None));

        Assert.Equal(TranslationFailureKind.InvalidRequest, exception.FailureKind);
        Assert.Empty(executor.Prompts);
    }

    [Fact]
    public async Task TranslateBatch_DoesNotLaunchCliWhenAlreadyCancelled()
    {
        var executor = new RecordingExecutor("""{"translations":[{"index":0,"text":"Hola"}]}""");
        var provider = new CopilotTranslationProvider(executor);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            provider.TranslateBatchAsync(["Hello"], "en", "es", cancellation.Token));

        Assert.Empty(executor.Prompts);
    }

    private sealed class RecordingExecutor(string response) : ICopilotPromptExecutor
    {
        public List<string> Prompts { get; } = [];

        public Task<string> ExecutePromptAsync(string prompt, CancellationToken cancellationToken)
        {
            Prompts.Add(prompt);
            return Task.FromResult(response);
        }
    }
}
