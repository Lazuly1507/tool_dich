namespace UnityTextAssetTranslator.Translation;

public interface ICopilotPromptExecutor
{
    Task<string> ExecutePromptAsync(string prompt, CancellationToken cancellationToken);
}
