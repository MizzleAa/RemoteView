using System.Text;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.WindowsAPI;

namespace RemoteView.UiTests;

/// <summary>
/// M4 6a commands of the connection list in the real app (CM-05, CM-10), with saved connections to the smoke host only
/// and no session opened:
/// <list type="bullet">
/// <item>the row menu (a real right click) duplicates a connection: the copy "(복사본)" lands right below it, selected,
/// and is saved; Ctrl+D (real keys) on the original makes "(복사본 2)";</item>
/// <item>several rows with the real mouse: click, Shift+click (range), Ctrl+click (out again); a right click inside the
/// selection keeps it and the row menu names it ("2개 연결");</item>
/// <item>the row menu exports a connection to .rdp: the path comes from the scripted file dialog
/// (REMOTEVIEW_TEST_FILE_DIALOG, Debug builds — the real common dialog is checked by hand, TESTING QA-30); the file is
/// mstsc's format without a password key, and the footer says so briefly (snapshot of the status).</item>
/// </list>
/// </summary>
[Trait("Category", "UI")]
public sealed class ConnectionListCommandTests
{
    [Fact]
    public void RowMenu_DuplicateAndCtrlD_ThenExportToRdp_ReportedInTheFooter()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            BatchConnectTests.Seed(data, ["smoke-a", "smoke-b"]);
            var exported = Path.Combine(Directory.CreateDirectory(Path.Combine(data, "export")).FullName, "smoke-b.rdp");
            using var app = AppSession.Launch(data, FileDialogScript.Environment(data));
            var list = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
            app.WaitForFocus("Modal.ConnectionList.Search");

            // Right click on a row outside the selection selects it alone and opens the row menu → 복제.
            app.RightClick(ImportExportTests.TreeItem(list, "smoke-a")!);
            Assert.Equal("연결", app.FindMenuItem("Modal.ConnectionList.RowMenu.Connect").Name);
            AppSession.Invoke(app.FindMenuItem("Modal.ConnectionList.RowMenu.Duplicate"));
            var copy = ImportExportTests.TreeItem(list, "smoke-a (복사본)")
                ?? throw new InvalidOperationException("The copy row did not appear. " + Diagnose(app, list));
            app.WaitUntil(() => copy.Properties.ItemStatus.ValueOrDefault == "선택됨", "the copy to be selected");
            Assert.Equal(["smoke-a", "smoke-a (복사본)", "smoke-b"], RowNames(list));
            app.WaitUntil(() => SavedText(data).Contains("smoke-a (복사본)", StringComparison.Ordinal), "the copy to be saved");

            // Ctrl+D on the original: the next free name, right below it.
            var original = ImportExportTests.TreeItem(list, "smoke-a")!;
            AppSession.Select(original);
            app.Focus(original);
            app.WaitUntil(() => original.Properties.HasKeyboardFocus.ValueOrDefault, "smoke-a to have the keyboard focus");
            app.Press(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_D);
            app.WaitUntil(() => ImportExportTests.TreeItem(list, "smoke-a (복사본 2)", wait: false) is not null, "the second copy");
            Assert.Equal(["smoke-a", "smoke-a (복사본 2)", "smoke-a (복사본)", "smoke-b"], RowNames(list));

            // Several rows with the real mouse: a click, Shift+click (the range), Ctrl+click (one out again); a right click
            // inside the selection keeps it and the menu names it.
            var primary = app.FindIn(list, "Modal.Primary");
            app.Click(ImportExportTests.TreeItem(list, "smoke-a (복사본 2)")!);
            app.WaitUntil(() => primary.Name == "연결", "one row selected");
            app.Click(ImportExportTests.TreeItem(list, "smoke-b")!, VirtualKeyShort.SHIFT);
            app.WaitUntil(() => primary.Name == "3개 연결", "the Shift+click range");
            app.Click(ImportExportTests.TreeItem(list, "smoke-a (복사본)")!, VirtualKeyShort.CONTROL);
            app.WaitUntil(() => primary.Name == "2개 연결", "the Ctrl+click to take a row out");
            Assert.Equal(["smoke-a (복사본 2)", "smoke-b"], SelectedNames(list));
            app.RightClick(ImportExportTests.TreeItem(list, "smoke-b")!);
            Assert.Equal("2개 연결", app.FindMenuItem("Modal.ConnectionList.RowMenu.Connect").Name);
            app.Press(VirtualKeyShort.ESCAPE);
            app.WaitUntil(() => !app.IsMenuItemShown("Modal.ConnectionList.RowMenu.Connect"), "the row menu to close");
            Assert.Equal(["smoke-a (복사본 2)", "smoke-b"], SelectedNames(list));

            // Row menu → .rdp 파일로 내보내기… for smoke-b alone: the file the (scripted) save dialog names, then a short
            // footer status.
            AppSession.Select(ImportExportTests.TreeItem(list, "smoke-b")!);
            app.WaitUntil(() => primary.Name == "연결", "smoke-b alone");
            app.RightClick(ImportExportTests.TreeItem(list, "smoke-b")!);
            FileDialogScript.Answer(data, exported);
            AppSession.Invoke(app.FindMenuItem("Modal.ConnectionList.RowMenu.ExportRdp"));
            FileDialogScript.WaitTaken(app, data);
            var footer = app.FindIn(list, "Modal.FooterNote");
            app.WaitUntil(() => footer.Name == "smoke-b.rdp로 내보냈습니다 · 암호는 넣지 않았습니다", "the export status in the footer");
            app.Capture("connection-list-exported-light");

            var bytes = File.ReadAllBytes(exported);
            Assert.Equal(new byte[] { 0xFF, 0xFE }, bytes[..2]); // mstsc's format: UTF-16 LE with BOM, CRLF.
            var text = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            Assert.Contains("full address:s:" + AppSession.SmokeHost + "\r\n", text, StringComparison.Ordinal);
            Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);

            // The next selection brings the summary back.
            AppSession.Select(ImportExportTests.TreeItem(list, "smoke-a")!);
            app.WaitUntil(() => footer.Name == "연결 4개", "the summary in the footer");
            app.CloseModal(list);
            Assert.Equal(0, app.CountInLog("Rdp host handle created")); // Nothing was connected.
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    /// <summary>What the list shows and what the app logged about it, for a failure message (no secrets: smoke data only).</summary>
    private static string Diagnose(AppSession app, Window list)
    {
        var rows = list.FindAllDescendants(cf => cf.ByControlType(ControlType.TreeItem))
            .Select(row => $"{row.Name}[{row.Properties.ItemStatus.ValueOrDefault}]");
        var modals = new[] { "Modal.Error", "Modal.Info", "Modal.Confirm" }.Where(id => app.TopLevel(id) is not null);
        var log = app.ReadLog().Split(Environment.NewLine)
            .Where(line => line.Contains("ERR", StringComparison.Ordinal) || line.Contains("WRN", StringComparison.Ordinal)
                || line.Contains("Exception", StringComparison.Ordinal) || line.Contains("save", StringComparison.OrdinalIgnoreCase));
        return $"Rows: {string.Join(", ", rows)}. Open modals: {string.Join(", ", modals)}. Log: {string.Join(" | ", log)}";
    }

    /// <summary>The names of the rows below the folder, in the order shown.</summary>
    private static string[] RowNames(Window list)
    {
        var folder = ImportExportTests.TreeItem(list, "일괄 연결")!;
        return [.. folder.FindAllChildren(cf => cf.ByControlType(ControlType.TreeItem)).Select(row => row.Name)];
    }

    /// <summary>The rows below the folder that are part of the selection (UI Automation item status "선택됨").</summary>
    private static string[] SelectedNames(Window list)
    {
        var folder = ImportExportTests.TreeItem(list, "일괄 연결")!;
        return
        [
            .. folder.FindAllChildren(cf => cf.ByControlType(ControlType.TreeItem))
                .Where(row => row.Properties.ItemStatus.ValueOrDefault == "선택됨")
                .Select(row => row.Name),
        ];
    }

    /// <summary>The saved connection file (written in the background; read with sharing).</summary>
    private static string SavedText(string data)
    {
        try
        {
            using var stream = new FileStream(Path.Combine(data, "connections.json"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (IOException)
        {
            return string.Empty; // Being replaced right now (atomic save): read it again.
        }
    }
}
