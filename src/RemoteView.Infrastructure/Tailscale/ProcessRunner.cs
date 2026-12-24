using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace RemoteView.Infrastructure.Tailscale;

/// <summary>How a run ended.</summary>
internal enum ProcessRunStatus
{
    /// <summary>The process ended by itself; <see cref="ProcessRunResult.ExitCode"/> and <see cref="ProcessRunResult.Output"/> are set.</summary>
    Exited,

    /// <summary>The process could not be started (<see cref="ProcessRunResult.ErrorCode"/> is the Windows error, when known).</summary>
    StartFailed,

    /// <summary>The time ran out; the process tree was ended.</summary>
    TimedOut,

    /// <summary>The standard output grew over the limit; the process tree was ended.</summary>
    TooLarge,
}

/// <summary>
/// The result of one run. <see cref="ToString"/> leaves the output out, so the result may go to a log.
/// </summary>
/// <param name="Status">How the run ended.</param>
/// <param name="ExitCode">The exit code (<see cref="ProcessRunStatus.Exited"/> only).</param>
/// <param name="Output">The whole standard output (<see cref="ProcessRunStatus.Exited"/> only), otherwise empty.</param>
/// <param name="OutputLength">How many characters of standard output were read.</param>
/// <param name="ErrorCode">The Windows error of a failed start, or 0.</param>
internal sealed record ProcessRunResult(ProcessRunStatus Status, int ExitCode = 0, string Output = "", int OutputLength = 0, int ErrorCode = 0)
{
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Status} (exit code {ExitCode}, {OutputLength} chars, error {ErrorCode})");
}

/// <summary>Runs a program and collects its standard output (test seam).</summary>
internal interface IProcessRunner
{
    /// <summary>
    /// Runs <paramref name="fileName"/> (a full path) with exactly <paramref name="arguments"/>: no shell, no window, no
    /// <c>PATH</c> search. Collects at most <paramref name="maxOutputLength"/> characters of standard output; standard error
    /// is read and thrown away. Never throws for a failing program. When <paramref name="timeout"/> runs out the process
    /// tree is ended (<see cref="ProcessRunStatus.TimedOut"/>); when <paramref name="cancellationToken"/> is cancelled the
    /// tree is ended and <see cref="OperationCanceledException"/> is thrown.
    /// </summary>
    Task<ProcessRunResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, int maxOutputLength, CancellationToken cancellationToken);
}

/// <summary>
/// <see cref="IProcessRunner"/> with <see cref="Process"/> (docs/plans/VPN.md §5.3): <c>UseShellExecute=false</c>,
/// <c>CreateNoWindow=true</c>, arguments through <see cref="ProcessStartInfo.ArgumentList"/>, the working folder is the
/// program's folder, standard input is closed at once, standard output and error are UTF-8. The pipes of a synchronous
/// handle cannot be cancelled, so the timeout and the cancellation end the process tree from a token callback, which
/// closes the pipes and ends the reads.
/// </summary>
internal sealed class WindowsProcessRunner : IProcessRunner
{
    /// <summary>After ending the tree, how long to wait for its pipes to close before leaving the reads behind.</summary>
    internal static readonly TimeSpan DefaultKillGrace = TimeSpan.FromSeconds(2);

    private const int BufferLength = 4096;

    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly TimeSpan _killGrace;

    public WindowsProcessRunner()
        : this(DefaultKillGrace)
    {
    }

    /// <param name="killGrace">See <see cref="DefaultKillGrace"/>; <see cref="Timeout.InfiniteTimeSpan"/> waits for the pipes (tests).</param>
    internal WindowsProcessRunner(TimeSpan killGrace)
    {
        if (killGrace < TimeSpan.Zero && killGrace != Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(killGrace), killGrace, "The grace period must be zero, positive or infinite.");
        }

        _killGrace = killGrace;
    }

    /// <summary>The start information of a run: the full path, these arguments only, no shell and no window.</summary>
    internal static ProcessStartInfo CreateStartInfo(string fileName, IReadOnlyList<string> arguments)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            ErrorDialog = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            WorkingDirectory = Path.GetDirectoryName(fileName) ?? string.Empty,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    public async Task<ProcessRunResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, int maxOutputLength, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(arguments);
        if (!Path.IsPathFullyQualified(fileName))
        {
            throw new ArgumentException("A full path is required; PATH is never searched.", nameof(fileName));
        }

        if (timeout <= TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "The timeout must be positive or infinite.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxOutputLength);
        cancellationToken.ThrowIfCancellationRequested();

        using var process = new Process { StartInfo = CreateStartInfo(fileName, arguments) };
        try
        {
            if (!process.Start())
            {
                return new ProcessRunResult(ProcessRunStatus.StartFailed);
            }
        }
        catch (Win32Exception ex)
        {
            // Not found, access denied, not an executable. The message is not kept.
            return new ProcessRunResult(ProcessRunStatus.StartFailed, ErrorCode: ex.NativeErrorCode);
        }
        catch (InvalidOperationException)
        {
            return new ProcessRunResult(ProcessRunStatus.StartFailed);
        }

        CloseQuietly(process.StandardInput);

        using var timeoutSource = new CancellationTokenSource(timeout);
        using var stopSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var output = ReadCappedAsync(process.StandardOutput, maxOutputLength);
        var errors = DrainAsync(process.StandardError);
        using (stopSource.Token.Register(() =>
        {
            KillTree(process);
            stopped.TrySetResult();
        }))
        {
            // 1) The output ends (the process closed it), grows over the limit, or the run is stopped.
            await Task.WhenAny(output, stopped.Task).ConfigureAwait(false);
            if (!output.IsCompleted || stopSource.IsCancellationRequested)
            {
                await SettleAsync(output, errors).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                return new ProcessRunResult(ProcessRunStatus.TimedOut, OutputLength: output.IsCompletedSuccessfully ? output.Result.Length : 0);
            }

            var text = await output.ConfigureAwait(false);
            if (text.TooLarge)
            {
                KillTree(process);
                await SettleAsync(errors).ConfigureAwait(false);
                return new ProcessRunResult(ProcessRunStatus.TooLarge, OutputLength: text.Length);
            }

            // 2) The output is complete; the process is ending.
            try
            {
                await process.WaitForExitAsync(stopSource.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The callback has ended the tree.
            }

            await SettleAsync(errors).ConfigureAwait(false);
            if (stopSource.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return new ProcessRunResult(ProcessRunStatus.TimedOut, OutputLength: text.Length);
            }

            return new ProcessRunResult(ProcessRunStatus.Exited, process.ExitCode, text.Text, text.Length);
        }
    }

    /// <summary>Reads to the end, or stops as soon as more than <paramref name="maxLength"/> characters came.</summary>
    private static async Task<CappedText> ReadCappedAsync(StreamReader reader, int maxLength)
    {
        var builder = new StringBuilder();
        var buffer = new char[BufferLength];
        var length = 0;
        try
        {
            while (true)
            {
                var read = await reader.ReadAsync(buffer.AsMemory(), CancellationToken.None).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                length += read;
                if (length > maxLength)
                {
                    return new CappedText(string.Empty, length, TooLarge: true);
                }

                builder.Append(buffer, 0, read);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // A broken or closed pipe ends the output.
        }

        return new CappedText(builder.ToString(), length, TooLarge: false);
    }

    /// <summary>Reads standard error to the end and keeps nothing (a full pipe would block the program).</summary>
    private static async Task DrainAsync(StreamReader reader)
    {
        var buffer = new char[BufferLength];
        try
        {
            while (await reader.ReadAsync(buffer.AsMemory(), CancellationToken.None).ConfigureAwait(false) > 0)
            {
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // A broken or closed pipe ends it.
        }
    }

    private static void KillTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException or NotSupportedException)
        {
            // Already gone, or a process of the tree could not be ended.
        }
    }

    private static void CloseQuietly(StreamWriter writer)
    {
        try
        {
            writer.Close();
        }
        catch (IOException)
        {
            // The program has closed its end already.
        }
    }

    /// <summary>
    /// Waits for <paramref name="tasks"/> (pipe reads) to end, at most for the grace period; reads that are still pending
    /// are left behind (a process outside the tree may keep a pipe open) and their faults observed.
    /// </summary>
    private async Task SettleAsync(params Task[] tasks)
    {
        var all = Task.WhenAll(tasks);
        await Task.WhenAny(all, Task.Delay(_killGrace, CancellationToken.None)).ConfigureAwait(false);
        if (!all.IsCompleted)
        {
            _ = all.ContinueWith(static task => _ = task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
    }

    private readonly record struct CappedText(string Text, int Length, bool TooLarge);
}
