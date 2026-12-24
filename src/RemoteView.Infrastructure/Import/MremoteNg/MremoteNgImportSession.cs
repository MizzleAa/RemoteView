using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Formats;
using RemoteView.Core.Import;
using RemoteView.Core.Model;

namespace RemoteView.Infrastructure.Import.MremoteNg;

/// <summary>
/// One opened mRemoteNG file (see <see cref="IMremoteNgImportSession"/>). A file encrypted as a whole is decrypted when
/// it is unlocked and its header is read again from the decrypted XML (whose <c>Protected</c> must accept the same
/// password). <see cref="BuildPlan"/> decrypts the needed passwords with <see cref="Parallel"/> (one worker per core),
/// protects each right away with <see cref="ICredentialProtector"/> and keeps only a keyed fingerprint to compare them,
/// then maps the tree. Use from one thread at a time.
/// </summary>
internal sealed class MremoteNgImportSession : IMremoteNgImportSession
{
    private const int FingerprintKeySize = 32;

    /// <summary>The file as read (needed only to unlock a file encrypted as a whole). Released on Dispose.</summary>
    private string? _fileText;
    private readonly ICredentialProtector _protector;
    private readonly ILogger _logger;
    private string? _xml;
    private MremoteNgCrypto? _crypto;
    private IReadOnlyList<MremoteNgNode>? _nodes;
    private bool _disposed;

    /// <exception cref="ImportException">UnsupportedEncryption, Corrupt, FileTooLarge (see <see cref="IMremoteNgImporter.Open"/>).</exception>
    public MremoteNgImportSession(string fileText, MremoteNgHeader header, ICredentialProtector protector, ILogger logger)
    {
        _fileText = fileText;
        _protector = protector;
        _logger = logger;
        Header = header;

        if (header.IsWholeFileEncrypted)
        {
            // Nothing is readable yet: _crypto stays null until the whole file is decrypted.
            Encryption = MremoteNgEncryption.LegacyAesCbc;
            TryUnlockWholeFile(MremoteNgCrypto.DefaultPassword);
            return;
        }

        var crypto = MremoteNgCrypto.Create(header);
        try
        {
            Encryption = crypto.Encryption;
            _xml = fileText;

            // Read the tree now (when it is not encrypted) so a damaged file fails before any password prompt.
            _nodes = header.HasEncryptedBody ? null : MremoteNgXml.ReadNodes(fileText, NoEncryptedBody);
            if (crypto.Encryption == MremoteNgEncryption.Dpapi)
            {
                if (string.IsNullOrWhiteSpace(header.Protected))
                {
                    throw new ImportException(ImportErrorKind.Corrupt, "The DPAPI-protected file has no protection marker.", "Protected");
                }

                if (!crypto.TryUnlock(null))
                {
                    throw new ImportException(
                        ImportErrorKind.UnsupportedEncryption,
                        "The file was protected with DPAPI by another Windows account or on another PC.",
                        "Dpapi");
                }
            }
            else
            {
                crypto.TryUnlock(null);
            }

            _crypto = crypto;
            crypto = null;
            IsUnlocked = _crypto.IsUnlocked;
        }
        finally
        {
            crypto?.Dispose();
        }
    }

    public MremoteNgHeader Header { get; private set; }

    public MremoteNgEncryption Encryption { get; private set; }

    public bool IsUnlocked { get; private set; }

    public bool TryUnlock(string masterPassword)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsUnlocked)
        {
            return true;
        }

        if (string.IsNullOrEmpty(masterPassword))
        {
            return false;
        }

        var unlocked = _crypto is null ? TryUnlockWholeFile(masterPassword) : _crypto.TryUnlock(masterPassword);
        IsUnlocked = unlocked;
        _logger.LogInformation(
            unlocked ? "mRemoteNG master password accepted ({Encryption})" : "mRemoteNG master password rejected ({Encryption})",
            Encryption);
        return unlocked;
    }

    public ImportPlan BuildPlan(InheritedSettings inherited, IProgress<ImportProgress>? progress, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(inherited);
        if (!IsUnlocked)
        {
            throw new InvalidOperationException("The mRemoteNG file is locked: unlock it with its master password first.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var stopwatch = Stopwatch.StartNew();
        var crypto = _crypto!;
        var nodes = _nodes ??= MremoteNgXml.ReadNodes(_xml!, body => crypto.Decrypt(body)
            ?? throw new ImportException(ImportErrorKind.Corrupt, "The encrypted connection data could not be decrypted.", "FullFileEncryption"));

        var required = MremoteNgMapper.RequiredSecrets(nodes);
        var secrets = DecryptSecrets(crypto, required, progress, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        var plan = MremoteNgMapper.Map(
            nodes,
            new MremoteNgMapOptions(inherited, Header.ConfVersion, value => secrets.TryGetValue(value, out var secret) ? secret : null));
        _logger.LogInformation(
            "mRemoteNG import plan built: {Connections} connections, {Folders} folders, {Skipped} skipped, {Warnings} warnings, " +
            "{Passwords} passwords imported, {Failed} values not decrypted, {ElapsedMs} ms",
            plan.Connections,
            plan.Folders,
            plan.Skipped,
            plan.Warnings,
            plan.SecretsImported,
            secrets.Values.Count(secret => secret is null),
            stopwatch.ElapsedMilliseconds);
        return plan;
    }

    public void Dispose()
    {
        _disposed = true;
        _crypto?.Dispose();
        _crypto = null;
        _nodes = null;
        _xml = null;
        _fileText = null;
        IsUnlocked = false;
    }

    private static string NoEncryptedBody(string body) => throw new InvalidOperationException("The file has no encrypted body.");

    /// <summary>
    /// Decrypts the whole file with <paramref name="password"/> (legacy CBC), reads the decrypted header and checks its
    /// <c>Protected</c> with the same password. Only a successful attempt changes the session.
    /// </summary>
    private bool TryUnlockWholeFile(string password)
    {
        string? xml;
        using (var outer = MremoteNgCrypto.CreateWholeFile())
        {
            if (!outer.TryUnlock(password))
            {
                return false;
            }

            xml = outer.Decrypt(_fileText!);
        }

        if (xml is null || !xml.TrimStart(' ', '\t', '\r', '\n', '﻿').StartsWith('<'))
        {
            return false;
        }

        var header = MremoteNgXml.ReadHeader(xml);
        var inner = MremoteNgCrypto.Create(header);
        try
        {
            if (!inner.TryUnlock(inner.Encryption == MremoteNgEncryption.Dpapi ? null : password))
            {
                return false;
            }

            var nodes = header.HasEncryptedBody ? null : MremoteNgXml.ReadNodes(xml, NoEncryptedBody);
            _xml = xml;
            _nodes = nodes;
            Header = header;
            Encryption = inner.Encryption;
            _crypto = inner;
            inner = null;
            IsUnlocked = true;
            return true;
        }
        finally
        {
            inner?.Dispose();
        }
    }

    /// <summary>
    /// Decrypts every value in parallel and protects each password at once; the plaintext is dropped right after. A
    /// keyed hash (random key per call, cleared afterwards) lets the mapper compare passwords without them.
    /// </summary>
    private ConcurrentDictionary<string, MremoteNgSecret?> DecryptSecrets(
        MremoteNgCrypto crypto,
        IReadOnlyCollection<string> values,
        IProgress<ImportProgress>? progress,
        CancellationToken cancellationToken)
    {
        var results = new ConcurrentDictionary<string, MremoteNgSecret?>(StringComparer.Ordinal);
        var total = values.Count;
        progress?.Report(new ImportProgress(0, total));
        if (total == 0)
        {
            return results;
        }

        var fingerprintKey = RandomNumberGenerator.GetBytes(FingerprintKeySize);
        var done = 0;
        var reported = 0;
        var step = Math.Max(1, total / 100);
        var gate = new Lock();
        var options = new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Environment.ProcessorCount };
        try
        {
            Parallel.ForEach(values, options, value =>
            {
                results[value] = Protect(crypto.Decrypt(value), fingerprintKey);
                var count = Interlocked.Increment(ref done);
                if (progress is not null && (count == total || count % step == 0))
                {
                    lock (gate)
                    {
                        if (count > reported)
                        {
                            reported = count;
                            progress.Report(new ImportProgress(count, total));
                        }
                    }
                }
            });
        }
        catch (AggregateException ex) when (ex.InnerExceptions.Count > 0)
        {
            ExceptionDispatchInfo.Capture(ex.InnerExceptions[0]).Throw();
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(fingerprintKey);
        }

        return results;
    }

    private MremoteNgSecret? Protect(string? plaintext, byte[] fingerprintKey)
    {
        if (plaintext is null)
        {
            return null;
        }

        if (plaintext.Length == 0)
        {
            return MremoteNgSecret.Empty;
        }

        var bytes = Encoding.UTF8.GetBytes(plaintext);
        try
        {
            var fingerprint = Convert.ToBase64String(HMACSHA256.HashData(fingerprintKey, bytes));
            return new MremoteNgSecret(_protector.Protect(plaintext), fingerprint);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }
}
