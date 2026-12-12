using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace UnityTextAssetTranslator.Translation;

public sealed class CopilotCliPromptExecutor : ICopilotPromptExecutor
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(2);

    public async Task<string> ExecutePromptAsync(string prompt, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        cancellationToken.ThrowIfCancellationRequested();

        using var process = new Process { StartInfo = CreateStartInfo() };
        try
        {
            if (!process.Start())
            {
                throw CliUnavailable();
            }
        }
        catch (Win32Exception)
        {
            throw CliUnavailable();
        }
        catch (InvalidOperationException)
        {
            throw CliUnavailable();
        }

        using var timeout = new CancellationTokenSource(RequestTimeout);
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

        try
        {
            var outputTask = process.StandardOutput.ReadToEndAsync(linkedCancellation.Token);
            var errorTask = process.StandardError.ReadToEndAsync(linkedCancellation.Token);
            var exitTask = process.WaitForExitAsync(linkedCancellation.Token);
            await process.StandardInput.WriteAsync(prompt.AsMemory(), linkedCancellation.Token);
            process.StandardInput.Close();
            await Task.WhenAll(outputTask, errorTask, exitTask);

            if (process.ExitCode != 0)
            {
                throw new TranslationProviderException(
                    $"Copilot CLI request failed with exit code {process.ExitCode}. Confirm Copilot CLI is signed in.",
                    TranslationFailureKind.ProviderError);
            }

            return outputTask.Result.Trim();
        }
        catch (OperationCanceledException)
        {
            StopProcess(process);
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            throw new TranslationProviderException(
                "Copilot CLI translation timed out.",
                TranslationFailureKind.ProviderError);
        }
        catch (IOException)
        {
            StopProcess(process);
            throw new TranslationProviderException(
                "Copilot CLI communication failed.",
                TranslationFailureKind.ProviderError);
        }
    }

    private static ProcessStartInfo CreateStartInfo()
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "copilot",
            WorkingDirectory = Path.GetTempPath(),
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false)
        };
        startInfo.ArgumentList.Add("--silent");
        startInfo.ArgumentList.Add("--no-ask-user");
        startInfo.ArgumentList.Add("--no-custom-instructions");
        startInfo.ArgumentList.Add("--disable-builtin-mcps");
        startInfo.ArgumentList.Add("--disable-client-telemetry");
        startInfo.ArgumentList.Add("--no-auto-update");
        startInfo.ArgumentList.Add("--sync-session=off");
        startInfo.ArgumentList.Add("--model");
        startInfo.ArgumentList.Add("auto");
        startInfo.ArgumentList.Add("--available-tools");
        return startInfo;
    }

    private static void StopProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (Win32Exception)
        {
        }
    }

    private static TranslationProviderException CliUnavailable() =>
        new(
            "Copilot CLI could not start. Install it and confirm that it is available on PATH and signed in.",
            TranslationFailureKind.ProviderError);
}
