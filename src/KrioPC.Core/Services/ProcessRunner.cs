using System.Diagnostics;
using System.Text;

namespace KrioPC.Core.Services;

internal sealed record ProcessExecutionResult(int ExitCode, string StandardOutput, string StandardError)
{
    public string CombinedOutput => string.IsNullOrWhiteSpace(StandardError)
        ? StandardOutput.Trim()
        : $"{StandardOutput.Trim()}{Environment.NewLine}{StandardError.Trim()}".Trim();
}

/// <summary>
/// Sistem komutlarını (uwfmgr, dism, shutdown) arka planda sessizce çalıştırır.
/// </summary>
internal static class ProcessRunner
{
    public static async Task<ProcessExecutionResult> RunAsync(
        string fileName,
        string arguments,
        int timeoutMs = 60_000,
        CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            return new ProcessExecutionResult(-1, string.Empty, ex.Message);
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeoutMs);

        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* yok say */ }
            return new ProcessExecutionResult(-2, string.Empty, "İşlem zaman aşımına uğradı.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        return new ProcessExecutionResult(process.ExitCode, stdout, stderr);
    }
}
