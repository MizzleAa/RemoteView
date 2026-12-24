using System.Globalization;

namespace RemoteView.Core.Formats;

/// <summary>
/// The root attributes of a mRemoteNG <c>confCons.xml</c> (docs/plans/M4.md appendix A.1). They decide how the file
/// is decrypted. Values are as written in the file (no defaults applied), except where noted.
/// </summary>
/// <param name="ConfVersion">The format version (for example 2.6). 0 when the file is encrypted as a whole.</param>
/// <param name="IsWholeFileEncrypted">
/// The whole file is one encrypted text (very old files, legacy AES-CBC). The other values are unknown until it is
/// decrypted.
/// </param>
/// <param name="EncryptionEngine">The <c>EncryptionEngine</c> attribute (AES, Twofish, Serpent) or null.</param>
/// <param name="BlockCipherMode">The <c>BlockCipherMode</c> attribute (GCM, CCM, EAX) or null.</param>
/// <param name="KdfIterations">
/// The <c>KdfIterations</c> attribute, 0 when missing or not a number, <see cref="int.MaxValue"/> when larger.
/// </param>
/// <param name="FullFileEncryption">The <c>FullFileEncryption</c> attribute ("true"/"True").</param>
/// <param name="KeyProtection">The <c>KeyProtection</c> attribute ("Dpapi" in mRemoteNG 1.78.2) or null.</param>
/// <param name="Protected">
/// The <c>Protected</c> attribute: "ThisIsNotProtected" or "ThisIsProtected" encrypted with the master password.
/// Not a secret by itself, but it allows guessing the master password offline, so <see cref="ToString"/> masks it.
/// </param>
public sealed record MremoteNgHeader(
    decimal ConfVersion,
    bool IsWholeFileEncrypted,
    string? EncryptionEngine,
    string? BlockCipherMode,
    int KdfIterations,
    bool FullFileEncryption,
    string? KeyProtection,
    string? Protected)
{
    /// <summary>The newest format version this importer was written against (mRemoteNG 1.78.2, ConfVersion 2.9).</summary>
    public const decimal NewestKnownVersion = 2.9m;

    /// <summary>The oldest supported format version (CM-09).</summary>
    public const decimal OldestSupportedVersion = 2.0m;

    /// <summary>From this version the root names the engine and mode; older files use legacy AES-CBC.</summary>
    public const decimal FirstAeadVersion = 2.6m;

    /// <summary>The header of a file that is encrypted as a whole (nothing is readable before it is decrypted).</summary>
    public static MremoteNgHeader WholeFileEncrypted { get; } = new(0m, true, null, null, 0, false, null, null);

    /// <summary>True when the body is one encrypted text (<see cref="FullFileEncryption"/> counts from 2.6, as in mRemoteNG).</summary>
    public bool HasEncryptedBody => FullFileEncryption && ConfVersion >= FirstAeadVersion;

    public override string ToString() => string.Create(
        CultureInfo.InvariantCulture,
        $"MremoteNgHeader {{ ConfVersion = {ConfVersion}, IsWholeFileEncrypted = {IsWholeFileEncrypted}, EncryptionEngine = {EncryptionEngine}, " +
        $"BlockCipherMode = {BlockCipherMode}, KdfIterations = {KdfIterations}, FullFileEncryption = {FullFileEncryption}, " +
        $"KeyProtection = {KeyProtection}, Protected = {(Protected is null ? "null" : Model.ProtectedSecret.Mask)} }}");
}
