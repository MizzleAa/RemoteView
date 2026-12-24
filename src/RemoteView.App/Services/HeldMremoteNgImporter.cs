#if DEBUG
using System.Diagnostics;
using System.IO;
using Microsoft.Extensions.Logging;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Formats;
using RemoteView.Core.Import;
using RemoteView.Core.Model;

namespace RemoteView.App.Services;

/// <summary>
/// UI tests only (<see cref="TestSwitches.ImportHold"/>, Debug builds): the real mRemoteNG importer, except that building
/// the plan holds right after its first progress report (0 of n passwords) until the release file exists or the import is
/// cancelled — at most two minutes. A real file is decrypted in milliseconds, so without the hold the progress step of the
/// import modal could neither be captured nor cancelled by a test. Everything else is the real importer: the same file is
/// read, unlocked, decrypted and mapped.
/// </summary>
internal sealed class HeldMremoteNgImporter(IMremoteNgImporter inner, string releasePath, ILogger<HeldMremoteNgImporter> logger)
    : IMremoteNgImporter
{
    private static readonly TimeSpan MaxHold = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(50);

    public IMremoteNgImportSession Open(string filePath) => new HeldSession(inner.Open(filePath), releasePath, logger);

    private sealed class HeldSession(IMremoteNgImportSession inner, string releasePath, ILogger logger) : IMremoteNgImportSession
    {
        public MremoteNgHeader Header => inner.Header;

        public MremoteNgEncryption Encryption => inner.Encryption;

        public bool IsUnlocked => inner.IsUnlocked;

        public bool TryUnlock(string masterPassword) => inner.TryUnlock(masterPassword);

        public ImportPlan BuildPlan(InheritedSettings inherited, IProgress<ImportProgress>? progress, CancellationToken cancellationToken) =>
            inner.BuildPlan(inherited, new HoldingProgress(progress, releasePath, logger, cancellationToken), cancellationToken);

        public void Dispose() => inner.Dispose();
    }

    /// <summary>Passes every report on; the first one with passwords to decrypt then waits (on the importing thread).</summary>
    private sealed class HoldingProgress(IProgress<ImportProgress>? inner, string releasePath, ILogger logger, CancellationToken cancellationToken)
        : IProgress<ImportProgress>
    {
        private int _held;

        public void Report(ImportProgress value)
        {
            inner?.Report(value);
            if (value.Total == 0 || Interlocked.Exchange(ref _held, 1) == 1)
            {
                return;
            }

            logger.LogWarning("Test switch: the mRemoteNG import holds at {Done}/{Total} until it is released or cancelled", value.Done, value.Total);
            var held = Stopwatch.StartNew();
            while (!File.Exists(releasePath) && held.Elapsed < MaxHold)
            {
                cancellationToken.WaitHandle.WaitOne(Poll);
                cancellationToken.ThrowIfCancellationRequested();
            }

            logger.LogWarning("Test switch: the mRemoteNG import goes on after {ElapsedMs} ms", held.ElapsedMilliseconds);
        }
    }
}
#endif
