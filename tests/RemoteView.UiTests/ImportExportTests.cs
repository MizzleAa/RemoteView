using System.Security.Cryptography;
using System.Text;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;
using RemoteView.Core.Model;

namespace RemoteView.UiTests;

/// <summary>
/// M4 step 6 end to end (CM-09, CM-10), with the scripted file dialogs (REMOTEVIEW_TEST_FILE_DIALOG, Debug builds) and
/// files in the test's temporary data folder only:
/// <list type="bullet">
/// <item>mRemoteNG: a first run, the empty state's "mRemoteNG에서 가져오기", a file protected by a (dummy) master password
/// — a wrong one is refused, the right one leads to the preview (counts, top level for an empty list) — then the import,
/// the result, and the connections in the list. The saved file holds no plaintext and the source file is unchanged.</item>
/// <item>.rdp: web-01 exported through ⋯ (UTF-16 LE with BOM, no password key), the 개발 folder exported into a folder,
/// then two of those files imported from the settings into "가져온 .rdp".</item>
/// </list>
/// UI Automation only; no session is opened.
/// </summary>
[Trait("Category", "UI")]
public sealed class ImportExportTests
{
    /// <summary>The app's log line of a finished import (the log file quotes the kind of file).</summary>
    private const string ImportSaved = "Import of \"MremoteNg\" saved";

    [Fact]
    public void MremoteNg_FirstRunLink_PasswordRetry_Preview_Import()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, ThemeMode.Light);
            var source = MremoteNgFixture.Write(Path.Combine(data, "confCons.xml"));
            var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source)));
            using (var app = AppSession.Launch(data, FileDialogScript.Environment(data)))
            {
                // First run: the empty state offers the import.
                var link = app.Find("EmptyState.ImportMremoteNg");
                app.Capture("empty-state-first-run-light");
                FileDialogScript.Answer(data, source);
                AppSession.Invoke(link);
                FileDialogScript.WaitTaken(app, data);
                var import = app.WaitForModal("Modal.Import");

                // The master password: a wrong one is refused (the box empties), the right one opens the file.
                var box = app.FindIn(import, "Modal.Import.MasterPassword");
                app.WaitUntil(() => box.IsEnabled && !box.IsOffscreen, "the master password box");
                AppSession.SetText(box, MremoteNgFixture.WrongPassword);
                AppSession.Invoke(app.FindIn(import, "Modal.Primary"));
                var error = app.FindIn(import, "Modal.Import.PasswordError");
                app.WaitUntil(() => !error.IsOffscreen && error.Name == "암호가 맞지 않습니다. 다시 입력하세요.", "the wrong password message");
                app.WaitUntil(() => box.IsEnabled, "the password box to take input again");
                AppSession.SetText(box, MremoteNgFixture.MasterPassword);
                AppSession.Invoke(app.FindIn(import, "Modal.Primary"));

                // The preview: counts, the top level (the list was empty, D4), the skipped SSH connection and the warning.
                WaitForPreview(app, import);
                Assert.Equal("3", app.FindIn(import, "Modal.Import.Summary.Connections").Name);
                Assert.Equal("폴더 1개", app.FindIn(import, "Modal.Import.Summary.Folders").Name);
                Assert.Equal("1", app.FindIn(import, "Modal.Import.Summary.Secrets").Name);
                Assert.Equal("1", app.FindIn(import, "Modal.Import.Summary.Skipped").Name);
                Assert.Equal("1", app.FindIn(import, "Modal.Import.Summary.Warnings").Name);
                Assert.True(app.FindIn(import, "Modal.Import.Destination.TopLevel").AsRadioButton().IsChecked);
                var issues = app.FindIn(import, "Modal.Import.Issues").FindAllChildren(cf => cf.ByControlType(ControlType.ListItem));
                Assert.Equal(["QA 서버 / qa-ssh · RDP가 아닌 연결(SSH2)", "QA 서버 / qa-db · 지원하지 않는 색 깊이를 바꿈"], issues.Select(row => row.Name));

                AppSession.Invoke(app.FindIn(import, "Modal.Primary")); // 가져오기
                var result = app.FindIn(import, "Modal.Import.Result");
                app.WaitUntil(() => !result.IsOffscreen, "the result");
                Assert.Equal("연결 3개와 폴더 1개를 최상위에 추가했습니다.", result.Name);
                Assert.Equal(1, app.CountInLog(ImportSaved));
                app.Capture("import-done-light");
                AppSession.Invoke(app.FindIn(import, "Modal.Primary")); // 확인
                app.WaitForClosed("Modal.Import");

                // The list has them at the top level.
                var list = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
                Assert.NotNull(TreeItem(list, "QA 서버"));
                Assert.NotNull(TreeItem(list, "qa-web"));
                Assert.NotNull(TreeItem(list, "qa-jump"));
                Assert.Null(TreeItem(list, "qa-ssh", wait: false));
                app.CloseModal(list);
            }

            var saved = File.ReadAllText(Path.Combine(data, "connections.json"));
            Assert.Contains("qa-web.contoso.test", saved, StringComparison.Ordinal);
            Assert.Contains("dpapi-user-v1", saved, StringComparison.Ordinal); // The imported password, protected for this account.
            AssertNoPlaintext(data);
            Assert.Equal(hash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source)))); // The source was never written.
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    /// <summary>
    /// [취소] while the passwords are decrypted (the progress step, held there by REMOTEVIEW_TEST_IMPORT_HOLD): the modal
    /// closes, the import stops, and nothing is added or saved.
    /// </summary>
    [Fact]
    public void MremoteNg_CancelWhileDecrypting_ChangesNothing()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.Seed(data, ThemeMode.Light);
            var source = MremoteNgFixture.Write(Path.Combine(data, "confCons.xml"));
            var connections = Path.Combine(data, "connections.json");
            var before = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(connections)));
            using (var app = AppSession.Launch(data, ImportHold.With(FileDialogScript.Environment(data), data)))
            {
                var settings = app.OpenFromSidebar("Sidebar.Settings", "Modal.Settings");
                AppSession.Select(app.FindIn(settings, "Modal.Settings.Section.ImportExport"));
                FileDialogScript.Answer(data, source);
                AppSession.Invoke(app.FindIn(settings, "Modal.Settings.Import.MremoteNg"));
                FileDialogScript.WaitTaken(app, data);
                var import = app.WaitForModal("Modal.Import");
                var box = app.FindIn(import, "Modal.Import.MasterPassword");
                app.WaitUntil(() => box.IsEnabled && !box.IsOffscreen, "the master password box");
                AppSession.SetText(box, MremoteNgFixture.MasterPassword);
                AppSession.Invoke(app.FindIn(import, "Modal.Primary"));

                // The progress step: the bar, "0 / 1", and only [취소] in the footer.
                ImportHold.WaitForProgress(app, import);
                Assert.Equal("저장된 암호를 푸는 중…", app.FindIn(import, "Modal.Import.BusyTitle").Name);
                Assert.Equal("0 / 1", app.FindIn(import, "Modal.Import.BusyDetail").Name);
                Assert.True(app.TryFind(import, "Modal.Primary") is null or { IsOffscreen: true }, "No primary button while decrypting.");
                var cancel = app.FindIn(import, "Modal.Secondary");
                Assert.Equal("취소", cancel.Name);

                AppSession.Invoke(cancel);
                app.WaitForClosed("Modal.Import");
                app.WaitUntil(() => app.CountInLog("mRemoteNG import cancelled; nothing changed") == 1, "the cancel to reach the import");
                Assert.Equal(0, app.CountInLog(ImportSaved));
                app.CloseModal(settings);

                // The list is as it was.
                var list = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
                Assert.NotNull(TreeItem(list, "web-01"));
                Assert.Null(TreeItem(list, "QA 서버", wait: false));
                Assert.Null(TreeItem(list, "qa-jump", wait: false));
                app.CloseModal(list);
            }

            Assert.Equal(before, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(connections)))); // Never saved.
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    [Fact]
    public void Rdp_ExportThenImport_RoundTrip()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.Seed(data, ThemeMode.Light);
            var exports = Directory.CreateDirectory(Path.Combine(data, "export")).FullName;
            var web = Path.Combine(exports, "web-01.rdp");
            var folder = Directory.CreateDirectory(Path.Combine(exports, "dev")).FullName;
            using (var app = AppSession.Launch(data, FileDialogScript.Environment(data)))
            {
                // One connection: ⋯ → .rdp 파일로 내보내기… → the file the user names.
                var list = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
                AppSession.Select(TreeItem(list, "web-01")!);
                FileDialogScript.Answer(data, web);
                AppSession.Invoke(app.FindIn(list, "Modal.ConnectionList.More"));
                AppSession.Invoke(app.FindMenuItem("Modal.ConnectionList.More.ExportRdp"));
                FileDialogScript.WaitTaken(app, data);
                app.WaitUntil(() => File.Exists(web), "web-01.rdp to be written");

                // A folder: every connection below it into the folder the user picks, then a short report in the footer
                // (M4 6a: a finished action's status, no extra modal).
                AppSession.Select(TreeItem(list, "개발")!);
                FileDialogScript.Answer(data, folder);
                AppSession.Invoke(app.FindIn(list, "Modal.ConnectionList.More"));
                AppSession.Invoke(app.FindMenuItem("Modal.ConnectionList.More.ExportRdp"));
                FileDialogScript.WaitTaken(app, data);
                var footer = app.FindIn(list, "Modal.FooterNote");
                app.WaitUntil(() => footer.Name == "연결 2개를 'dev' 폴더에 내보냈습니다 · 암호는 넣지 않았습니다", "the export status in the footer");
                app.CloseModal(list);
                Assert.Equal(["build-01.rdp", "test-vm.rdp"], Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));

                // mstsc's format: UTF-16 LE with BOM, CRLF, the host, and never a password key.
                var bytes = File.ReadAllBytes(web);
                Assert.Equal(new byte[] { 0xFF, 0xFE }, bytes[..2]);
                var text = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
                Assert.Contains("full address:s:web-01.contoso.test\r\n", text, StringComparison.Ordinal);
                Assert.Contains("username:s:admin\r\n", text, StringComparison.Ordinal);
                Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);

                // Back in: settings → 가져오기/내보내기 → .rdp 가져오기 with two of the files.
                var settings = app.OpenFromSidebar("Sidebar.Settings", "Modal.Settings");
                AppSession.Select(app.FindIn(settings, "Modal.Settings.Section.ImportExport"));
                FileDialogScript.Answer(data, web, Path.Combine(folder, "build-01.rdp"));
                AppSession.Invoke(app.FindIn(settings, "Modal.Settings.Import.Rdp"));
                var import = app.WaitForModal("Modal.Import");
                WaitForPreview(app, import);
                Assert.Equal("2", app.FindIn(import, "Modal.Import.Summary.Connections").Name);
                Assert.True(app.FindIn(import, "Modal.Import.Destination.NewFolder").AsRadioButton().IsChecked); // The list was not empty (D4).
                AppSession.Invoke(app.FindIn(import, "Modal.Primary"));
                var result = app.FindIn(import, "Modal.Import.Result");
                app.WaitUntil(() => !result.IsOffscreen, "the result");
                Assert.Equal("연결 2개를 '가져온 .rdp' 폴더에 추가했습니다.", result.Name);
                AppSession.Invoke(app.FindIn(import, "Modal.Primary"));
                app.WaitForClosed("Modal.Import");
                app.CloseModal(settings);

                list = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
                var imported = TreeItem(list, "가져온 .rdp")!;
                Assert.Equal(2, imported.FindAllChildren(cf => cf.ByControlType(ControlType.TreeItem)).Length);
                app.CloseModal(list);
            }

            AssertNoPlaintext(data);
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    /// <summary>Waits for the preview step (its first count is on screen; panels themselves are not in the UIA tree).</summary>
    internal static void WaitForPreview(AppSession app, Window import) =>
        app.WaitUntil(
            () => app.TryFind(import, "Modal.Import.Summary.Connections") is { IsOffscreen: false },
            "the import preview");

    /// <summary>
    /// The connection list row named <paramref name="name"/> (waits for it unless <paramref name="wait"/> is false). The tree
    /// is looked up again on every try: right after a change of the list (duplicate, delete) UI Automation can miss it
    /// once while the rows are rebuilt, and a tree that was not found then must not end the wait early.
    /// </summary>
    internal static AutomationElement? TreeItem(Window list, string name, bool wait = true)
    {
        AutomationElement? Find() => list.FindFirstDescendant(cf => cf.ByAutomationId("Modal.ConnectionList.Tree"))
            ?.FindFirstDescendant(cf => cf.ByName(name).And(cf.ByControlType(ControlType.TreeItem)));
        return wait ? Retry.WhileNull(Find, AppSession.Timeout, ignoreException: true).Result : Find();
    }

    /// <summary>No file of the data folder (connections, backups, logs, exports) holds the dummy password in plain text.</summary>
    private static void AssertNoPlaintext(string data)
    {
        foreach (var file in Directory.GetFiles(data, "*", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(file) == "confCons.xml")
            {
                continue; // The (encrypted) source fixture.
            }

            using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), detectEncodingFromByteOrderMarks: true);
            var text = reader.ReadToEnd();
            Assert.DoesNotContain(TestData.DummyPassword, text, StringComparison.Ordinal);
            Assert.DoesNotContain(MremoteNgFixture.MasterPassword, text, StringComparison.Ordinal);
            Assert.DoesNotContain(MremoteNgFixture.WrongPassword, text, StringComparison.Ordinal);
        }
    }
}
