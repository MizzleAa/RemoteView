using RemoteView.Core.Model;

namespace RemoteView.UiTests;

/// <summary>
/// End-to-end smoke of the shell (SH-01/02/03, CM-01): sidebar buttons, new connection through the editor modal with
/// the dim layer, the connection list, persistence across a restart and no plaintext password on disk.
/// </summary>
[Trait("Category", "UI")]
public sealed class ShellSmokeTests
{
    private static readonly string[] SidebarIds =
    [
        "Sidebar.Connections",
        "Sidebar.NewConnection",
        "Sidebar.QuickConnect",
        "Sidebar.Layout",
        "Sidebar.SessionActions",
        "Sidebar.FullScreen",
        "Sidebar.Settings",
    ];

    [Fact]
    public void NewConnection_SavedThroughEditor_IsListedAndSurvivesRestart()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, ThemeMode.Light);
            using (var app = AppSession.Launch(data))
            {
                // Sidebar: every button is there; session buttons are disabled without sessions.
                foreach (var id in SidebarIds)
                {
                    Assert.NotNull(app.Find(id));
                }

                Assert.False(app.Find("Sidebar.SessionActions").IsEnabled);
                Assert.False(app.Find("Sidebar.FullScreen").IsEnabled);
                Assert.True(app.Find("Sidebar.Connections").IsEnabled);
                Assert.NotNull(app.Find("EmptyState.FirstRunTitle"));

                // New connection: modal over a dim layer.
                var editor = app.OpenFromSidebar("Sidebar.NewConnection", "Modal.ConnectionEditor");
                Assert.NotNull(app.TopLevel("Scrim"));
                AppSession.SetText(app.FindIn(editor, "Modal.ConnectionEditor.Name"), "smoke-01");
                AppSession.SetText(app.FindIn(editor, "Modal.ConnectionEditor.Host"), "rv-smoke.invalid");
                AppSession.SelectComboItem(app.FindIn(editor, "Modal.ConnectionEditor.Credentials.Mode"), "Modal.ConnectionEditor.Credentials.Mode.Direct");
                AppSession.SetText(app.FindIn(editor, "Modal.ConnectionEditor.UserName"), "smoke-user");
                AppSession.SetText(app.FindIn(editor, "Modal.ConnectionEditor.Password"), TestData.DummyPassword);
                AppSession.Invoke(app.FindIn(editor, "Modal.Primary"));
                app.WaitForClosed("Modal.ConnectionEditor");
                app.WaitUntil(() => app.TopLevel("Scrim") is null, "the dim layer to close");

                // The empty state switches to "connections exist", and the list shows the new connection.
                Assert.NotNull(app.Find("EmptyState.Title"));
                var list = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
                Assert.NotNull(FindTreeItem(app, list, "smoke-01"));
                app.CloseModal(list);
            }

            var saved = File.ReadAllText(Path.Combine(data, "connections.json"));
            Assert.Contains("smoke-01", saved, StringComparison.Ordinal);
            Assert.Contains("dpapi-user-v1", saved, StringComparison.Ordinal);
            Assert.DoesNotContain(TestData.DummyPassword, saved, StringComparison.Ordinal);

            // Restart: the connection is still there.
            using (var app = AppSession.Launch(data))
            {
                var list = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
                Assert.NotNull(FindTreeItem(app, list, "smoke-01"));
                app.CloseModal(list);
            }

            foreach (var log in Directory.GetFiles(Path.Combine(data, "logs")))
            {
                using var reader = new StreamReader(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                Assert.DoesNotContain(TestData.DummyPassword, reader.ReadToEnd(), StringComparison.Ordinal);
            }
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    [Fact]
    public void Modal_DirtyEditorClosed_AsksBeforeDiscarding()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, ThemeMode.Light);
            using var app = AppSession.Launch(data);
            var editor = app.OpenFromSidebar("Sidebar.NewConnection", "Modal.ConnectionEditor");
            AppSession.SetText(app.FindIn(editor, "Modal.ConnectionEditor.Name"), "draft");
            AppSession.Invoke(app.FindIn(editor, "Modal.Secondary"));

            var confirm = app.WaitForModal("Modal.Confirm");
            AppSession.Invoke(app.FindIn(confirm, "Modal.Primary"));
            app.WaitForClosed("Modal.Confirm");
            app.WaitForClosed("Modal.ConnectionEditor");
            Assert.False(File.Exists(Path.Combine(data, "connections.json")));
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    private static FlaUI.Core.AutomationElements.AutomationElement? FindTreeItem(AppSession app, FlaUI.Core.AutomationElements.Window list, string name)
    {
        var tree = app.FindIn(list, "Modal.ConnectionList.Tree");
        return FlaUI.Core.Tools.Retry.WhileNull(
            () => tree.FindFirstDescendant(cf => cf.ByName(name).And(cf.ByControlType(FlaUI.Core.Definitions.ControlType.TreeItem))),
            AppSession.Timeout).Result;
    }
}
