using System.Globalization;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using RemoteView.Core.Model;
using RemoteView.Infrastructure.Storage;

namespace RemoteView.UiTests;

/// <summary>
/// Batch connect (CM-05, M4 D7) in the real app, with saved connections to the smoke host only (rv-smoke.invalid: DNS
/// fails at once; this PC and real computers are never contacted):
/// <list type="bullet">
/// <item>two rows selected with Shift+↓ open as two tabs one second apart (the app log's open times), then the folder's
/// [폴더 연결] opens only the third one — the two open ones are shown, not opened again;</item>
/// <item>a running batch goes on after the list closed; the list opened again shows it (snapshot), its [중지] drops the
/// rest (nothing opens any more), and the folder started again opens only what is left (dark snapshot).</item>
/// </list>
/// Real keyboard input reaches the app only (<see cref="GuardedInput"/>).
/// </summary>
[Trait("Category", "UI")]
public sealed class BatchConnectTests
{
    private const string Folder = "일괄 연결";
    private static readonly string[] Names = ["smoke-a", "smoke-b", "smoke-c"];

    [Fact]
    public void SelectedRowsAndAFolder_OpenOneSecondApart_AndOpenOnesAreNotOpenedAgain()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            Seed(data, Names);
            using var app = AppSession.Launch(data);

            // smoke-a, then Shift+↓: two rows selected, the primary button says so.
            var list = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
            app.WaitForFocus("Modal.ConnectionList.Search"); // The modal's own first focus comes after it appears.
            var first = ImportExportTests.TreeItem(list, "smoke-a")!;
            AppSession.Select(first);
            app.Focus(first);
            app.WaitUntil(() => first.Properties.HasKeyboardFocus.ValueOrDefault, "the first row to have the keyboard focus");
            app.Press(VirtualKeyShort.SHIFT, VirtualKeyShort.DOWN);
            var primary = app.FindIn(list, "Modal.Primary");
            var two = Retry.WhileFalse(() => primary.Name == "2개 연결", AppSession.Timeout).Result;
            Assert.True(
                two,
                $"After Shift+↓ the primary button reads '{primary.Name}'; selected rows: " +
                string.Join(", ", Names.Where(name => ImportExportTests.TreeItem(list, name, wait: false)?.Properties.ItemStatus.ValueOrDefault == "선택됨")));
            Assert.Equal("선택됨", ImportExportTests.TreeItem(list, "smoke-b")!.Properties.ItemStatus.Value);
            Assert.Contains("2개 선택됨", app.FindIn(list, "Modal.FooterNote").Name, StringComparison.Ordinal);
            AppSession.Invoke(primary);
            app.WaitForClosed("Modal.ConnectionList");

            app.WaitUntil(() => SessionLayoutTests.TabNames(app).Count == 2, "two tabs");
            app.WaitUntil(() => app.Visible("SessionStatus.Title").Count(title => title.Name == SessionLayoutTests.NetworkError) >= 1, "the network error screen");
            var opened = OpenTimes(app);
            Assert.Equal(["smoke-a", "smoke-b"], opened.Select(entry => entry.Name));
            Assert.True(
                opened[1].At - opened[0].At >= TimeSpan.FromMilliseconds(900),
                $"smoke-b opened {(opened[1].At - opened[0].At).TotalMilliseconds} ms after smoke-a (expected at least 1 s).");

            // The folder: [폴더 연결] queues all three; the two open ones are shown, only smoke-c opens.
            list = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
            AppSession.Select(ImportExportTests.TreeItem(list, Folder)!);
            primary = app.FindIn(list, "Modal.Primary");
            app.WaitUntil(() => primary.Name == "폴더 연결", "the primary button to read '폴더 연결'");
            AppSession.Invoke(primary);
            app.WaitForClosed("Modal.ConnectionList");

            app.WaitUntil(() => SessionLayoutTests.TabNames(app).Count == 3, "three tabs");
            Assert.Equal(Names, SessionLayoutTests.TabNames(app).Order(StringComparer.Ordinal));
            Assert.Equal(Names, OpenTimes(app).Select(entry => entry.Name));
            Assert.Equal(3, app.CountInLog("Rdp host handle created"));
            Assert.Equal(1, app.CountInLog("Batch connect: 2 connections queued"));
            Assert.Equal(1, app.CountInLog("Batch connect: 3 connections queued"));
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    [Fact]
    public void RunningBatch_StopInTheReopenedList_OpensNoMore_ThenTheFolderOpensOnlyTheRest()
    {
        string[] names = [.. Enumerable.Range(1, 10).Select(number => $"smoke-{number}")]; // The most without the question (D7).
        var data = AppSession.NewDataDirectory();
        try
        {
            Seed(data, names);
            using var app = AppSession.Launch(data);

            // [폴더 연결]: the list closes at once, the first tab opens, the others follow one second apart.
            ConnectFolder(app);
            app.WaitUntil(() => app.CountInLog("Rdp host handle created") >= 1, "the first session");

            // The list opened again during the batch shows it (the batch outlives the list that started it).
            var list = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
            var notice = app.FindIn(list, "Modal.ConnectionList.BatchNotice");
            app.WaitUntil(() => !notice.IsOffscreen, "the batch notice");
            Assert.Matches("^남은 연결 [1-9]개를 1초 간격으로 여는 중입니다$", notice.Name);
            app.Capture("connection-list-batch-light");

            // [중지]: the rest is dropped; the footer says how many, the list stays open.
            AppSession.Invoke(app.FindIn(list, "Modal.ConnectionList.StopBatch"));
            var footer = app.FindIn(list, "Modal.FooterNote");
            app.WaitUntil(() => footer.Name.StartsWith("일괄 연결을 멈췄습니다", StringComparison.Ordinal), "the stopped status");
            app.WaitUntil(() => app.TryFind(list, "Modal.ConnectionList.BatchNotice") is null or { IsOffscreen: true }, "the notice to go");
            var dropped = int.Parse(footer.Name.Split("열지 않은 연결 ", 2)[1].TrimEnd('개'), CultureInfo.InvariantCulture);
            Assert.InRange(dropped, 2, names.Length - 1); // Some left, enough for the second batch below to still run.
            app.CloseModal(list);

            // Nothing opens any more (two intervals and more).
            Thread.Sleep(TimeSpan.FromSeconds(2.5));
            var opened = names.Length - dropped;
            Assert.Equal(opened, OpenTimes(app).Count);
            Assert.Equal(opened, AllTabNames(app).Count);
            Assert.Equal(1, app.CountInLog($"Batch connect stopped by the user ({dropped} connections not opened)"));

            // Dark theme, then the folder again: the open ones are only shown, the rest open one second apart. The list
            // opened meanwhile shows the notice (dark snapshot); this time the batch runs to its end.
            var settings = app.OpenFromSidebar("Sidebar.Settings", "Modal.Settings");
            AppSession.Select(app.FindIn(settings, "Modal.Settings.Theme.Dark"));
            app.WaitUntil(() => app.FindIn(settings, "Modal.Settings.Theme.Dark").AsRadioButton().IsChecked == true, "the dark theme");
            app.CloseModal(settings);
            ConnectFolder(app);
            list = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
            notice = app.FindIn(list, "Modal.ConnectionList.BatchNotice");
            app.WaitUntil(() => !notice.IsOffscreen, "the batch notice of the second batch");
            app.Capture("connection-list-batch-dark");
            app.CloseModal(list);

            app.WaitUntil(() => OpenTimes(app).Count == names.Length, "every connection of the folder to be open");
            Assert.Equal(names, OpenTimes(app).Select(entry => entry.Name)); // Tree order, each one once.
            app.WaitUntil(() => AllTabNames(app).Count == names.Length, "a tab for every connection");

            // The last session creates its host once it is laid out (just after its open line): one host per connection,
            // none created again for the ones that were open already.
            app.WaitUntil(() => app.CountInLog("Rdp host handle created") >= names.Length, "a host for every session");
            Assert.Equal(names.Length, app.CountInLog("Rdp host handle created"));
            Assert.Equal(2, app.CountInLog($"Batch connect: {names.Length} connections queued"));
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    /// <summary>Folder "일괄 연결" with saved connections to the smoke host (in this order), light theme.</summary>
    internal static void Seed(string data, IReadOnlyList<string> names)
    {
        var folder = new FolderNode { Id = Guid.NewGuid(), Name = Folder, Order = 0 };
        var nodes = new List<Node> { folder };
        nodes.AddRange(names.Select((name, index) => new ConnectionNode
        {
            Id = Guid.NewGuid(),
            ParentId = folder.Id,
            Name = name,
            Host = AppSession.SmokeHost,
            Order = index,
        }));
        new JsonConnectionStore(Path.Combine(data, "connections.json")).Save(new ConnectionDocument { Nodes = nodes });
        TestData.SeedSettings(data, ThemeMode.Light);
    }

    /// <summary>The connection list: the folder selected, [폴더 연결]; waits until the list closed.</summary>
    private static void ConnectFolder(AppSession app)
    {
        var list = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
        AppSession.Select(ImportExportTests.TreeItem(list, Folder)!);
        var primary = app.FindIn(list, "Modal.Primary");
        app.WaitUntil(() => primary.Name == "폴더 연결", "the primary button to read '폴더 연결'");
        AppSession.Invoke(primary);
        app.WaitForClosed("Modal.ConnectionList");
    }

    /// <summary>Every tab of the main window, also one scrolled out of the tab strip.</summary>
    private static IReadOnlyList<string> AllTabNames(AppSession app) =>
        [.. app.MainWindowElement().FindAllDescendants(cf => cf.ByAutomationId("SessionTab")).Select(tab => tab.Name)];

    /// <summary>"Session … opened for {name}" lines of the app log, in order, with their time stamps.</summary>
    private static List<(string Name, DateTime At)> OpenTimes(AppSession app)
    {
        var result = new List<(string, DateTime)>();
        foreach (var line in app.ReadLog().Split(Environment.NewLine))
        {
            var marker = line.IndexOf(" opened for ", StringComparison.Ordinal);
            if (marker < 0 || !line.Contains("Session ", StringComparison.Ordinal) || line.Length < 23)
            {
                continue;
            }

            var name = line[(marker + " opened for ".Length)..].Split(" (", 2)[0];
            result.Add((name, DateTime.ParseExact(line[..23], "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)));
        }

        return result;
    }
}
