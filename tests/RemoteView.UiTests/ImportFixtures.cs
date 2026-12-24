using System.Security;
using System.Security.Cryptography;
using System.Text;

namespace RemoteView.UiTests;

/// <summary>
/// A synthetic mRemoteNG <c>confCons.xml</c> for the import UI tests (format of docs/plans/M4.md appendix A.1/A.2, written
/// from scratch with .NET crypto only): ConfVersion 2.5, legacy AES-128-CBC with key MD5(master password) — a file
/// protected by a user master password, so the import asks for it. Dummy values only; hosts are .test / .invalid names
/// that are never contacted.
/// </summary>
internal static class MremoteNgFixture
{
    /// <summary>The dummy master password the fixture is protected with.</summary>
    public const string MasterPassword = "Dummy-Master-1";

    /// <summary>A wrong master password (the retry path).</summary>
    public const string WrongPassword = "Dummy-Wrong-1";

    /// <summary>
    /// Writes the fixture: folder "QA 서버" (qa-web with a stored dummy password, qa-db with 256 colors → a warning, qa-ssh
    /// → skipped) and qa-jump at the top level. 3 connections, 1 folder, 1 password, 1 skipped, 1 warning.
    /// </summary>
    public static string Write(string path)
    {
        var body =
            "<Node Name=\"QA 서버\" Type=\"Container\" Expanded=\"true\">" +
            Connection("qa-web", "qa-web.contoso.test", "RDP", 3389, ("Username", "qa-admin"), ("Domain", "LAB"), ("Password", Encrypt(TestData.DummyPassword)), ("Colors", "Colors32Bit")) +
            Connection("qa-db", "qa-db.contoso.test", "RDP", 3390, ("Colors", "Colors256")) +
            Connection("qa-ssh", "qa-ssh.contoso.test", "SSH2", 22) +
            "</Node>" +
            Connection("qa-jump", AppSession.SmokeHost, "RDP", 3389);
        var xml =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n" +
            "<Connections Name=\"Connections\" Export=\"false\" EncryptionEngine=\"AES\" BlockCipherMode=\"GCM\" KdfIterations=\"1000\" " +
            $"FullFileEncryption=\"false\" Protected=\"{Encrypt("ThisIsProtected")}\" ConfVersion=\"2.5\">\r\n{body}\r\n</Connections>";
        File.WriteAllText(path, xml, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    /// <summary>An XML file that is not a mRemoteNG connection file (the import's failed step: "…이 아닙니다").</summary>
    public static string WriteNotMremoteNg(string path)
    {
        File.WriteAllText(path, "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<Settings Theme=\"Dark\" />\r\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    /// <summary>base64(IV ‖ AES-128-CBC/PKCS7(UTF-8 text)), key = MD5(UTF-8 master password) — mRemoteNG's legacy format.</summary>
    private static string Encrypt(string plaintext)
    {
#pragma warning disable CA5351 // mRemoteNG's legacy key derivation; a dummy fixture only.
        var key = MD5.HashData(Encoding.UTF8.GetBytes(MasterPassword));
#pragma warning restore CA5351
        using var aes = Aes.Create();
        aes.Key = key;
        var iv = RandomNumberGenerator.GetBytes(16);
        var cipher = aes.EncryptCbc(Encoding.UTF8.GetBytes(plaintext), iv, PaddingMode.PKCS7);
        return Convert.ToBase64String([.. iv, .. cipher]);
    }

    private static string Connection(string name, string host, string protocol, int port, params (string Name, string Value)[] attributes) =>
        $"<Node Name=\"{Escape(name)}\" Type=\"Connection\" Hostname=\"{Escape(host)}\" Protocol=\"{protocol}\" Port=\"{port}\"" +
        string.Concat(attributes.Select(attribute => $" {attribute.Name}=\"{Escape(attribute.Value)}\"")) + " />";

    private static string Escape(string value) => SecurityElement.Escape(value) ?? string.Empty;
}

/// <summary>
/// The app's scripted file dialogs (REMOTEVIEW_TEST_FILE_DIALOG, Debug builds): the test writes the paths the next dialog
/// returns, then clicks; the app reads and deletes the file. Lives in the test's temporary data folder.
/// </summary>
internal static class FileDialogScript
{
    public const string Variable = "REMOTEVIEW_TEST_FILE_DIALOG";

    public static string PathIn(string dataDirectory) => Path.Combine(dataDirectory, "file-dialog-answer.txt");

    /// <summary>The environment that turns the switch on for an app launched with <paramref name="dataDirectory"/>.</summary>
    public static Dictionary<string, string> Environment(string dataDirectory) => new() { [Variable] = PathIn(dataDirectory) };

    /// <summary>The next file dialog returns <paramref name="paths"/>.</summary>
    public static void Answer(string dataDirectory, params string[] paths) =>
        File.WriteAllLines(PathIn(dataDirectory), paths, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    /// <summary>Waits until the app took the answer (the dialog ran).</summary>
    public static void WaitTaken(AppSession app, string dataDirectory) =>
        app.WaitUntil(() => !File.Exists(PathIn(dataDirectory)), "the file dialog to take its answer");
}

/// <summary>
/// The app's import hold (REMOTEVIEW_TEST_IMPORT_HOLD, Debug builds): an mRemoteNG import waits at its progress step —
/// right after reporting "0 of n passwords" — until the release file exists or the import is cancelled. A real file is
/// decrypted in milliseconds, so this is how a test sees the progress step and presses its [취소]. The release file lives
/// in the test's temporary data folder.
/// </summary>
internal static class ImportHold
{
    public const string Variable = "REMOTEVIEW_TEST_IMPORT_HOLD";

    public static string ReleasePath(string dataDirectory) => Path.Combine(dataDirectory, "import-hold-release.txt");

    /// <summary><paramref name="environment"/> with the switch on for an app launched with <paramref name="dataDirectory"/>.</summary>
    public static Dictionary<string, string> With(Dictionary<string, string> environment, string dataDirectory)
    {
        environment[Variable] = ReleasePath(dataDirectory);
        return environment;
    }

    /// <summary>The next mRemoteNG import holds at its progress step.</summary>
    public static void Arm(string dataDirectory) => File.Delete(ReleasePath(dataDirectory));

    /// <summary>A held import goes on (and the next ones do not hold until <see cref="Arm"/>).</summary>
    public static void Release(string dataDirectory) => File.WriteAllText(ReleasePath(dataDirectory), string.Empty);

    /// <summary>Waits for the held progress step: "저장된 암호를 푸는 중…" with "0 / n" under the bar.</summary>
    public static void WaitForProgress(AppSession app, FlaUI.Core.AutomationElements.Window import) =>
        app.WaitUntil(
            () => app.TryFind(import, "Modal.Import.Progress") is { IsOffscreen: false }
                && app.TryFind(import, "Modal.Import.BusyDetail") is { IsOffscreen: false } detail
                && detail.Name.StartsWith("0 / ", StringComparison.Ordinal),
            "the decryption progress");
}
