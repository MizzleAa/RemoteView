using RemoteView.App.ViewModels.Modals;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;

namespace RemoteView.App.Tests;

/// <summary>
/// GR-07 (docs/plans/GR.md step 2b and §9, DESIGN-SYSTEM '설정 Google 원격'): [구성 요소 점검…] and the in-app sign-in row
/// — and, since 2026-12-21 ("항상 앱 안"), no way of opening and no browser to choose: the stored values of an older build
/// are neither shown nor changed.
/// </summary>
public sealed class SettingsGoogleRemoteTests
{
    private static GoogleRemoteSettingsViewModel Section(TestApp app)
    {
        var settings = app.CreateSettings();
        settings.SelectedSection = SettingsSection.GoogleRemote;
        return settings.GoogleRemote;
    }

    [Fact]
    public void Section_IsBetweenBackupsAndShortcuts()
    {
        var settings = new TestApp().CreateSettings();

        Assert.Equal(
            [SettingsSection.General, SettingsSection.Profiles, SettingsSection.ImportExport, SettingsSection.Backups, SettingsSection.GoogleRemote, SettingsSection.RemoteAccess, SettingsSection.Shortcuts, SettingsSection.About],
            settings.Sections.Select(section => section.Key));
        var entry = settings.Sections.Single(section => section.Key == SettingsSection.GoogleRemote);
        Assert.Equal("Google 원격", entry.Label);
        Assert.Equal("Modal.Settings.Section.GoogleRemote", entry.AutomationId);
    }

    /// <summary>
    /// GR.md §9: the section offers no way of opening and no browser — the view model has no such member and the view no
    /// such control (the former radios' automation ids are gone) — only [구성 요소 점검…] and the in-app sign-in.
    /// </summary>
    [Fact]
    public void Section_HasNoWayToOpenNorBrowser()
    {
        var members = typeof(GoogleRemoteSettingsViewModel).GetProperties().Select(property => property.Name).ToList();
        foreach (var removed in new[] { "DefaultLaunch", "Browser", "ShowsInAppLaunch", "BrowserLaunchLabel", "InAppLaunchLabel", "EdgeLabel", "ChromeLabel", "IsEdgeInstalled", "IsChromeInstalled", "ShowsClearSignIn" })
        {
            Assert.DoesNotContain(removed, members);
        }

        var view = SourceTree.Xaml("src", "RemoteView.App", "Views", "Modals", "GoogleRemoteSettingsView.xaml");
        var ids = view.Descendants()
            .Select(element => (string?)element.Attribute("AutomationProperties.AutomationId"))
            .OfType<string>()
            .ToList();
        Assert.Equal(
            ["Modal.Settings.GoogleRemote.CheckComponents", "Modal.Settings.GoogleRemote.ClearSignIn", "Modal.Settings.GoogleRemote.ClearSignInBusy"],
            ids);
        Assert.DoesNotContain(view.Descendants(), element => element.Name.LocalName == "RadioButton");
    }

    /// <summary>
    /// Opening the section and using it never writes the Google Remote values an older build stored (they are kept for it,
    /// GR.md §9) — and whatever they say, a new connection and a quick connection are still made with the stored way
    /// "inApp" (the values this test checks; where they open is the workspace's, which never reads the stored way:
    /// <c>SessionWorkspaceGoogleRemoteTests.SavedAsBrowser_OpensInTheApp</c>, <c>QuickConnect_DeviceLinkAndDeviceList_OpenInTheApp</c>
    /// — review fix n7 of 2026-12-21: this comment claimed more).
    /// </summary>
    [Fact]
    public async Task StoredWayAndBrowser_AreNeitherShownNorChanged()
    {
        var app = new TestApp();
        app.SettingsStore.Stored = new AppSettings { GoogleRemoteDefaultLaunch = GoogleRemoteLaunch.Browser, GoogleRemoteBrowser = BrowserPreference.Chrome };
        app.Settings.Load();
        var section = Section(app);

        await section.CheckComponentsCommand.ExecuteAsync(null);
        await app.Settings.FlushAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, app.SettingsStore.SaveCount);
        Assert.Equal(GoogleRemoteLaunch.Browser, app.Settings.Current.GoogleRemoteDefaultLaunch);
        Assert.Equal(BrowserPreference.Chrome, app.Settings.Current.GoogleRemoteBrowser);

        var editor = app.CreateEditor();
        editor.InitializeNew(null);
        editor.Protocol = ConnectionProtocol.GoogleRemote;
        editor.Name = "집 PC";
        Assert.Equal(GoogleRemoteLaunch.InApp, editor.BuildNode().GoogleRemote!.Launch);
        var quick = app.CreateQuickConnect();
        quick.Address = TestApp.DeviceLink();
        await quick.PrimaryCommand.ExecuteAsync(null);
        Assert.Equal(GoogleRemoteLaunch.InApp, Assert.Single(app.Workspace.Opened).GoogleRemote!.Launch);
    }

    [Fact]
    public async Task CheckComponents_OpensTheComponentsModal()
    {
        var app = new TestApp();
        var section = Section(app);

        await section.CheckComponentsCommand.ExecuteAsync(null);

        Assert.Equal([typeof(ComponentsViewModel)], app.Dialogs.Requested);
        Assert.Equal(Services.DialogOwner.Main, Assert.Single(app.Dialogs.Owners).Owner);
    }

    /// <summary>The in-app sign-in row is always there (every Google Remote connection opens in the app); it can be cleared while no in-app session is open.</summary>
    [Fact]
    public void ClearSignIn_WhileNoInAppSessionIsOpen()
    {
        var section = Section(new TestApp());

        Assert.True(section.ClearSignInCommand.CanExecute(null));
        Assert.False(section.IsInAppSessionOpen);
    }

    /// <summary>
    /// GR-07 (DESIGN-SYSTEM '설정 Google 원격'): while an in-app session is open — its browser holds the data — the button is
    /// dimmed and the row says why; it comes back when the last in-app session closed. Nothing is asked or cleared meanwhile.
    /// </summary>
    [Fact]
    public async Task ClearSignIn_DisabledWhileAnInAppSessionIsOpen()
    {
        var app = new TestApp();
        var section = Section(app);
        var changed = new List<string?>();
        section.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        var canExecuteChanged = 0;
        section.ClearSignInCommand.CanExecuteChanged += (_, _) => canExecuteChanged++;

        app.Workspace.HasInAppSessions = true;
        app.Workspace.RaiseChanged();

        Assert.True(section.IsInAppSessionOpen);
        Assert.False(section.ClearSignInCommand.CanExecute(null));
        Assert.Contains(nameof(section.IsInAppSessionOpen), changed);
        Assert.True(canExecuteChanged > 0);
        await section.ClearSignInCommand.ExecuteAsync(null); // A stale click does nothing.
        Assert.Empty(app.Dialogs.Confirms);
        Assert.Equal(0, app.SignIn.Clears);

        app.Workspace.HasInAppSessions = false;
        app.Workspace.RaiseChanged();

        Assert.False(section.IsInAppSessionOpen);
        Assert.True(section.ClearSignInCommand.CanExecute(null));
    }

    /// <summary>Asked first (Danger), then cleared: the settings footer says so with a check icon; the next section brings it back.</summary>
    [Fact]
    public async Task ClearSignIn_AsksThenClears_AndTheFooterSaysSo()
    {
        var app = new TestApp();
        var settings = app.CreateSettings();
        settings.SelectedSection = SettingsSection.GoogleRemote;

        await settings.GoogleRemote.ClearSignInCommand.ExecuteAsync(null);

        var (title, message) = Assert.Single(app.Dialogs.Confirms);
        Assert.Equal("앱 안 로그인 정보를 지울까요?", title);
        Assert.Contains("다시 로그인", message, StringComparison.Ordinal);
        Assert.Equal(1, app.SignIn.Clears);
        Assert.Equal("앱 안 로그인 정보를 지웠습니다", settings.FooterNote);
        Assert.True(settings.IsFooterNoteSuccess);
        Assert.False(settings.GoogleRemote.IsClearingSignIn);

        settings.SelectedSection = SettingsSection.General;
        Assert.Null(settings.FooterNote);
        Assert.False(settings.IsFooterNoteSuccess);
    }

    /// <summary>Not confirmed: nothing is cleared. Still in use: deleted at the next start (said without a check icon).</summary>
    [Fact]
    public async Task ClearSignIn_NotConfirmedOrStillInUse()
    {
        var app = new TestApp();
        var settings = app.CreateSettings();
        settings.SelectedSection = SettingsSection.GoogleRemote;

        app.Dialogs.ConfirmResult = false;
        await settings.GoogleRemote.ClearSignInCommand.ExecuteAsync(null);
        Assert.Equal(0, app.SignIn.Clears);
        Assert.Null(settings.FooterNote);

        app.Dialogs.ConfirmResult = true;
        app.SignIn.Result = Services.InAppSignInClearResult.AtNextStart;
        await settings.GoogleRemote.ClearSignInCommand.ExecuteAsync(null);
        Assert.Equal(1, app.SignIn.Clears);
        Assert.Equal("앱 안 브라우저가 아직 파일을 쓰고 있어 다음에 시작할 때 지웁니다", settings.FooterNote);
        Assert.False(settings.IsFooterNoteSuccess);

        app.SignIn.Result = Services.InAppSignInClearResult.SessionsOpen;
        await settings.GoogleRemote.ClearSignInCommand.ExecuteAsync(null);
        Assert.Equal("앱 안 세션을 모두 닫은 뒤 지울 수 있습니다.", settings.FooterNote);

        // Review fix m5: a folder that is not the app's own (a link, someone else's) is never deleted — and the user is told.
        app.SignIn.Result = Services.InAppSignInClearResult.NotDeleted;
        await settings.GoogleRemote.ClearSignInCommand.ExecuteAsync(null);
        Assert.Equal("앱이 만든 폴더가 아니어서(링크 등) 로그인 정보를 지우지 않았습니다", settings.FooterNote);
        Assert.False(settings.IsFooterNoteSuccess);
    }

    /// <summary>A closed settings modal lets go of the workspace (no handler left behind).</summary>
    [Fact]
    public void ClosedSettings_StopFollowingTheSessions()
    {
        var app = new TestApp();
        var before = app.Workspace.SessionsChangedHandlers;
        var settings = app.CreateSettings();
        Assert.Equal(before + 1, app.Workspace.SessionsChangedHandlers);

        settings.OnClosed();

        Assert.Equal(before, app.Workspace.SessionsChangedHandlers);
    }
}
