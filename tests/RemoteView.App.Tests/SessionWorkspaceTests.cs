using RemoteView.App.Resources;
using RemoteView.App.Sessions;
using RemoteView.App.ViewModels.Modals.Editor;
using RemoteView.Core.Model;
using RemoteView.Core.Sessions;

namespace RemoteView.App.Tests;

/// <summary>One session: status screen text per state and disconnect kind, tooltip, start and display updates.</summary>
public sealed class SessionViewModelTests
{
    [Fact]
    public void BeforeConnecting_ShowsTheConnectingScreen()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));
        var session = app.Sessions.Sessions[0];

        Assert.Equal(SessionState.Idle, session.State);
        Assert.Equal(SessionScreen.Progress, session.Screen);
        Assert.False(session.ShowsRemote);
        Assert.Equal("web-01에 연결하는 중…", session.StatusTitle);
        Assert.Equal("web-01.contoso.test", session.Address);
        Assert.Equal(@"CONTOSO\admin", session.UserName);
        Assert.False(session.CanCancel);
    }

    [Fact]
    public void Start_ConnectsOnce()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());
        var session = app.Sessions.Sessions[0];

        session.Start();
        session.Start();

        Assert.Equal(["Connect"], app.Rdp(session).Calls);
        Assert.True(session.CanCancel);
        Assert.Equal(SessionScreen.Progress, session.Screen);
    }

    [Fact]
    public void Connected_ShowsTheRemoteDesktopAndFillsTheTooltip()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));
        var session = app.Sessions.Sessions[0];
        session.Start();

        app.Rdp(session).BecomeConnected(app.Time.Now, (1920, 1080));
        app.Time.Now += TimeSpan.FromMinutes(65);
        session.RefreshTimes();

        Assert.Equal(SessionScreen.Remote, session.Screen);
        Assert.True(session.ShowsRemote);
        Assert.True(session.IsConnected);
        Assert.Equal("1920 × 1080", session.RemoteSizeText);
        Assert.Equal("1시간 5분", session.ConnectedForText);
        Assert.Equal(
            string.Join(Environment.NewLine, "web-01", "호스트: web-01.contoso.test", @"사용자: CONTOSO\admin", "상태: 연결됨", "연결 시간: 1시간 5분"),
            session.ToolTip);
    }

    [Fact]
    public void NetworkError_ShowsTheKoreanSummaryTheWindowsTextAndTheCode()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());
        var session = app.Sessions.Sessions[0];
        session.Start();

        app.Rdp(session).Fail(260, DisconnectKind.Network, "원격 컴퓨터를 찾을 수 없습니다.");

        Assert.Equal(SessionScreen.Error, session.Screen);
        Assert.False(session.ShowsRemote);
        Assert.True(session.IsEnded);
        Assert.Equal(Strings.Session_Error_Network, session.StatusTitle);
        Assert.Equal("원격 컴퓨터를 찾을 수 없습니다.", session.StatusDetail);
        Assert.Equal("오류 코드 260", session.StatusCode);
        Assert.False(session.ShowsEdit); // A quick connection has nothing to edit.
    }

    [Theory]
    [InlineData(DisconnectKind.Authentication, "로그인하지 못했습니다")]
    [InlineData(DisconnectKind.Server, "서버가 연결을 허용하지 않았습니다")]
    [InlineData(DisconnectKind.Fatal, "원격 데스크톱 구성 요소에 오류가 생겼습니다")]
    [InlineData(DisconnectKind.Unknown, "연결하지 못했습니다")]
    public void Errors_HaveOneLineSummaries(DisconnectKind kind, string summary)
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Db01));
        var session = app.Sessions.Sessions[0];

        app.Rdp(session).Fail(2055, kind, string.Empty, extendedReason: 7);

        Assert.Equal(summary, session.StatusTitle);
        Assert.Null(session.StatusDetail);
        Assert.Equal("오류 코드 2055 (확장 코드 7)", session.StatusCode);
        Assert.True(session.ShowsEdit);
    }

    [Theory]
    [InlineData(DisconnectKind.LocalUser, "연결이 끊어졌습니다")]
    [InlineData(DisconnectKind.RemoteUser, "원격 컴퓨터에서 세션을 끝냈습니다")]
    [InlineData(DisconnectKind.Server, "서버가 연결을 끊었습니다")]
    public void NormalEndings_AreNotShownAsErrors(DisconnectKind kind, string summary)
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());
        var session = app.Sessions.Sessions[0];

        app.Rdp(session).End(kind);

        Assert.Equal(SessionScreen.Disconnected, session.Screen);
        Assert.Equal(summary, session.StatusTitle);
        Assert.Null(session.StatusCode);
        Assert.False(session.ShowsEdit);
        Assert.Equal(Strings.SessionState_Disconnected, session.StateText);
    }

    [Fact]
    public void Cancel_OnlyWhileConnecting()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());
        var session = app.Sessions.Sessions[0];
        var rdp = app.Rdp(session);

        session.CancelCommand.Execute(null);
        Assert.Empty(rdp.Calls);

        session.Start();
        session.CancelCommand.Execute(null);
        Assert.Equal(["Connect", "Disconnect"], rdp.Calls);
    }

    [Fact]
    public void UpdateDisplay_ForwardsPhysicalPixelsAndIgnoresEmptySizes()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());
        var session = app.Sessions.Sessions[0];

        session.UpdateDisplay(1600, 900, 150);
        session.UpdateDisplay(0, 900, 150);

        Assert.Equal([new SessionDisplay(1600, 900, 150)], app.Rdp(session).Displays);
    }

    [Fact]
    public void Focus_OnlyWhenTheRemoteDesktopIsShown()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());
        var session = app.Sessions.Sessions[0];
        var rdp = app.Rdp(session);

        session.Focus();
        rdp.BecomeConnected(app.Time.Now);
        session.Focus();

        Assert.Equal(["FocusSession"], rdp.Calls);
    }
}

/// <summary>The session workspace: open/activate (SS-01/02), titles, states, close order, layout, edit and save.</summary>
public sealed class SessionWorkspaceTests
{
    [Fact]
    public void Open_QuickConnection_AddsAnActiveTabWithoutARecentEntry()
    {
        var app = new TestApp();
        var changed = 0;
        app.Sessions.SessionsChanged += (_, _) => changed++;

        app.Sessions.Open(app.Quick());

        var session = Assert.Single(app.Sessions.Sessions);
        Assert.True(app.Sessions.HasSessions);
        Assert.Same(session, app.Sessions.ActiveSession);
        Assert.Same(session, Assert.Single(app.Sessions.Panes).SelectedSession);
        Assert.True(session.IsActive);
        Assert.True(session.IsSelected);
        Assert.True(session.IsQuickConnection);
        Assert.Equal("rv-smoke.invalid", session.Title);
        Assert.Single(app.Factory.Created);
        Assert.Empty(app.Settings.Current.RecentConnectionIds);
        Assert.True(changed > 0);
    }

    [Fact]
    public void Open_SameQuickConnectionAgain_OpensANewTabWithANumberedTitle()
    {
        var app = new TestApp();

        app.Sessions.Open(app.Quick());
        app.Sessions.Open(app.Quick());
        app.Sessions.Open(app.Quick());

        Assert.Equal(["rv-smoke.invalid", "rv-smoke.invalid (2)", "rv-smoke.invalid (3)"], app.Sessions.Sessions.Select(s => s.Title));
        Assert.Same(app.Sessions.Sessions[2], app.Sessions.ActiveSession);
    }

    [Fact]
    public async Task Open_AfterATabClosed_ReusesTheFreeNumber()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());
        app.Sessions.Open(app.Quick());
        app.Sessions.Open(app.Quick());

        await app.Sessions.CloseAsync(app.Sessions.Sessions[1]);
        app.Sessions.Open(app.Quick());

        Assert.Equal(["rv-smoke.invalid", "rv-smoke.invalid (3)", "rv-smoke.invalid (2)"], app.Sessions.Sessions.Select(s => s.Title));
    }

    [Fact]
    public void Open_SavedConnectionAlreadyOpen_ActivatesItsTab()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Db01));

        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));

        Assert.Equal(2, app.Sessions.Sessions.Count);
        Assert.Equal(2, app.Factory.Created.Count);
        Assert.Equal(TestApp.Web01, app.Sessions.ActiveSession?.ConnectionId);
        Assert.Equal([TestApp.Web01, TestApp.Db01], app.Settings.Current.RecentConnectionIds);
        Assert.True(app.Sessions.TryActivate(TestApp.Db01));
        Assert.Equal(TestApp.Db01, app.Sessions.ActiveSession?.ConnectionId);
        Assert.False(app.Sessions.TryActivate(TestApp.Files01));
    }

    [Fact]
    public void GetState_FollowsTheSessionOfASavedConnection()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));
        var changed = 0;
        app.Sessions.SessionsChanged += (_, _) => changed++;

        app.Rdp(app.Sessions.Sessions[0]).BecomeConnected(app.Time.Now);

        Assert.Equal(SessionState.Connected, app.Sessions.GetState(TestApp.Web01));
        Assert.Null(app.Sessions.GetState(TestApp.Db01));
        Assert.True(changed > 0);
        Assert.True(app.Sessions.CanToggleFullScreen);
    }

    [Fact]
    public async Task CloseAsync_ClosesThenDetachesTheViewThenDisposes()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());
        var session = app.Sessions.Sessions[0];
        var rdp = app.Rdp(session);
        bool? disposedAtRelease = null;
        bool? inLayoutAtRelease = null;
        app.Views.OnRelease = _ =>
        {
            disposedAtRelease = rdp.IsDisposed;
            inLayoutAtRelease = app.Sessions.Layout.PaneOf(session.Id) is not null;
        };

        await app.Sessions.CloseAsync(session);

        Assert.Equal(["CloseAsync", "Dispose"], rdp.Calls);
        Assert.Equal([session.Id], app.Views.Released);
        Assert.False(disposedAtRelease);
        Assert.False(inLayoutAtRelease);
        Assert.Empty(app.Sessions.Sessions);
        Assert.Empty(app.Sessions.Panes[0].Sessions);
        Assert.False(app.Sessions.HasSessions);
        Assert.Null(app.Sessions.ActiveSession);
    }

    [Fact]
    public async Task CloseAsync_WaitsForTheSessionToDisconnect()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));
        var session = app.Sessions.Sessions[0];
        var rdp = app.Rdp(session);
        var disconnected = new TaskCompletionSource();
        rdp.CloseResult = disconnected.Task;

        var closing = app.Sessions.CloseAsync(session);

        Assert.False(closing.IsCompleted);
        Assert.True(session.IsClosing);
        Assert.Null(app.Sessions.GetState(TestApp.Web01)); // The list no longer shows it.
        Assert.False(rdp.IsDisposed);
        disconnected.SetResult();
        await closing;
        Assert.True(rdp.IsDisposed);
    }

    [Fact]
    public async Task CloseAllAsync_ClosesEverySession()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());
        app.Sessions.Open(app.Quick("rv-smoke2.invalid"));
        app.Sessions.Layout.ApplyPreset(LayoutPreset.Columns2);

        await app.Sessions.CloseAllAsync();

        Assert.All(app.Factory.Created, rdp => Assert.Equal(["CloseAsync", "Dispose"], rdp.Calls));
        Assert.Equal(2, app.Views.Released.Count);
        Assert.Empty(app.Sessions.Sessions);
    }

    [Fact]
    public void ApplyPreset_UpdatesThePanesWithTheirLabels()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        var layoutChanged = 0;
        app.Sessions.LayoutChanged += (_, _) => layoutChanged++;

        app.Sessions.ApplyPreset(LayoutPreset.Columns2);

        Assert.Equal(LayoutPreset.Columns2, app.Sessions.Preset);
        Assert.Equal(["왼쪽", "오른쪽"], app.Sessions.Panes.Select(pane => pane.Label));
        Assert.Equal(["b.invalid"], app.Sessions.Panes[0].Sessions.Select(s => s.Title));
        Assert.Equal(["a.invalid"], app.Sessions.Panes[1].Sessions.Select(s => s.Title));
        Assert.All(app.Sessions.Panes, pane => Assert.True(pane.IsSplit));
        Assert.True(app.Sessions.Panes[0].IsActivePane);
        Assert.All(app.Sessions.Sessions, session => Assert.True(session.IsSelected));
        Assert.Equal("b.invalid", app.Sessions.ActiveSession?.Title);
        Assert.True(layoutChanged > 0);

        app.Sessions.ApplyPreset(LayoutPreset.Grid2x2);
        Assert.Equal(["왼쪽 위", "오른쪽 위", "왼쪽 아래", "오른쪽 아래"], app.Sessions.Panes.Select(pane => pane.Label));
        Assert.True(app.Sessions.Panes[2].IsEmpty);

        app.Sessions.ApplyPreset(LayoutPreset.Tabs);
        var single = Assert.Single(app.Sessions.Panes);
        Assert.Equal(["b.invalid", "a.invalid"], single.Sessions.Select(s => s.Title));
        Assert.False(single.IsSplit);
        Assert.Equal("b.invalid", app.Sessions.ActiveSession?.Title);
    }

    [Fact]
    public void MoveSession_ToAnotherPane_FocusesItThere()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        app.Sessions.Open(app.Quick("c.invalid"));
        app.Sessions.ApplyPreset(LayoutPreset.Rows2); // [a, c] [b]
        var focus = 0;
        app.Sessions.FocusRequested += (_, _) => focus++;
        var a = app.Sessions.Sessions[0];

        app.Sessions.MoveSession(a, app.Sessions.Panes[1].Id);

        Assert.Equal(["c.invalid"], app.Sessions.Panes[0].Sessions.Select(s => s.Title));
        Assert.Equal(["b.invalid", "a.invalid"], app.Sessions.Panes[1].Sessions.Select(s => s.Title));
        Assert.Same(a, app.Sessions.ActiveSession);
        Assert.Equal(1, focus);
    }

    [Fact]
    public void PaneDrop_UsesTheInsertionPointBeforeTheDraggedTabLeaves()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        app.Sessions.Open(app.Quick("c.invalid"));
        var pane = app.Sessions.Panes[0];
        var a = app.Sessions.Sessions[0];

        pane.Drop(a, 2); // Between b and c.

        Assert.Equal(["b.invalid", "a.invalid", "c.invalid"], pane.Sessions.Select(s => s.Title));
    }

    [Fact]
    public void ActivatePane_ByAClickInside_DoesNotMoveTheFocus()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        app.Sessions.ApplyPreset(LayoutPreset.Columns2); // [b] [a]
        var focus = 0;
        app.Sessions.FocusRequested += (_, _) => focus++;

        app.Sessions.Panes[1].Activate(focus: false);
        Assert.Equal("a.invalid", app.Sessions.ActiveSession?.Title);
        Assert.Equal(0, focus);

        app.Sessions.Panes[0].Activate();
        Assert.Equal("b.invalid", app.Sessions.ActiveSession?.Title);
        Assert.Equal(1, focus);
    }

    [Fact]
    public void ActivateNext_CyclesTheTabsOfTheActivePane()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));

        app.Sessions.ActivateNext(forward: true);
        Assert.Equal("a.invalid", app.Sessions.ActiveSession?.Title);
        app.Sessions.ActivateNext(forward: false);
        Assert.Equal("b.invalid", app.Sessions.ActiveSession?.Title);
    }

    [Fact]
    public void FocusReleaseAndMinimize_AreForwardedToTheShell()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());
        var released = 0;
        var minimized = 0;
        app.Sessions.FocusReleased += (_, _) => released++;
        app.Sessions.MinimizeRequested += (_, _) => minimized++;

        app.Rdp(app.Sessions.Sessions[0]).ReleaseFocus();
        app.Rdp(app.Sessions.Sessions[0]).RequestMinimize();

        Assert.Equal(1, released);
        Assert.Equal(1, minimized);
    }

    [Fact]
    public void ToggleFullScreen_OnlyForAConnectedSession()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());
        var rdp = app.Rdp(app.Sessions.Sessions[0]);

        app.Sessions.ToggleFullScreen();
        Assert.Empty(rdp.Calls);

        rdp.BecomeConnected(app.Time.Now);
        app.Sessions.ToggleFullScreen();
        Assert.Equal(["SetFullScreen(True)"], rdp.Calls);
    }

    [Fact]
    public async Task RunAsync_PerformsTheChosenAction()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());
        var session = app.Sessions.Sessions[0];
        var rdp = app.Rdp(session);
        rdp.BecomeConnected(app.Time.Now);

        await app.Sessions.RunAsync(session, SessionAction.SendCtrlAltDel);
        await app.Sessions.RunAsync(session, SessionAction.FullScreen);
        await app.Sessions.RunAsync(session, SessionAction.Disconnect);
        await app.Sessions.RunAsync(session, SessionAction.Reconnect);

        Assert.Equal(["SendCtrlAltDel", "SetFullScreen(True)", "Disconnect", "Reconnect"], rdp.Calls);

        await app.Sessions.RunAsync(session, SessionAction.Close);
        Assert.Empty(app.Sessions.Sessions);
    }

    [Fact]
    public void CatalogRename_RetitlesTheTab()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));
        var session = app.Sessions.Sessions[0];
        var node = (ConnectionNode)app.Catalog.Find(TestApp.Web01)!;

        app.Catalog.Update(node with { Name = "web-01 (운영)" });

        Assert.Equal("web-01 (운영)", session.Title);
        Assert.False(session.HasNewSettings);
    }

    [Fact]
    public void Reconnect_AfterTheSettingsChanged_StartsANewSessionInTheSameTab()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Db01));
        app.Sessions.Open(app.Quick());
        var old = app.Sessions.Sessions[0];
        app.Rdp(old).Fail(260, DisconnectKind.Network, string.Empty);
        var node = (ConnectionNode)app.Catalog.Find(TestApp.Db01)!;
        app.Catalog.Update(node with { Host = "db-01.contoso.test" });
        Assert.True(old.HasNewSettings);

        app.Sessions.Reconnect(old);

        Assert.Equal(3, app.Factory.Created.Count);
        Assert.True(app.Rdp(old).IsDisposed);
        Assert.Contains(old.Id, app.Views.Released);
        var replacement = Assert.Single(app.Sessions.Sessions, s => s.ConnectionId == TestApp.Db01);
        Assert.Equal("db-01.contoso.test", replacement.Connection.Host);
        Assert.Equal("db-01", replacement.Title);
        Assert.Equal(0, app.Sessions.Panes[0].Sessions.IndexOf(replacement));
        Assert.False(replacement.HasStarted); // Its view connects it once it is laid out.
        Assert.False(replacement.HasNewSettings); // Made with the saved settings (GR.md §9: the same check as Google Remote's).
    }

    [Fact]
    public void Reconnect_WithoutChanges_ReconnectsInPlace()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Db01));
        var session = app.Sessions.Sessions[0];
        app.Rdp(session).Fail(260, DisconnectKind.Network, string.Empty);

        session.ReconnectCommand.Execute(null);

        Assert.Single(app.Factory.Created);
        Assert.Equal(["Reconnect"], app.Rdp(session).Calls);
        Assert.True(session.HasStarted);
    }

    [Fact]
    public void CatalogDelete_TurnsTheSessionIntoAQuickConnection()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Files01));
        var session = app.Sessions.Sessions[0];

        app.Catalog.Delete(TestApp.Files01);

        Assert.True(session.IsQuickConnection);
        Assert.Single(app.Sessions.Sessions);
    }

    [Fact]
    public async Task EditAsync_FromTheErrorScreen_SavesAndReconnectsWithTheNewSettings()
    {
        var app = TestApp.WithSample();
        app.Dialogs.Factory = type => type == typeof(ConnectionEditorViewModel) ? app.CreateEditor() : null;
        app.Dialogs.OnShow = (viewModel, _) =>
        {
            var editor = (ConnectionEditorViewModel)viewModel!;
            Assert.Equal("db-01", editor.Name);
            editor.Host = "10.0.0.13";
            editor.PrimaryCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            return editor.Result;
        };
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Db01));
        var session = app.Sessions.Sessions[0];
        app.Rdp(session).Fail(516, DisconnectKind.Network, string.Empty);

        await session.EditCommand.ExecuteAsync(null);

        var replacement = Assert.Single(app.Sessions.Sessions);
        Assert.NotSame(session, replacement);
        Assert.Equal("10.0.0.13", replacement.Connection.Host);
        Assert.Equal("10.0.0.13", ((ConnectionNode)app.Catalog.Find(TestApp.Db01)!).Host);
    }

    [Fact]
    public async Task SaveConnectionAsync_QuickConnection_BecomesASavedConnection()
    {
        var app = new TestApp();
        app.Dialogs.Factory = type => type == typeof(ConnectionEditorViewModel) ? app.CreateEditor() : null;
        string? prefilledHost = null;
        string? title = null;
        app.Dialogs.OnShow = (viewModel, _) =>
        {
            var editor = (ConnectionEditorViewModel)viewModel!;
            prefilledHost = editor.Host;
            title = editor.Title;
            editor.Name = "스모크";
            editor.PrimaryCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            return editor.Result;
        };
        var quick = app.Quick("rv-smoke.invalid", 3390) with
        {
            Credentials = new CredentialsSettings { Mode = CredentialMode.Prompt, UserName = "smoke" },
        };
        app.Sessions.Open(quick);
        var session = app.Sessions.Sessions[0];

        await app.Sessions.SaveConnectionAsync(session);

        Assert.Equal("rv-smoke.invalid", prefilledHost);
        Assert.Equal(Strings.Editor_SaveSessionTitle, title);
        var saved = Assert.IsType<ConnectionNode>(app.Catalog.Find(session.ConnectionId!.Value));
        Assert.Equal(3390, saved.Port);
        Assert.Equal("smoke", saved.Settings?.Credentials?.UserName);
        Assert.False(session.IsQuickConnection);
        Assert.Equal("스모크", session.Title);
        Assert.Equal([saved.Id], app.Settings.Current.RecentConnectionIds);
        Assert.Equal(SessionState.Idle, app.Sessions.GetState(saved.Id));
    }

    [Fact]
    public void RemoteDesktopSize_EveryChangeIsLoggedOnce_AndAgainForTheNextConnection()
    {
        // SS-06: a resize shows in the log (one Information line per new remote size, nothing for the same size again).
        var app = new TestApp();
        app.Sessions.Open(app.Quick());
        var session = app.Sessions.Sessions[0];
        session.Start();
        var rdp = app.Rdp(session);

        rdp.BecomeConnected(app.Time.Now, (1230, 735));
        rdp.ChangeRemoteSize(1230, 735);
        rdp.ChangeRemoteSize(614, 735);
        rdp.Fail(264, DisconnectKind.Network, "시간이 초과되었습니다.");
        rdp.BecomeConnected(app.Time.Now, (614, 735));

        var line = $"Session {session.Id}: remote desktop ";
        Assert.Equal(
            [line + "1230x735", line + "614x735", line + "614x735"],
            app.WorkspaceLog.At(Microsoft.Extensions.Logging.LogLevel.Information)
                .Select(entry => entry.Message)
                .Where(message => message.Contains("remote desktop", StringComparison.Ordinal)));
    }
}
