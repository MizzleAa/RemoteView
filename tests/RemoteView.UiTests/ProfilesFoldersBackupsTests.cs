using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;
using RemoteView.Core.Model;

namespace RemoteView.UiTests;

/// <summary>
/// M4 step 5 end to end (CM-07, CM-08, CM-11): a credential profile made in the settings, given to a connection through
/// the editor's credentials combo, a folder default set in the folder editor and seen as the origin by a connection below
/// it, then a backup restored from the settings. The second test starts with a damaged connection file: the startup
/// question leads to the backups, the restore ends the read-only session and the damaged file is kept (QA-31 automated
/// part). UI Automation only; no session is opened.
/// </summary>
[Trait("Category", "UI")]
public sealed class ProfilesFoldersBackupsTests
{
    private const string ProfileName = "QA 프로필";

    [Fact]
    public void ProfileFolderDefaultAndRestore_Flow()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.Seed(data, ThemeMode.Light);
            using (var app = AppSession.Launch(data))
            {
                CreateProfile(app);
                GiveProfileToJumpHost(app);
                SetFolderDefaults(app);

                var saved = File.ReadAllText(Path.Combine(data, "connections.json"));
                Assert.Contains(ProfileName, saved, StringComparison.Ordinal);
                Assert.Contains("\"mode\": \"profile\"", saved, StringComparison.Ordinal);
                Assert.Contains("\"adminSession\": true", saved, StringComparison.Ordinal);
                Assert.DoesNotContain(TestData.DummyPassword, saved, StringComparison.Ordinal);

                RestoreOldestBackup(app);
            }

            // The first seeded version: no profiles, no jump-host; the replaced catalog is the newest backup now.
            var restored = File.ReadAllText(Path.Combine(data, "connections.json"));
            Assert.DoesNotContain("jump-host", restored, StringComparison.Ordinal);
            Assert.DoesNotContain(ProfileName, restored, StringComparison.Ordinal);
            var newest = Directory.GetFiles(Path.Combine(data, "backups"), "connections-*.json").Order(StringComparer.OrdinalIgnoreCase).Last();
            Assert.Contains(ProfileName, File.ReadAllText(newest), StringComparison.Ordinal);
            AssertNoPlaintext(data);
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    [Fact]
    public void DamagedFile_StartupOffersTheBackups_AndARestoreEndsReadOnly()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.Seed(data, ThemeMode.Light);
            const string Damaged = "{ \"schemaVersion\": 2, \"nodes\": [ { \"kind\": \"conn";
            File.WriteAllText(Path.Combine(data, "connections.json"), Damaged);

            using (var app = AppSession.Launch(data))
            {
                // The startup question (not the plain error) offers the backups.
                var question = app.WaitForModal("Modal.Confirm");
                Assert.Contains("백업에서 복원할까요?", app.FindIn(question, "Modal.Message").Name, StringComparison.Ordinal);
                Assert.False(app.Find("Sidebar.NewConnection").IsEnabled); // Read-only session.
                app.Capture("startup-restore-offer-light");
                AppSession.Invoke(app.FindIn(question, "Modal.Primary"));
                app.WaitForClosed("Modal.Confirm");

                var settings = app.WaitForModal("Modal.Settings");
                Assert.NotNull(app.FindIn(settings, "Modal.Settings.Backups.ReadOnly"));
                var list = app.FindIn(settings, "Modal.Settings.Backups.List");
                app.WaitUntil(() => list.FindAllChildren(cf => cf.ByControlType(ControlType.ListItem)).Length == 2, "the two seeded backups");
                app.Capture("settings-backups-readonly-light");
                Restore(app, settings);
                app.WaitUntil(() => app.TryFind(settings, "Modal.Settings.Backups.ReadOnly") is null, "the read-only notice to go away");
                app.CloseModal(settings);

                // The session is writable again.
                app.WaitUntil(() => app.Find("Sidebar.NewConnection").IsEnabled, "'새 연결' to be enabled");
                var connections = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
                Assert.Null(app.TryFind(connections, "Modal.ConnectionList.ReadOnly"));
                Assert.NotNull(FindRow(connections, "Modal.ConnectionList.Tree", "web-01", ControlType.TreeItem));
                app.CloseModal(connections);
            }

            // The damaged file was kept as it was, next to the restored one (D11).
            var kept = Assert.Single(Directory.GetFiles(data, "connections.unreadable-*.json"));
            Assert.Equal(Damaged, File.ReadAllText(kept));
            Assert.Contains("web-01", File.ReadAllText(Path.Combine(data, "connections.json")), StringComparison.Ordinal);
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    /// <summary>Settings → 자격 증명 프로필 → [새 프로필]: name, account and a dummy password.</summary>
    private static void CreateProfile(AppSession app)
    {
        var settings = app.OpenFromSidebar("Sidebar.Settings", "Modal.Settings");
        AppSession.Select(app.FindIn(settings, "Modal.Settings.Section.Profiles"));
        AppSession.Invoke(app.FindIn(settings, "Modal.Settings.Profiles.New"));
        var editor = app.WaitForModal("Modal.ProfileEditor");
        AppSession.SetText(app.FindIn(editor, "Modal.ProfileEditor.Name"), ProfileName);
        AppSession.SetText(app.FindIn(editor, "Modal.ProfileEditor.UserName"), "qa-user");
        AppSession.SetText(app.FindIn(editor, "Modal.ProfileEditor.Domain"), "LAB");
        AppSession.SetText(app.FindIn(editor, "Modal.ProfileEditor.Password"), TestData.DummyPassword);
        AppSession.Invoke(app.FindIn(editor, "Modal.Primary"));
        app.WaitForClosed("Modal.ProfileEditor");

        var row = FindRow(settings, "Modal.Settings.Profiles.List", ProfileName, ControlType.ListItem);
        Assert.NotNull(row);
        Assert.True(row.Patterns.SelectionItem.Pattern.IsSelected.Value);
        app.CloseModal(settings);
    }

    /// <summary>jump-host (top level, inherits "연결 시 묻기") → credentials "프로필" → the new profile, its account previewed.</summary>
    private static void GiveProfileToJumpHost(AppSession app)
    {
        var list = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
        AppSession.Select(FindRow(list, "Modal.ConnectionList.Tree", "jump-host", ControlType.TreeItem)!);
        AppSession.Invoke(app.FindIn(list, "Modal.ConnectionList.Edit"));
        var editor = app.WaitForModal("Modal.ConnectionEditor");
        Assert.Contains("연결 시 묻기", app.FindIn(editor, "Modal.ConnectionEditor.Credentials.Inherited").Name, StringComparison.Ordinal);

        AppSession.SelectComboItem(app.FindIn(editor, "Modal.ConnectionEditor.Credentials.Mode"), "Modal.ConnectionEditor.Credentials.Mode.Profile");
        AppSession.SelectComboItem(app.FindIn(editor, "Modal.ConnectionEditor.Credentials.Profile"), itemName: ProfileName);
        app.WaitUntil(() => app.FindIn(editor, "Modal.ConnectionEditor.Credentials.ProfileAccount").Name == @"LAB\qa-user", "the profile's account");
        AppSession.Invoke(app.FindIn(editor, "Modal.Primary"));
        app.WaitForClosed("Modal.ConnectionEditor");
        app.CloseModal(list);
    }

    /// <summary>
    /// 운영 folder → [편집]: its credentials default becomes the new profile and its security stops inheriting (admin session
    /// on). db-01 inside it then shows both as inherited from 운영.
    /// </summary>
    private static void SetFolderDefaults(AppSession app)
    {
        var list = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
        AppSession.Select(FindRow(list, "Modal.ConnectionList.Tree", "운영", ControlType.TreeItem)!);
        AppSession.Invoke(app.FindIn(list, "Modal.ConnectionList.Edit"));
        var folder = app.WaitForModal("Modal.FolderEditor");
        Assert.Equal("운영", app.FindIn(folder, "Modal.FolderEditor.Name").Patterns.Value.Pattern.Value.Value);

        AppSession.Select(app.FindIn(folder, "Modal.FolderEditor.Section.Credentials"));
        Assert.Equal(@"CONTOSO\admin", app.FindIn(folder, "Modal.FolderEditor.Credentials.ProfileAccount").Name); // 운영 관리자 (seeded).
        AppSession.SelectComboItem(app.FindIn(folder, "Modal.FolderEditor.Credentials.Profile"), itemName: ProfileName);

        AppSession.Select(app.FindIn(folder, "Modal.FolderEditor.Section.Security"));
        var inherit = app.FindIn(folder, "Modal.FolderEditor.Security.Inherit").Patterns.Toggle.Pattern;
        if (inherit.ToggleState.Value == ToggleState.On)
        {
            inherit.Toggle();
        }

        var admin = app.FindIn(folder, "Modal.FolderEditor.Security.AdminSession");
        app.WaitUntil(() => admin.IsEnabled, "the security options to become editable");
        admin.Patterns.Toggle.Pattern.Toggle();
        app.WaitUntil(() => admin.Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.On, "admin session on");
        AppSession.Invoke(app.FindIn(folder, "Modal.Primary"));
        app.WaitForClosed("Modal.FolderEditor");

        // A connection below inherits both and says where from.
        AppSession.Select(FindRow(list, "Modal.ConnectionList.Tree", "db-01", ControlType.TreeItem)!);
        AppSession.Invoke(app.FindIn(list, "Modal.ConnectionList.Edit"));
        var editor = app.WaitForModal("Modal.ConnectionEditor");
        var inherited = app.FindIn(editor, "Modal.ConnectionEditor.Credentials.Inherited").Name;
        Assert.Contains($"'{ProfileName}'", inherited, StringComparison.Ordinal);
        Assert.EndsWith("← 운영", inherited, StringComparison.Ordinal);
        AppSession.Select(app.FindIn(editor, "Modal.ConnectionEditor.Section.Security"));
        var childAdmin = app.FindIn(editor, "Modal.ConnectionEditor.Security.AdminSession");
        app.WaitUntil(() => childAdmin.Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.On, "the inherited admin session");
        Assert.False(childAdmin.IsEnabled);
        app.CloseModal(editor);
        app.CloseModal(list);
    }

    /// <summary>Settings → 백업: the oldest backup (the first seeded save) → [복원] → confirm → "복원했습니다".</summary>
    private static void RestoreOldestBackup(AppSession app)
    {
        var settings = app.OpenFromSidebar("Sidebar.Settings", "Modal.Settings");
        AppSession.Select(app.FindIn(settings, "Modal.Settings.Section.Backups"));
        var list = app.FindIn(settings, "Modal.Settings.Backups.List");
        app.WaitUntil(() => list.FindAllChildren(cf => cf.ByControlType(ControlType.ListItem)).Length >= 3, "the backups (two seeded, the edits since)");
        var oldest = list.FindAllChildren(cf => cf.ByControlType(ControlType.ListItem)).Last();
        Assert.Contains("연결 5개", oldest.Name, StringComparison.Ordinal);
        AppSession.Select(oldest);
        Restore(app, settings);
        app.CloseModal(settings);

        var connections = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
        app.WaitUntil(() => FindRow(connections, "Modal.ConnectionList.Tree", "web-01", ControlType.TreeItem, wait: false) is not null, "the restored tree");
        Assert.Null(FindRow(connections, "Modal.ConnectionList.Tree", "jump-host", ControlType.TreeItem, wait: false));
        app.CloseModal(connections);
    }

    /// <summary>[복원] on the selected backup, the confirmation, then the result message.</summary>
    private static void Restore(AppSession app, Window settings)
    {
        AppSession.Invoke(app.FindIn(settings, "Modal.Settings.Backups.Restore"));
        var confirm = app.WaitForModal("Modal.Confirm");
        AppSession.Invoke(app.FindIn(confirm, "Modal.Primary"));
        app.WaitForClosed("Modal.Confirm");
        var info = app.WaitForModal("Modal.Info");
        Assert.Contains("불러왔습니다", app.FindIn(info, "Modal.Message").Name, StringComparison.Ordinal);
        AppSession.Invoke(app.FindIn(info, "Modal.Primary"));
        app.WaitForClosed("Modal.Info");
    }

    private static AutomationElement? FindRow(AutomationElement root, string listId, string name, ControlType type, bool wait = true)
    {
        var list = Retry.WhileNull(() => root.FindFirstDescendant(cf => cf.ByAutomationId(listId)), AppSession.Timeout, throwOnTimeout: true,
            timeoutMessage: $"'{listId}' was not found.").Result!;
        AutomationElement? Find() => list.FindFirstDescendant(cf => cf.ByName(name).And(cf.ByControlType(type)));
        return wait ? Retry.WhileNull(Find, AppSession.Timeout).Result : Find();
    }

    /// <summary>No file of the data folder (connections, backups, logs) holds the dummy password in plain text.</summary>
    private static void AssertNoPlaintext(string data)
    {
        foreach (var file in Directory.GetFiles(data, "*", SearchOption.AllDirectories))
        {
            using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            Assert.DoesNotContain(TestData.DummyPassword, reader.ReadToEnd(), StringComparison.Ordinal);
        }
    }
}
