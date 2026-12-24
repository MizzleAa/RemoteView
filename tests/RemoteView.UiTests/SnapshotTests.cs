using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using RemoteView.Core.Model;

namespace RemoteView.UiTests;

/// <summary>
/// Design review snapshots (docs/TESTING.md §3): every screen in light, then in dark after switching the theme in the
/// settings modal (which also checks that the change applies immediately, SH-05). Output:
/// artifacts/screenshots/&lt;screen&gt;-&lt;theme&gt;.png. Data is seeded dummy data in a temporary folder; sessions are
/// quick connections to the smoke host only (they end on the network error screen). The import screens use a synthetic
/// confCons.xml in that folder, the scripted file dialogs (REMOTEVIEW_TEST_FILE_DIALOG) and the import hold
/// (REMOTEVIEW_TEST_IMPORT_HOLD, the progress step stays until released); the import is cancelled at the preview, so the
/// seeded list stays the same for both themes. Only the very last step imports (the dark result).
/// </summary>
[Trait("Category", "UI")]
public sealed class SnapshotTests
{
    /// <summary>The scroll viewer of the connection editor's basic section (it must fit at 100% without scrolling).</summary>
    internal const string BasicScroll = "Modal.ConnectionEditor.BasicScroll";

    /// <summary>The automation ids of these connection editor fields.</summary>
    internal static IEnumerable<string> EditorFields(params string[] names) => names.Select(name => "Modal.ConnectionEditor." + name);

    [Fact]
    public void Screens_LightAndDark_AreCaptured()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.Seed(data, ThemeMode.Light);
            var fixture = MremoteNgFixture.Write(Path.Combine(data, "confCons.xml"));
            var written = new List<string>();
            var environment = ImportHold.With(FileDialogScript.Environment(data), data);

            // The app's own clipboard without a device link (GR step 2b, AppSession's default): no "클립보드의 링크 사용" from
            // whatever the person at the PC copied, and the system clipboard is never read — the app says so before any
            // modal opens (a build that ignores the switch stops here).
            using (var app = AppSession.Launch(data, environment))
            {
                app.WaitForOwnClipboard();
                CaptureAll(app, "light", written, data, fixture);

                // Switching the theme applies at once, even to the open settings modal.
                var settings = app.OpenFromSidebar("Sidebar.Settings", "Modal.Settings");
                AppSession.Select(app.FindIn(settings, "Modal.Settings.Theme.Dark"));
                app.WaitUntil(() => app.FindIn(settings, "Modal.Settings.Theme.Dark").AsRadioButton().IsChecked == true, "the dark theme");
                written.Add(app.Capture("settings-dark"));
                app.CloseModal(settings);

                CaptureAll(app, "dark", written, data, fixture);
                CaptureImportDone(app, written, data, fixture);
            }

            Assert.All(written, path => Assert.True(new FileInfo(path).Length > 0, path));
            Assert.Contains("\"theme\": \"dark\"", File.ReadAllText(Path.Combine(data, "settings.json")), StringComparison.Ordinal);
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    private static void CaptureAll(AppSession app, string theme, List<string> written, string data, string fixture)
    {
        written.Add(app.Capture($"empty-state-{theme}"));

        // Connection list, then the editor of a saved connection on top of it (basic and display sections).
        var list = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
        written.Add(app.Capture($"connection-list-{theme}"));
        CaptureListExtras(app, theme, written, list, data);
        AppSession.Select(TreeItem(app, list, "web-01"));
        AppSession.Invoke(app.FindIn(list, "Modal.ConnectionList.Edit"));
        var editor = app.WaitForModal("Modal.ConnectionEditor");

        // web-01 uses direct credentials: the whole basic section must fit at 100% without scrolling — with [Tailscale 기기]
        // on the host's label line, which every RDP connection has (review fix m4 of M8: Tailscale installed or not).
        app.AssertFitsWithoutScrolling(
            editor,
            BasicScroll,
            EditorFields("Name", "PickTailscaleDevice", "Host", "Port", "Folder", "Description", "Credentials.Mode", "UserName", "Password", "Domain", "RemovePassword"),
            "Editing web-01 (직접 입력)");
        AssertHostAndPortAligned(app, editor);

        written.Add(app.Capture($"connection-editor-{theme}"));
        AppSession.Select(app.FindIn(editor, "Modal.ConnectionEditor.Section.Display"));
        written.Add(app.Capture($"connection-editor-display-{theme}"));
        app.CloseModal(editor);

        // M4 step 5 (CM-07): db-01 inherits the 운영 folder's profile, file-01 uses a profile itself.
        editor = OpenEditor(app, list, "db-01", "Modal.ConnectionEditor");
        app.WaitUntil(
            () => app.FindIn(editor, "Modal.ConnectionEditor.Credentials.Inherited").Name.Contains("운영 관리자", StringComparison.Ordinal),
            "the inherited profile summary");
        written.Add(app.Capture($"connection-editor-inherited-{theme}"));
        app.CloseModal(editor);
        editor = OpenEditor(app, list, "file-01", "Modal.ConnectionEditor");
        app.WaitUntil(() => app.FindIn(editor, "Modal.ConnectionEditor.Credentials.ProfileAccount").Name == "dev", "the profile's account");
        written.Add(app.Capture($"connection-editor-profile-{theme}"));
        app.CloseModal(editor);

        // CM-08: the folder editor of 운영 (basic, then its credentials).
        var folder = OpenEditor(app, list, "운영", "Modal.FolderEditor");
        written.Add(app.Capture($"folder-editor-{theme}"));
        AppSession.Select(app.FindIn(folder, "Modal.FolderEditor.Section.Credentials"));
        written.Add(app.Capture($"folder-editor-credentials-{theme}"));
        app.CloseModal(folder);

        // Delete asks first (destructive button), cancelled here.
        AppSession.Select(TreeItem(app, list, "file-01"));
        AppSession.Invoke(app.FindIn(list, "Modal.ConnectionList.Delete"));
        var confirm = app.WaitForModal("Modal.Confirm");
        written.Add(app.Capture($"confirm-delete-{theme}"));
        app.CloseModal(confirm);

        // Search narrows the tree.
        AppSession.SetText(app.FindIn(list, "Modal.ConnectionList.Search"), "build");
        written.Add(app.Capture($"connection-list-search-{theme}"));
        app.CloseModal(list);

        var newConnection = app.OpenFromSidebar("Sidebar.NewConnection", "Modal.ConnectionEditor");
        written.Add(app.Capture($"connection-editor-new-{theme}"));

        // Review fix 2b m3: the kind selector takes room at the top of a new connection; with "직접 입력" (the tallest
        // basic form) every field must still fit at 100% without scrolling. Captured in that state too.
        AppSession.SelectComboItem(app.FindIn(newConnection, "Modal.ConnectionEditor.Credentials.Mode"), "Modal.ConnectionEditor.Credentials.Mode.Direct");
        app.WaitUntil(() => app.TryFind(newConnection, "Modal.ConnectionEditor.Password") is not null, "the direct credentials");
        app.AssertFitsWithoutScrolling(
            newConnection,
            BasicScroll,
            EditorFields("Name", "PickTailscaleDevice", "Host", "Port", "Folder", "Description", "Credentials.Mode", "UserName", "Domain", "Password"),
            "New connection (직접 입력)");
        AssertHostAndPortAligned(app, newConnection);
        written.Add(app.Capture($"connection-editor-new-direct-{theme}"));

        // The choice is a change: closing asks first, and discards.
        AppSession.Invoke(app.FindIn(newConnection, "Modal.Secondary"));
        var discard = app.WaitForModal("Modal.Confirm");
        AppSession.Invoke(app.FindIn(discard, "Modal.Primary"));
        app.WaitForClosed("Modal.Confirm");
        app.WaitForClosed("Modal.ConnectionEditor");

        var quick = app.OpenFromSidebar("Sidebar.QuickConnect", "Modal.QuickConnect");
        written.Add(app.Capture($"quick-connect-{theme}"));
        app.CloseModal(quick);

        var settings = app.OpenFromSidebar("Sidebar.Settings", "Modal.Settings");
        if (theme == "light")
        {
            written.Add(app.Capture($"settings-{theme}"));
        }

        // CM-07: the profiles with their usage, and the profile editor over them.
        AppSession.Select(app.FindIn(settings, "Modal.Settings.Section.Profiles"));
        var profiles = app.FindIn(settings, "Modal.Settings.Profiles.List");
        AppSession.Select(Retry.WhileNull(
            () => profiles.FindFirstDescendant(cf => cf.ByName("운영 관리자").And(cf.ByControlType(ControlType.ListItem))),
            AppSession.Timeout,
            throwOnTimeout: true,
            timeoutMessage: "The profile row was not found.").Result!);
        written.Add(app.Capture($"settings-profiles-{theme}"));
        AppSession.Invoke(app.FindIn(settings, "Modal.Settings.Profiles.Edit"));
        var profileEditor = app.WaitForModal("Modal.ProfileEditor");
        written.Add(app.Capture($"profile-editor-{theme}"));
        app.CloseModal(profileEditor);

        // M4 step 6 (CM-09, CM-10): the import/export section, then the mRemoteNG import over it — a wrong master password,
        // the preview — cancelled there.
        AppSession.Select(app.FindIn(settings, "Modal.Settings.Section.ImportExport"));
        written.Add(app.Capture($"settings-import-{theme}"));
        CaptureImport(app, theme, written, settings, data, fixture);

        // CM-11: the backups of the seeded catalog (read in the background when the section opens).
        AppSession.Select(app.FindIn(settings, "Modal.Settings.Section.Backups"));
        var backups = app.FindIn(settings, "Modal.Settings.Backups.List");
        app.WaitUntil(() => backups.FindAllChildren(cf => cf.ByControlType(ControlType.ListItem)).Length >= 2, "the backup rows");
        written.Add(app.Capture($"settings-backups-{theme}"));

        AppSession.Select(app.FindIn(settings, "Modal.Settings.Section.Shortcuts"));
        written.Add(app.Capture($"settings-shortcuts-{theme}"));
        AppSession.Select(app.FindIn(settings, "Modal.Settings.Section.About"));
        written.Add(app.Capture($"settings-about-{theme}"));
        AppSession.Select(app.FindIn(settings, "Modal.Settings.Section.General"));
        app.CloseModal(settings);

        CaptureSessions(app, theme, written);
    }

    /// <summary>
    /// Stage 4: two sessions to the smoke host (error screens), the tab view, the layout modal, 2-split, session actions,
    /// 2×2. Both tabs are closed again with their close buttons, so the next theme starts from the empty state.
    /// </summary>
    private static void CaptureSessions(AppSession app, string theme, List<string> written)
    {
        app.QuickConnect();
        SessionLayoutTests.WaitForErrorScreen(app);
        app.QuickConnect();
        app.WaitUntil(() => SessionLayoutTests.TabNames(app).Count == 2, "two tabs");
        SessionLayoutTests.WaitForErrorScreen(app);
        written.Add(app.Capture($"sessions-tabs-{theme}"));

        var layout = app.OpenFromSidebar("Sidebar.Layout", "Modal.Layout");
        written.Add(app.Capture($"layout-modal-{theme}"));
        AppSession.Invoke(app.FindIn(layout, "Modal.Layout.Preset.Columns2"));
        app.WaitForClosed("Modal.Layout");
        app.WaitUntil(() => app.Visible("Pane").Count == 2, "two panes");
        SessionLayoutTests.WaitForErrorScreen(app);
        written.Add(app.Capture($"sessions-columns2-{theme}"));

        var actions = app.OpenFromSidebar("Sidebar.SessionActions", "Modal.SessionActions");
        written.Add(app.Capture($"session-actions-{theme}"));
        app.CloseModal(actions);

        SessionLayoutTests.ApplyPreset(app, "Grid2x2", panes: 4);
        written.Add(app.Capture($"sessions-grid2x2-{theme}"));
        SessionLayoutTests.ApplyPreset(app, "Tabs", panes: 1);
        CaptureDetachedWindow(app, theme, written);

        // Close the active tab with its close button (shown on the selected tab), the other one from its error screen.
        var active = app.Main.Title["RemoteView — ".Length..];
        var tab = app.Visible("SessionTab").Single(candidate => candidate.Name == active);
        AppSession.Invoke(AppSession.Visible(tab, "SessionTab.Close").Single());
        app.WaitUntil(() => SessionLayoutTests.TabNames(app).Count == 1, "one tab");
        AppSession.Invoke(app.Visible("SessionStatus.Close").Single());
        app.WaitUntil(() => app.Visible("EmptyState.Title").Count == 1, "the empty state");
    }

    /// <summary>
    /// LY-07: the active tab detached into its own window (solid background, title bar with merge and ⋯), its session
    /// actions over that window (only that window is dimmed), then the layout modal with "분리된 창 1개 모두 합치기",
    /// which brings the tab back.
    /// </summary>
    private static void CaptureDetachedWindow(AppSession app, string theme, List<string> written)
    {
        var floating = DetachedWindowTests.Detach(app);
        DetachedWindowTests.WaitForErrorScreen(app, floating);
        written.Add(app.CaptureWindow(floating, $"floating-window-{theme}"));

        AppSession.Invoke(app.FindIn(floating, "FloatingWindow.SessionActions"));
        var actions = app.WaitForModal("Modal.SessionActions");
        Assert.False(app.FindIn(actions, "Modal.SessionActions.Detach").IsEnabled); // It has its own window already.
        written.Add(app.CaptureWindow(floating, $"floating-session-actions-{theme}"));
        app.CloseModal(actions);

        app.BringToFront(app.Main);
        var layout = app.OpenFromSidebar("Sidebar.Layout", "Modal.Layout");
        written.Add(app.Capture($"layout-modal-floating-{theme}"));
        AppSession.Invoke(app.FindIn(layout, "Modal.Layout.MergeAll"));
        app.WaitForClosed("Modal.Layout");
        app.WaitUntil(() => app.FloatingWindows().Count == 0, "the detached window to merge back");
        app.WaitUntil(() => SessionLayoutTests.TabNames(app).Count == 2, "both tabs in the main window");
    }

    /// <summary>
    /// M4 step 6 in the connection list: three rows selected with Shift+↓ (the primary button counts them), the row menu
    /// over them (right click), the ⋯ menu, the recent view, and the import modal's source step (from ⋯ → 가져오기…) and
    /// its failed step (a file that is not mRemoteNG's). Leaves the tree view with web-01 selected.
    /// </summary>
    private static void CaptureListExtras(AppSession app, string theme, List<string> written, Window list, string data)
    {
        var web = TreeItem(app, list, "web-01");
        AppSession.Select(web);
        app.Focus(web);
        app.WaitUntil(() => web.Properties.HasKeyboardFocus.ValueOrDefault, "web-01 to have the keyboard focus");
        app.Press(VirtualKeyShort.SHIFT, VirtualKeyShort.DOWN);
        app.Press(VirtualKeyShort.SHIFT, VirtualKeyShort.DOWN);
        app.WaitUntil(() => app.FindIn(list, "Modal.Primary").Name == "3개 연결", "three rows selected");
        written.Add(app.Capture($"connection-list-multi-{theme}"));

        // The row menu over that selection (a real right click on one of its rows keeps it): "3개 연결" first, the
        // commands for one row dimmed. Esc closes only the menu.
        app.RightClick(TreeItem(app, list, "db-01"));
        Assert.Equal("3개 연결", app.FindMenuItem("Modal.ConnectionList.RowMenu.Connect").Name);
        Assert.False(app.FindMenuItem("Modal.ConnectionList.RowMenu.Duplicate").IsEnabled);
        written.Add(app.Capture($"connection-list-menu-{theme}"));
        app.Press(VirtualKeyShort.ESCAPE);
        app.WaitUntil(() => !app.IsMenuItemShown("Modal.ConnectionList.RowMenu.Connect"), "the row menu to close");
        Assert.Equal("3개 연결", app.FindIn(list, "Modal.Primary").Name); // The selection is kept, the list still open.

        // ⋯ with one row: its menu, then "폴더 편집…" (운영) closes it.
        AppSession.Select(TreeItem(app, list, "web-01"));
        AppSession.Invoke(app.FindIn(list, "Modal.ConnectionList.More"));
        var editFolder = app.FindMenuItem("Modal.ConnectionList.More.EditFolder");
        written.Add(app.Capture($"connection-list-more-{theme}"));
        AppSession.Invoke(editFolder);
        app.CloseModal(app.WaitForModal("Modal.FolderEditor"));

        // The recent view: the seeded recent connections, most recent first, with their folders.
        AppSession.Select(app.FindIn(list, "Modal.ConnectionList.View.Recent"));
        var tree = app.FindIn(list, "Modal.ConnectionList.Tree");
        app.WaitUntil(() => tree.FindAllChildren(cf => cf.ByControlType(ControlType.TreeItem)).Length == 4, "the four recent connections");
        written.Add(app.Capture($"connection-list-recent-{theme}"));
        AppSession.Select(app.FindIn(list, "Modal.ConnectionList.View.All"));

        // ⋯ → 가져오기…: the import modal at its source step; then a file that is not mRemoteNG's ends on the failed step.
        AppSession.Invoke(app.FindIn(list, "Modal.ConnectionList.More"));
        AppSession.Invoke(app.FindMenuItem("Modal.ConnectionList.More.Import"));
        var import = app.WaitForModal("Modal.Import");
        written.Add(app.Capture($"import-source-{theme}"));
        FileDialogScript.Answer(data, MremoteNgFixture.WriteNotMremoteNg(Path.Combine(data, "settings-export.xml")));
        AppSession.Invoke(app.FindIn(import, "Modal.Import.Source.MremoteNg"));
        FileDialogScript.WaitTaken(app, data);
        var failure = app.FindIn(import, "Modal.Import.Error");
        app.WaitUntil(() => !failure.IsOffscreen, "the failed step");
        Assert.Equal("mRemoteNG 연결 파일(confCons.xml)이 아닙니다.", failure.Name);
        written.Add(app.Capture($"import-failed-{theme}"));
        app.CloseModal(import);
        AppSession.Select(TreeItem(app, list, "web-01"));
    }

    /// <summary>
    /// The mRemoteNG import from the settings: a wrong master password (the message), the decryption progress (held by
    /// the test switch), then the preview; cancelled.
    /// </summary>
    private static void CaptureImport(AppSession app, string theme, List<string> written, Window settings, string data, string fixture)
    {
        ImportHold.Arm(data);
        FileDialogScript.Answer(data, fixture);
        AppSession.Invoke(app.FindIn(settings, "Modal.Settings.Import.MremoteNg"));
        FileDialogScript.WaitTaken(app, data);
        var import = app.WaitForModal("Modal.Import");
        var box = app.FindIn(import, "Modal.Import.MasterPassword");
        app.WaitUntil(() => box.IsEnabled && !box.IsOffscreen, "the master password box");
        AppSession.SetText(box, MremoteNgFixture.WrongPassword);
        AppSession.Invoke(app.FindIn(import, "Modal.Primary"));
        var error = app.FindIn(import, "Modal.Import.PasswordError");
        app.WaitUntil(() => !error.IsOffscreen && box.IsEnabled, "the wrong password message");
        written.Add(app.Capture($"import-password-{theme}"));

        AppSession.SetText(box, MremoteNgFixture.MasterPassword);
        AppSession.Invoke(app.FindIn(import, "Modal.Primary"));
        ImportHold.WaitForProgress(app, import);
        written.Add(app.Capture($"import-progress-{theme}"));
        ImportHold.Release(data);
        ImportExportTests.WaitForPreview(app, import);
        written.Add(app.Capture($"import-preview-{theme}"));
        app.CloseModal(import);
    }

    /// <summary>
    /// Last of all (the list may change now): the mRemoteNG import from the settings carried through in dark — into a new
    /// folder, as the list is not empty (D4) — and its result. The light result comes from <see cref="ImportExportTests"/>.
    /// </summary>
    private static void CaptureImportDone(AppSession app, List<string> written, string data, string fixture)
    {
        var settings = app.OpenFromSidebar("Sidebar.Settings", "Modal.Settings");
        AppSession.Select(app.FindIn(settings, "Modal.Settings.Section.ImportExport"));
        ImportHold.Release(data);
        FileDialogScript.Answer(data, fixture);
        AppSession.Invoke(app.FindIn(settings, "Modal.Settings.Import.MremoteNg"));
        FileDialogScript.WaitTaken(app, data);
        var import = app.WaitForModal("Modal.Import");
        var box = app.FindIn(import, "Modal.Import.MasterPassword");
        app.WaitUntil(() => box.IsEnabled && !box.IsOffscreen, "the master password box");
        AppSession.SetText(box, MremoteNgFixture.MasterPassword);
        AppSession.Invoke(app.FindIn(import, "Modal.Primary"));
        ImportExportTests.WaitForPreview(app, import);
        Assert.True(app.FindIn(import, "Modal.Import.Destination.NewFolder").AsRadioButton().IsChecked);
        AppSession.Invoke(app.FindIn(import, "Modal.Primary"));
        var result = app.FindIn(import, "Modal.Import.Result");
        app.WaitUntil(() => !result.IsOffscreen, "the result");
        Assert.Equal("연결 3개와 폴더 1개를 'mRemoteNG 가져오기' 폴더에 추가했습니다.", result.Name);
        written.Add(app.Capture("import-done-dark"));
        AppSession.Invoke(app.FindIn(import, "Modal.Primary"));
        app.WaitForClosed("Modal.Import");
        app.CloseModal(settings);
    }

    /// <summary>
    /// The host and port boxes stand side by side at the same height (M8 review n10): [Tailscale 기기] on the host's label line
    /// must not push the host box down.
    /// </summary>
    private static void AssertHostAndPortAligned(AppSession app, Window editor)
    {
        var host = app.FindIn(editor, "Modal.ConnectionEditor.Host").BoundingRectangle;
        var port = app.FindIn(editor, "Modal.ConnectionEditor.Port").BoundingRectangle;
        Assert.True(Math.Abs(host.Top - port.Top) <= 1 && Math.Abs(host.Bottom - port.Bottom) <= 1, $"The host box {host} and the port box {port} are not aligned.");
        Assert.True(host.Right <= port.Left, $"The port box {port} should be beside the host box {host}.");
    }

    /// <summary>Selects a row of the connection list and opens its editor with [편집] (a folder opens the folder editor).</summary>
    private static Window OpenEditor(AppSession app, Window list, string name, string modalId)
    {
        AppSession.Select(TreeItem(app, list, name));
        AppSession.Invoke(app.FindIn(list, "Modal.ConnectionList.Edit"));
        return app.WaitForModal(modalId);
    }

    private static AutomationElement TreeItem(AppSession app, Window list, string name)
    {
        var tree = app.FindIn(list, "Modal.ConnectionList.Tree");
        return Retry.WhileNull(
            () => tree.FindFirstDescendant(cf => cf.ByName(name).And(cf.ByControlType(ControlType.TreeItem))),
            AppSession.Timeout,
            throwOnTimeout: true,
            timeoutMessage: $"Tree item '{name}' was not found.").Result!;
    }
}
