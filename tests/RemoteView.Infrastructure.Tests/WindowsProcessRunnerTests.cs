using System.Diagnostics;
using System.Text;
using RemoteView.Infrastructure.Tailscale;

namespace RemoteView.Infrastructure.Tests;

/// <summary>
/// docs/plans/VPN.md D2 and §5.3: the process runner behind the Tailscale check, run with Windows' own <c>cmd.exe</c> only
/// (no Tailscale, no network). Long runs are finite loops of about half a minute (<see cref="LongLoop"/>), so even a
/// runner that failed to end the process tree would leave nothing running for long; the time assertions catch that failure.
/// </summary>
public sealed class WindowsProcessRunnerTests
{
    private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");

    /// <summary>
    /// A command that runs without output for about 30 seconds: 60 million turns, at about 2 million a second on the
    /// development PC (measured 2026-12-21; the former 100 million took about 50). Just long enough that a tree the runner
    /// failed to end outlasts the 10-second bound of the time assertions — also on a PC twice as fast — and short enough
    /// that such a leftover does not keep a core busy for long (review fix n5).
    /// </summary>
    private const string LongLoop = "for /l %i in (1,1,60000000) do @rem";

    private static readonly TimeSpan Plenty = TimeSpan.FromSeconds(30);

    [Fact]
    public void StartInfo_FullPathFixedArguments_NoShellNoWindow()
    {
        const string program = @"C:\Program Files\Tailscale\tailscale.exe";

        var startInfo = WindowsProcessRunner.CreateStartInfo(program, ["status", "--json"]);

        Assert.Equal(program, startInfo.FileName);
        Assert.Equal(["status", "--json"], startInfo.ArgumentList);
        Assert.Equal(string.Empty, startInfo.Arguments);
        Assert.False(startInfo.UseShellExecute);
        Assert.True(startInfo.CreateNoWindow);
        Assert.Equal(ProcessWindowStyle.Hidden, startInfo.WindowStyle);
        Assert.False(startInfo.ErrorDialog);
        Assert.Empty(startInfo.Verb);
        Assert.True(startInfo.RedirectStandardInput);
        Assert.True(startInfo.RedirectStandardOutput);
        Assert.True(startInfo.RedirectStandardError);
        Assert.Equal(Encoding.UTF8.WebName, startInfo.StandardOutputEncoding!.WebName);
        Assert.Equal(Encoding.UTF8.WebName, startInfo.StandardErrorEncoding!.WebName);
        Assert.Equal(@"C:\Program Files\Tailscale", startInfo.WorkingDirectory);
    }

    [Fact]
    public async Task Exited_CollectsTheOutputAndTheExitCode()
    {
        var result = await new WindowsProcessRunner().RunAsync(Cmd, ["/d", "/c", "echo rv-test-output& exit 3"], Plenty, 1000, TestContext.Current.CancellationToken);

        Assert.Equal(ProcessRunStatus.Exited, result.Status);
        Assert.Equal(3, result.ExitCode);
        Assert.Equal("rv-test-output\r\n", result.Output);
        Assert.Equal(result.Output.Length, result.OutputLength);
        Assert.Equal(0, result.ErrorCode);
    }

    [Fact]
    public async Task StandardError_IsDrainedAndDropped_NeverBlocks()
    {
        // About 300 KB on standard error: far more than a pipe holds, so an unread pipe would block the program.
        var result = await new WindowsProcessRunner().RunAsync(
            Cmd,
            ["/d", "/c", "(for /l %i in (1,1,25000) do @echo rv-test-error-0123456789 1>&2)& echo rv-test-output"],
            Plenty,
            1000,
            TestContext.Current.CancellationToken);

        Assert.Equal(ProcessRunStatus.Exited, result.Status);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("rv-test-output\r\n", result.Output);
    }

    [Fact]
    public async Task OutputUpToTheLimit_IsRead_OneCharacterMoreIsTooLarge()
    {
        // "echo 12345" prints 7 characters with the line break.
        var runner = new WindowsProcessRunner();
        var cancellationToken = TestContext.Current.CancellationToken;

        var atLimit = await runner.RunAsync(Cmd, ["/d", "/c", "echo 12345"], Plenty, 7, cancellationToken);
        var overLimit = await runner.RunAsync(Cmd, ["/d", "/c", "echo 12345"], Plenty, 6, cancellationToken);

        Assert.Equal(ProcessRunStatus.Exited, atLimit.Status);
        Assert.Equal("12345\r\n", atLimit.Output);
        Assert.Equal(ProcessRunStatus.TooLarge, overLimit.Status);
        Assert.Equal(7, overLimit.OutputLength);
        Assert.Equal(string.Empty, overLimit.Output);
    }

    [Fact]
    public async Task OutputOverTheLimit_IsTooLarge_AndTheProgramIsEnded()
    {
        // Endless-looking output (a million lines would take far longer than the assertion allows).
        var stopwatch = Stopwatch.StartNew();

        var result = await new WindowsProcessRunner(killGrace: TimeSpan.FromMinutes(2)).RunAsync(
            Cmd,
            ["/d", "/c", "for /l %i in (1,1,1000000) do @echo 0123456789"],
            Plenty,
            4096,
            TestContext.Current.CancellationToken);

        Assert.Equal(ProcessRunStatus.TooLarge, result.Status);
        Assert.True(result.OutputLength > 4096);
        Assert.Equal(string.Empty, result.Output);
        Assert.InRange(stopwatch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Timeout_KillsTheProcessTree()
    {
        // cmd starts a second cmd that inherits standard output and loops. The output ends only when both are gone, and
        // the runner waits for that (a long grace), so a quick result means the whole tree was ended.
        var stopwatch = Stopwatch.StartNew();

        var result = await new WindowsProcessRunner(killGrace: TimeSpan.FromMinutes(2)).RunAsync(
            Cmd,
            ["/d", "/c", Cmd + " /d /c " + LongLoop],
            TimeSpan.FromSeconds(1),
            1000,
            TestContext.Current.CancellationToken);

        Assert.Equal(ProcessRunStatus.TimedOut, result.Status);
        Assert.Equal(string.Empty, result.Output);
        Assert.InRange(stopwatch.Elapsed, TimeSpan.FromSeconds(0.9), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Cancelled_KillsTheProcessTree_AndThrows()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.CancelAfter(TimeSpan.FromSeconds(1));
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new WindowsProcessRunner(killGrace: TimeSpan.FromMinutes(2)).RunAsync(
            Cmd,
            ["/d", "/c", Cmd + " /d /c " + LongLoop],
            Plenty,
            1000,
            cancellation.Token));

        Assert.InRange(stopwatch.Elapsed, TimeSpan.FromSeconds(0.9), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task AlreadyCancelled_StartsNothing()
    {
        using var temp = new TempDirectory();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // A missing program would be StartFailed if a start were attempted.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new WindowsProcessRunner().RunAsync(temp.Combine("missing.exe"), [], Plenty, 1000, cancellation.Token));
    }

    [Fact]
    public async Task MissingProgram_IsStartFailed_WithTheWindowsError()
    {
        using var temp = new TempDirectory();

        var result = await new WindowsProcessRunner().RunAsync(temp.Combine("missing.exe"), ["status", "--json"], Plenty, 1000, TestContext.Current.CancellationToken);

        Assert.Equal(ProcessRunStatus.StartFailed, result.Status);
        Assert.Equal(2, result.ErrorCode); // ERROR_FILE_NOT_FOUND
        Assert.Equal(string.Empty, result.Output);
    }

    [Theory]
    [InlineData("cmd.exe")]
    [InlineData("tailscale.exe")]
    [InlineData(@"Tailscale\tailscale.exe")]
    [InlineData(@"\Program Files\Tailscale\tailscale.exe")]
    public async Task NotAFullPath_IsRefused_NeverSearched(string fileName)
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            new WindowsProcessRunner().RunAsync(fileName, [], Plenty, 1000, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Arguments_AreChecked()
    {
        var runner = new WindowsProcessRunner();
        var cancellationToken = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<ArgumentNullException>(() => runner.RunAsync(Cmd, null!, Plenty, 1000, cancellationToken));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => runner.RunAsync(Cmd, [], Plenty, 0, cancellationToken));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => runner.RunAsync(Cmd, [], TimeSpan.Zero, 1000, cancellationToken));
        Assert.Throws<ArgumentOutOfRangeException>(() => new WindowsProcessRunner(TimeSpan.FromSeconds(-2)));
    }

    [Fact]
    public void Result_ToString_LeavesTheOutputOut()
    {
        var text = new ProcessRunResult(ProcessRunStatus.Exited, 0, "rv-test-secret-output", 21).ToString();

        Assert.Equal("Exited (exit code 0, 21 chars, error 0)", text);
        Assert.DoesNotContain("rv-test-secret-output", text, StringComparison.Ordinal);
    }
}
