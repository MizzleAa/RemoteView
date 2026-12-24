using RemoteView.App.Services;
using RemoteView.App.Sessions;
using RemoteView.App.ViewModels.Modals;
using RemoteView.Core.Model;
using RemoteView.Core.Sessions;
using RemoteView.Core.Tailscale;

namespace RemoteView.App.Tests;

/// <summary>
/// VP-03 (docs/plans/VPN.md D5, D8, §5.4.2): the workspace follows only RDP sessions to Tailscale addresses; the hint is
/// asked for after Connect() — never waited for —, refreshed for network and unknown failures only, cleared when the
/// session moves on, and a late answer is dropped. The log has the session and the hint's kind, never a name or address.
/// </summary>
public sealed class TailscaleSessionHintsTests
{
    private const string PeerHost = "rv-test-b.tailnet-test.ts.net";

    private static readonly TailscaleDevice OfflinePeer = TailscaleSamples.Device("rv-test-b", "100.64.0.12", online: false);

    [Theory]
    [InlineData("rv-test-b.tailnet-test.ts.net", false, true)]
    [InlineData("RV-TEST-B.TAILNET-TEST.TS.NET.", false, true)]
    [InlineData("100.64.0.12", false, true)]
    [InlineData("fd7a:115c:a1e0::c", false, true)]
    [InlineData("[fd7a:115c:a1e0::c]", false, true)]
    [InlineData("web-01.contoso.test", false, false)]
    [InlineData("10.0.0.12", false, false)]
    [InlineData("rv-smoke.invalid", false, false)]
    [InlineData("rv-smoke.invalid", true, true)]
    [InlineData("rv-smoke.INVALID", true, true)]
    [InlineData("web-01.contoso.test", true, false)]
    [InlineData("", true, false)]
    public void IsTailscaleHost_TheTwoRangesAndTsNet_InvalidOnlyWithTheSwitch(string host, bool invalidHostsToo, bool expected) =>
        Assert.Equal(expected, TailscaleSessionHints.IsTailscaleHost(host, invalidHostsToo));

    [Fact]
    public void OnlyRdpSessionsToTailscaleHosts()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("web-01.contoso.test"));
        app.Sessions.Open(app.GoogleQuick());
        foreach (var session in app.Sessions.Sessions)
        {
            session.Start();
        }

        Assert.Empty(app.Tailscale.Requests);

        app.Sessions.Open(app.Quick(PeerHost));
        var tailscale = app.Sessions.Sessions[^1];
        tailscale.Start();

        Assert.Equal([TailscaleSessionHints.ConnectingMaxAge], app.Tailscale.Requests);
        Assert.Equal(TimeSpan.FromSeconds(2), TailscaleSessionHints.ConnectingMaxAge);
    }

    /// <summary>D8: Connect() runs first and never waits for the check; the hint appears when the answer comes.</summary>
    [Fact]
    public void Connecting_NeverDelaysConnect()
    {
        var app = new TestApp();
        app.Tailscale.HoldChecks = true;
        app.Sessions.Open(app.Quick(PeerHost));
        var session = app.Sessions.Sessions.Single();

        session.Start();

        Assert.Equal(["Connect"], app.Rdp(session).Calls);
        Assert.Equal(SessionState.Connecting, session.State);
        Assert.Equal(1, app.Tailscale.PendingChecks);
        Assert.Null(session.TailscaleHint);

        app.Tailscale.Complete(TailscaleSamples.NotInstalled);

        Assert.Equal(TailscaleHint.NotInstalled, session.TailscaleHint?.Diagnosis.Hint);
        Assert.Equal("Tailscale 주소입니다. 이 PC에 Tailscale이 없어 연결되지 않을 수 있습니다.", session.TailscaleHintText);
    }

    /// <summary>
    /// Review fix m1: the session raises Connecting before it calls the ActiveX Connect() (as RdpSession does). Even an
    /// answer that is there at once (a reused result) is asked for and shown only on the UI context's next turn — after
    /// the call that connected — never inside the state change.
    /// </summary>
    [Fact]
    public void Connecting_CachedAnswer_IsShownOnTheNextTurn_AfterConnect()
    {
        var ui = new QueuedSynchronizationContext();
        var app = new TestApp { UiContext = ui };
        app.Tailscale.Snapshot = TailscaleSamples.InState(TailscaleBackendState.Stopped); // Answers at once, like a cached result.
        app.Sessions.Open(app.Quick(PeerHost));
        var session = app.Sessions.Sessions.Single();
        var rdp = app.Rdp(session);
        rdp.ConnectsAfterTheStateChange = true;

        session.Start();

        Assert.Equal(["Connect"], rdp.Calls);
        Assert.Equal(SessionState.Connecting, session.State);
        Assert.Empty(app.Tailscale.Requests);
        Assert.Null(session.TailscaleHint);

        ui.RunAll();

        Assert.Equal([TailscaleSessionHints.ConnectingMaxAge], app.Tailscale.Requests);
        Assert.Equal(TailscaleHint.Stopped, session.TailscaleHint?.Diagnosis.Hint);
        Assert.Equal("이 PC의 Tailscale이 꺼져 있어 연결되지 않을 수 있습니다.", session.TailscaleHintText);
    }

    /// <summary>m1: a turn that comes after the session moved on asks nothing (the generation was taken with the state change).</summary>
    [Fact]
    public void Connecting_TurnAfterTheSessionMovedOn_AsksNothing()
    {
        var ui = new QueuedSynchronizationContext();
        var app = new TestApp { UiContext = ui };
        app.Tailscale.Snapshot = TailscaleSamples.InState(TailscaleBackendState.Stopped);
        app.Sessions.Open(app.Quick(PeerHost));
        var session = app.Sessions.Sessions.Single();
        session.Start();

        app.Rdp(session).BecomeConnected(app.Time.Now);
        ui.RunAll();

        Assert.Empty(app.Tailscale.Requests);
        Assert.Null(session.TailscaleHint);
    }

    [Fact]
    public void Error_NetworkOrUnknownOnly_FreshCheck()
    {
        var app = new TestApp();
        app.Tailscale.Snapshot = TailscaleSamples.Running(OfflinePeer);
        app.Sessions.Open(app.Quick(PeerHost));
        var session = app.Sessions.Sessions.Single();
        session.Start();
        Assert.Equal(TailscaleHint.PeerOffline, session.TailscaleHint?.Diagnosis.Hint);

        app.Rdp(session).Fail(516, DisconnectKind.Network, "network");
        Assert.Equal([TailscaleSessionHints.ConnectingMaxAge, TimeSpan.Zero], app.Tailscale.Requests);
        Assert.Equal(TailscaleHint.PeerOffline, session.TailscaleHint?.Diagnosis.Hint);

        // Authentication, server, … failures have no hint and ask nothing.
        session.ReconnectCommand.Execute(null);
        app.Rdp(session).Fail(2055, DisconnectKind.Authentication, "logon");
        Assert.Null(session.TailscaleHint);
        Assert.Null(session.TailscaleHintText);
        Assert.Equal(3, app.Tailscale.Requests.Count);

        session.ReconnectCommand.Execute(null);
        app.Rdp(session).Fail(0, DisconnectKind.Unknown, string.Empty);
        Assert.Equal(TimeSpan.Zero, app.Tailscale.Requests[^1]);
        Assert.Equal(5, app.Tailscale.Requests.Count);
        Assert.Equal(TailscaleHint.PeerOffline, session.TailscaleHint?.Diagnosis.Hint);
    }

    /// <summary>Reason 260 for a name, with the other PC online: the IP is suggested (an IP host gets the "online" hint instead).</summary>
    [Fact]
    public void NameLookupFailed_SuggestsTheIp()
    {
        var app = new TestApp();
        app.Tailscale.Snapshot = TailscaleSamples.Running(TailscaleSamples.Device("rv-test-b", "100.64.0.12"));
        app.Sessions.Open(app.Quick(PeerHost));
        app.Sessions.Open(app.Quick("100.64.0.12"));
        var (byName, byIp) = (app.Sessions.Sessions[0], app.Sessions.Sessions[1]);
        byName.Start();
        byIp.Start();
        Assert.Null(byName.TailscaleHint); // Online while connecting: nothing blocks it.

        app.Rdp(byName).Fail(TailscaleSessionHints.NameLookupFailedReason, DisconnectKind.Network, "dns");
        app.Rdp(byIp).Fail(TailscaleSessionHints.NameLookupFailedReason, DisconnectKind.Network, "dns");

        Assert.Equal(TailscaleHint.PeerNameNotResolved, byName.TailscaleHint?.Diagnosis.Hint);
        Assert.Equal("이 PC가 Tailscale 이름을 찾지 못했습니다. 호스트를 이 IP 주소로 바꿔 보세요: 100.64.0.12", byName.TailscaleHintText);
        Assert.Equal(TailscaleHint.PeerOnline, byIp.TailscaleHint?.Diagnosis.Hint);
    }

    /// <summary>
    /// Review fix m2: the connecting screen said this PC's Tailscale is off (or signed out); the user turned it on meanwhile,
    /// yet the attempt failed — it started without Tailscale. The fresh check finds it running and the other PC online:
    /// "now on, reconnect" with [다시 연결] as the main button — not the other PC's Remote Desktop and firewall, nor the IP
    /// for a name that could not be found then.
    /// </summary>
    [Fact]
    public void Failure_AfterTheConnectingScreenBlamedThisPc_SaysItIsOnNow()
    {
        var app = new TestApp();
        var online = TailscaleSamples.Running(TailscaleSamples.Device("rv-test-b", "100.64.0.12"));
        app.Tailscale.Snapshot = TailscaleSamples.InState(TailscaleBackendState.Stopped);
        app.Sessions.Open(app.Quick(PeerHost));
        var session = app.Sessions.Sessions.Single();
        session.Start();
        Assert.Equal(TailscaleHint.Stopped, session.TailscaleHint?.Diagnosis.Hint);

        app.Tailscale.Snapshot = online;
        app.Rdp(session).Fail(516, DisconnectKind.Network, "network");

        Assert.Equal(TailscaleHint.NowRunning, session.TailscaleHint?.Diagnosis.Hint);
        Assert.Equal("연결을 시작할 때는 이 PC의 Tailscale이 준비되지 않았습니다. 이제 켜져 있으니 [다시 연결]을 누르세요.", session.TailscaleHintText);
        Assert.True(session.IsReconnectPrimary);
        Assert.False(session.ShowsOpenTailscale);
        Assert.False(session.ShowsRemoteAccessGuide);

        // Signed out while connecting, signed in meanwhile, and the name was not found then: the name was not the problem.
        app.Tailscale.Snapshot = TailscaleSamples.InState(TailscaleBackendState.NeedsLogin);
        session.ReconnectCommand.Execute(null);
        Assert.Equal(TailscaleHint.NeedsLogin, session.TailscaleHint?.Diagnosis.Hint);
        app.Tailscale.Snapshot = online;
        app.Rdp(session).Fail(TailscaleSessionHints.NameLookupFailedReason, DisconnectKind.Network, "dns");
        Assert.Equal(TailscaleHint.NowRunning, session.TailscaleHint?.Diagnosis.Hint);

        // The next attempt starts clean: Tailscale on from the start, so a failure is about the other PC again.
        session.ReconnectCommand.Execute(null);
        Assert.Null(session.TailscaleHint);
        app.Rdp(session).Fail(516, DisconnectKind.Network, "network");
        Assert.Equal(TailscaleHint.PeerOnline, session.TailscaleHint?.Diagnosis.Hint);
    }

    /// <summary>m2: the connecting cause belongs to its attempt — once the attempt got past connecting, a later failure is diagnosed on its own.</summary>
    [Fact]
    public void ConnectingCause_IsForgottenOnceTheAttemptMovesOn()
    {
        var app = new TestApp();
        app.Tailscale.Snapshot = TailscaleSamples.InState(TailscaleBackendState.Starting);
        app.Sessions.Open(app.Quick(PeerHost));
        var session = app.Sessions.Sessions.Single();
        var rdp = app.Rdp(session);
        session.Start();
        Assert.Equal(TailscaleHint.Starting, session.TailscaleHint?.Diagnosis.Hint);

        rdp.BecomeConnected(app.Time.Now);
        app.Tailscale.Snapshot = TailscaleSamples.Running(TailscaleSamples.Device("rv-test-b", "100.64.0.12"));
        rdp.Fail(516, DisconnectKind.Network, "network");

        Assert.Equal(TailscaleHint.PeerOnline, session.TailscaleHint?.Diagnosis.Hint);
    }

    /// <summary>The logon screen, connected, reconnecting, disconnecting and disconnected clear the hint.</summary>
    [Fact]
    public void Connected_ClearsTheHint()
    {
        var app = new TestApp();
        app.Tailscale.Snapshot = TailscaleSamples.InState(TailscaleBackendState.Stopped);
        app.Sessions.Open(app.Quick(PeerHost));
        var session = app.Sessions.Sessions.Single();
        var rdp = app.Rdp(session);

        foreach (var next in new Action[] { rdp.BeginLoggingOn, () => rdp.BecomeConnected(app.Time.Now), rdp.BeginReconnecting, rdp.BeginDisconnecting, () => rdp.End(DisconnectKind.LocalUser) })
        {
            session.ReconnectCommand.Execute(null);
            Assert.Equal(TailscaleHint.Stopped, session.TailscaleHint?.Diagnosis.Hint);

            next();

            Assert.Null(session.TailscaleHint);
            Assert.False(session.ShowsTailscaleHint);
        }
    }

    /// <summary>D8: an answer that comes after the session moved on, closed or was detached is dropped.</summary>
    [Fact]
    public async Task StaleResult_IsIgnored()
    {
        var app = new TestApp();
        app.Tailscale.HoldChecks = true;
        app.Sessions.Open(app.Quick(PeerHost));
        var session = app.Sessions.Sessions.Single();
        session.Start();

        app.Rdp(session).BecomeConnected(app.Time.Now);
        app.Tailscale.Complete(TailscaleSamples.InState(TailscaleBackendState.Stopped));
        Assert.Null(session.TailscaleHint);

        // Connecting again, then closing while the check runs.
        session.ReconnectCommand.Execute(null);
        Assert.Equal(1, app.Tailscale.PendingChecks);
        var close = app.Sessions.CloseAsync(session);
        app.Tailscale.Complete(TailscaleSamples.InState(TailscaleBackendState.Stopped));
        await close;
        Assert.Null(session.TailscaleHint);
        Assert.DoesNotContain(app.WorkspaceLog.Entries, entry => entry.Message.Contains("Tailscale hint", StringComparison.Ordinal));
    }

    /// <summary>A newer state's check wins over an older one that answers later.</summary>
    [Fact]
    public void OlderCheck_AnsweringLate_IsDropped()
    {
        var app = new TestApp();
        app.Tailscale.HoldChecks = true;
        app.Sessions.Open(app.Quick(PeerHost));
        var session = app.Sessions.Sessions.Single();
        session.Start();
        app.Rdp(session).Fail(516, DisconnectKind.Network, "network");
        Assert.Equal(2, app.Tailscale.PendingChecks);

        // Both answers arrive now: only the error's (the newer generation) is shown, as a failure.
        app.Tailscale.Complete(TailscaleSamples.Running(TailscaleSamples.Device("rv-test-b", "100.64.0.12")));

        Assert.Equal(TailscaleHint.PeerOnline, session.TailscaleHint?.Diagnosis.Hint);
    }

    /// <summary>D5: a 100.64.0.0/10 IPv4 host may be a carrier's or a company's address — never "no Tailscale" or "no such device".</summary>
    [Fact]
    public void SharedRangeIPv4_NeverBlamesAMissingTailscaleOrDevice()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("100.64.0.99"));
        var session = app.Sessions.Sessions.Single();
        session.Start();
        app.Rdp(session).Fail(516, DisconnectKind.Network, "network");
        Assert.Null(session.TailscaleHint);

        app.Tailscale.Snapshot = TailscaleSamples.Running(TailscaleSamples.Device("rv-test-b", "100.64.0.12"));
        session.ReconnectCommand.Execute(null);
        app.Rdp(session).Fail(516, DisconnectKind.Network, "network");
        Assert.Null(session.TailscaleHint);
    }

    [Fact]
    public async Task ClosedOrRecreatedSessions_AreNoLongerFollowed()
    {
        var app = TestApp.WithSample();
        app.Tailscale.Snapshot = TailscaleSamples.InState(TailscaleBackendState.Stopped);
        app.Sessions.Open(app.Quick(PeerHost));
        var session = app.Sessions.Sessions.Single();
        session.Start();

        await app.Sessions.CloseAsync(session);
        var requests = app.Tailscale.Requests.Count;
        app.Rdp(session).Fail(516, DisconnectKind.Network, "network"); // Late events of the closed session.

        Assert.Equal(requests, app.Tailscale.Requests.Count);
        Assert.Empty(app.Sessions.Sessions);
    }

    /// <summary>VPN.md §5.6: the hint's log line has the session id and the kind — no host, device name or address.</summary>
    [Fact]
    public void Logs_HaveNoDeviceNamesOrAddresses()
    {
        var app = new TestApp();
        app.Tailscale.Snapshot = TailscaleSamples.Running(TailscaleSamples.Device("rv-test-b", "100.64.0.12", online: false, lastSeen: app.Time.Now.AddHours(-3)));
        app.Sessions.Open(app.Quick(PeerHost));
        var session = app.Sessions.Sessions.Single();
        session.Start();
        app.Rdp(session).Fail(516, DisconnectKind.Network, "network");

        var lines = app.WorkspaceLog.Entries.Select(entry => entry.Message).Where(message => message.Contains("Tailscale", StringComparison.Ordinal)).ToList();

        Assert.Equal($"Session {session.Id}: Tailscale hint PeerOffline", lines[0]);
        Assert.All(lines, line =>
        {
            Assert.DoesNotContain("rv-test-b", line, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("100.64", line, StringComparison.Ordinal);
            Assert.DoesNotContain("tailnet-test", line, StringComparison.Ordinal);
        });
    }
}

/// <summary>
/// VP-03 status screen (DESIGN-SYSTEM §2.7; user decision 2026-12-21): the hint's sentence per screen, the buttons it adds
/// and exactly one main button — [Tailscale 열기] for a state of this PC (with its app), [Tailscale 받기] when this PC has
/// no Tailscale, [다시 연결] otherwise; [외부 접속 준비] is always secondary; never more than four buttons.
/// </summary>
public sealed class SessionViewModelTailscaleTests
{
    private static readonly TailscaleDevice Peer = TailscaleSamples.Device("rv-test-b", "100.64.0.12", online: false, lastSeen: new DateTimeOffset(2026, 12, 18, 8, 30, 0, TimeSpan.Zero));

    [Theory]
    [InlineData(TailscaleHint.NotInstalled, "Tailscale 주소입니다. 이 PC에 Tailscale을 설치하고 상대 PC와 같은 계정으로 로그인하세요.", "download", true, false)]
    [InlineData(TailscaleHint.ServiceNotRunning, "이 PC의 Tailscale 서비스가 실행 중이 아닙니다. Tailscale을 시작한 뒤 [다시 연결]을 누르세요.", "open", false, true)]
    [InlineData(TailscaleHint.Stopped, "이 PC의 Tailscale이 꺼져 있습니다. Tailscale을 켠 뒤 [다시 연결]을 누르세요.", "open", false, true)]
    [InlineData(TailscaleHint.NeedsLogin, "이 PC의 Tailscale에 로그인해야 합니다. 상대 PC와 같은 계정으로 로그인한 뒤 [다시 연결]을 누르세요.", "open", false, true)]
    [InlineData(TailscaleHint.NeedsApproval, "이 PC가 Tailscale 관리자 승인을 기다리고 있습니다. 관리 콘솔에서 승인한 뒤 [다시 연결]을 누르세요.", "open", false, true)]
    [InlineData(TailscaleHint.Starting, "이 PC의 Tailscale이 아직 연결하는 중입니다. 잠시 뒤 [다시 연결]을 누르세요.", "reconnect", false, true)]
    [InlineData(TailscaleHint.PeerNotFound, "이 PC의 Tailscale 네트워크에 이 주소의 기기가 없습니다. 상대 PC가 같은 계정으로 로그인했는지, 주소가 맞는지 확인하세요.", "reconnect", true, true)]
    [InlineData(TailscaleHint.PeerOffline, "상대 PC(rv-test-b)가 Tailscale에 연결되어 있지 않습니다(마지막 연결 12월 18일 08:30). 그 PC를 켜거나 깨운 뒤 [다시 연결]을 누르세요.", "reconnect", true, true)]
    [InlineData(TailscaleHint.PeerExpired, "상대 PC(rv-test-b)의 Tailscale 로그인이 만료되었습니다. 그 PC에서 Tailscale에 다시 로그인하세요.", "reconnect", true, true)]
    [InlineData(TailscaleHint.PeerNameNotResolved, "이 PC가 Tailscale 이름을 찾지 못했습니다. 호스트를 이 IP 주소로 바꿔 보세요: 100.64.0.12", "reconnect", false, true)]
    [InlineData(TailscaleHint.PeerOnline, "상대 PC(rv-test-b)는 Tailscale에 연결되어 있습니다. 그 PC의 원격 데스크톱, 방화벽, Tailscale의 '들어오는 연결 허용'을 확인하세요.", "reconnect", true, true)]
    [InlineData(TailscaleHint.NowRunning, "연결을 시작할 때는 이 PC의 Tailscale이 준비되지 않았습니다. 이제 켜져 있으니 [다시 연결]을 누르세요.", "reconnect", false, true)]
    public void Hint_SelectsTextAndButtons(TailscaleHint hint, string text, string main, bool guide, bool edit)
    {
        var (app, session) = SavedSessionInError();

        session.TailscaleHint = Hint(hint);

        Assert.True(session.ShowsTailscaleHint);
        Assert.Equal(text, session.TailscaleHintText);
        Assert.Equal(main == "open", session.ShowsOpenTailscale);
        Assert.Equal(main == "open", session.IsOpenTailscalePrimary);
        Assert.Equal(main == "download", session.ShowsDownloadTailscale);
        Assert.Equal(main == "download", session.IsDownloadTailscalePrimary);
        Assert.Equal(main == "reconnect", session.IsReconnectPrimary);
        Assert.True(session.ShowsReconnect);
        Assert.Equal(guide, session.ShowsRemoteAccessGuide);
        Assert.Equal(edit, session.ShowsEdit);
        Assert.True(session.ShowsStatusActions);
        _ = app;
    }

    /// <summary>Every hint, with and without the Tailscale app, saved or quick: exactly one main button and at most four buttons.</summary>
    [Fact]
    public void ExactlyOneMainButton_AtMostFourButtons()
    {
        foreach (var saved in new[] { true, false })
        {
            foreach (var hint in Enum.GetValues<TailscaleHint>())
            {
                foreach (var hasApp in new[] { true, false })
                {
                    var (_, session) = saved ? SavedSessionInError() : QuickSessionInError();
                    session.TailscaleHint = hint == TailscaleHint.None ? null : Hint(hint, hasApp);

                    var primaries = new[] { session.IsReconnectPrimary, session.IsOpenTailscalePrimary, session.IsDownloadTailscalePrimary, session.IsComponentsPrimary, session.ShowsReopenInApp };
                    Assert.True(primaries.Count(primary => primary) == 1, $"{hint} (app {hasApp}, saved {saved}): {primaries.Count(primary => primary)} main buttons.");
                    var buttons = new[] { session.ShowsOpenTailscale, session.ShowsDownloadTailscale, session.ShowsReconnect, session.ShowsRemoteAccessGuide, session.ShowsEdit, session.ShowsStatusActions };
                    Assert.True(buttons.Count(shown => shown) <= 4, $"{hint} (app {hasApp}, saved {saved}): {buttons.Count(shown => shown)} buttons.");
                }
            }
        }
    }

    /// <summary>Without the Tailscale app there is no [Tailscale 열기]: [다시 연결] is the main button and the sentence stays.</summary>
    [Fact]
    public void WithoutTheApp_ReconnectIsTheMainButton()
    {
        var (_, session) = SavedSessionInError();

        session.TailscaleHint = Hint(TailscaleHint.Stopped, hasApp: false);

        Assert.False(session.ShowsOpenTailscale);
        Assert.True(session.IsReconnectPrimary);
        Assert.Equal("이 PC의 Tailscale이 꺼져 있습니다. Tailscale을 켠 뒤 [다시 연결]을 누르세요.", session.TailscaleHintText);
    }

    /// <summary>The connecting screen: its own sentence, [Tailscale 열기|받기] secondary before [취소], no guide and no main button.</summary>
    [Theory]
    [InlineData(TailscaleHint.NotInstalled, "Tailscale 주소입니다. 이 PC에 Tailscale이 없어 연결되지 않을 수 있습니다.", false, true)]
    [InlineData(TailscaleHint.ServiceNotRunning, "이 PC의 Tailscale 서비스가 실행 중이 아니어서 연결되지 않을 수 있습니다.", true, false)]
    [InlineData(TailscaleHint.Stopped, "이 PC의 Tailscale이 꺼져 있어 연결되지 않을 수 있습니다.", true, false)]
    [InlineData(TailscaleHint.NeedsLogin, "이 PC의 Tailscale에 로그인해야 연결됩니다.", true, false)]
    [InlineData(TailscaleHint.NeedsApproval, "이 PC가 Tailscale 관리자 승인을 기다리고 있어 연결되지 않을 수 있습니다.", true, false)]
    [InlineData(TailscaleHint.Starting, "이 PC의 Tailscale이 아직 연결하는 중입니다.", false, false)]
    [InlineData(TailscaleHint.PeerNotFound, "이 PC의 Tailscale 네트워크에 이 주소의 기기가 없습니다.", false, false)]
    [InlineData(TailscaleHint.PeerOffline, "상대 PC(rv-test-b)가 Tailscale에 연결되어 있지 않습니다. 꺼져 있거나 절전 중일 수 있습니다.", false, false)]
    [InlineData(TailscaleHint.PeerExpired, "상대 PC(rv-test-b)의 Tailscale 로그인이 만료되었습니다.", false, false)]
    public void Connecting_ShowsItsSentence_AndSecondaryButtonsBeforeCancel(TailscaleHint hint, string text, bool open, bool download)
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));
        var session = app.Sessions.Sessions.Single();
        session.Start();

        session.TailscaleHint = Hint(hint);

        Assert.Equal(SessionScreen.Progress, session.Screen);
        Assert.Equal(text, session.TailscaleHintText);
        Assert.Equal(open, session.ShowsOpenTailscale);
        Assert.Equal(download, session.ShowsDownloadTailscale);
        Assert.False(session.IsOpenTailscalePrimary);
        Assert.False(session.IsDownloadTailscalePrimary);
        Assert.False(session.ShowsRemoteAccessGuide);
        Assert.True(session.CanCancel);
        Assert.True(session.ShowsStatusButtons);
        Assert.False(session.ShowsStatusActions); // No [닫기] while connecting.
    }

    /// <summary>Failures-only hints are not said while connecting, and no screen but these two shows a hint.</summary>
    [Fact]
    public void OtherScreens_ShowNoHint()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));
        var session = app.Sessions.Sessions.Single();
        session.Start();
        session.TailscaleHint = Hint(TailscaleHint.PeerOnline);
        Assert.Null(session.TailscaleHintText);
        session.TailscaleHint = Hint(TailscaleHint.NowRunning);
        Assert.Null(session.TailscaleHintText);

        var rdp = app.Rdp(session);
        rdp.BecomeConnected(app.Time.Now);
        session.TailscaleHint = Hint(TailscaleHint.Stopped);
        Assert.False(session.ShowsTailscaleHint);
        Assert.False(session.ShowsOpenTailscale);

        rdp.End(DisconnectKind.LocalUser);
        Assert.False(session.ShowsTailscaleHint);
        Assert.True(session.IsReconnectPrimary);
    }

    /// <summary>No hint: the RDP status screens stay exactly as they were.</summary>
    [Fact]
    public void NoHint_TheStatusScreenStaysAsItWas()
    {
        var (_, session) = SavedSessionInError();

        Assert.Null(session.TailscaleHint);
        Assert.False(session.ShowsTailscaleHint);
        Assert.False(session.ShowsOpenTailscale);
        Assert.False(session.ShowsDownloadTailscale);
        Assert.False(session.ShowsRemoteAccessGuide);
        Assert.True(session.IsReconnectPrimary);
        Assert.True(session.ShowsEdit);
        Assert.True(session.ShowsStatusButtons);
    }

    [Fact]
    public void PeerOffline_WithoutALastSeenTime_LeavesItOut()
    {
        var (_, session) = SavedSessionInError();

        session.TailscaleHint = new TailscaleSessionHint(new TailscaleDiagnosis(TailscaleHint.PeerOffline, Peer with { LastSeen = null }), true);

        Assert.Equal("상대 PC(rv-test-b)가 Tailscale에 연결되어 있지 않습니다. 그 PC를 켜거나 깨운 뒤 [다시 연결]을 누르세요.", session.TailscaleHintText);
    }

    [Fact]
    public void NameNotResolved_WithoutAnAddress_SaysToUseTheIp()
    {
        var (_, session) = SavedSessionInError();

        session.TailscaleHint = new TailscaleSessionHint(new TailscaleDiagnosis(TailscaleHint.PeerNameNotResolved, Peer with { Addresses = [] }), true);

        Assert.Equal("이 PC가 Tailscale 이름을 찾지 못했습니다. 상대 PC의 Tailscale IP 주소로 연결해 보세요.", session.TailscaleHintText);
    }

    [Fact]
    public void HintChange_RaisesTheStatusProperties()
    {
        var (_, session) = SavedSessionInError();
        var changed = new List<string?>();
        session.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        session.TailscaleHint = Hint(TailscaleHint.NotInstalled);
        session.TailscaleHint = Hint(TailscaleHint.NotInstalled); // Equal: nothing more.

        foreach (var name in new[]
        {
            nameof(SessionViewModel.TailscaleHint), nameof(SessionViewModel.TailscaleHintText), nameof(SessionViewModel.ShowsTailscaleHint),
            nameof(SessionViewModel.ShowsDownloadTailscale), nameof(SessionViewModel.IsDownloadTailscalePrimary), nameof(SessionViewModel.IsReconnectPrimary),
            nameof(SessionViewModel.ShowsRemoteAccessGuide), nameof(SessionViewModel.ShowsEdit), nameof(SessionViewModel.ShowsOpenTailscale),
        })
        {
            Assert.Equal(1, changed.Count(change => change == name));
        }
    }

    /// <summary>A Tailscale hint, with the other PC for the hints about it; <paramref name="hasApp"/>: [Tailscale 열기] can start the app.</summary>
    internal static TailscaleSessionHint Hint(TailscaleHint hint, bool hasApp = true) =>
        new(new TailscaleDiagnosis(hint, hint is TailscaleHint.PeerOffline or TailscaleHint.PeerExpired or TailscaleHint.PeerNameNotResolved or TailscaleHint.PeerOnline ? Peer : null), hasApp);

    /// <summary>web-01 (a saved connection) on its error screen after a network failure; the clock is 2026-12-21 10:00 UTC.</summary>
    internal static (TestApp App, SessionViewModel Session) SavedSessionInError()
    {
        var app = TestApp.WithSample();
        app.Time.Now = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));
        var session = app.Sessions.Sessions.Single();
        session.Start();
        app.Rdp(session).Fail(516, DisconnectKind.Network, "network");
        Assert.Equal(SessionScreen.Error, session.Screen);
        return (app, session);
    }

    private static (TestApp App, SessionViewModel Session) QuickSessionInError()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());
        var session = app.Sessions.Sessions.Single();
        session.Start();
        app.Rdp(session).Fail(516, DisconnectKind.Network, "network");
        return (app, session);
    }
}

/// <summary>
/// VP-03 actions of the status screen (DESIGN-SYSTEM §2.7): [Tailscale 열기] starts the app (an error over the session's
/// window when it cannot), [Tailscale 받기] opens the official download page (the address to copy over that window when
/// it cannot — user decision 2026-12-21), [외부 접속 준비] opens the settings at '외부 접속' over that window.
/// </summary>
public sealed class SessionWorkspaceTailscaleTests
{
    [Fact]
    public async Task OpenTailscale_FailureShowsAnError_OverTheSessionsWindow()
    {
        var (app, session) = SessionViewModelTailscaleTests.SavedSessionInError();
        session.TailscaleHint = SessionViewModelTailscaleTests.Hint(TailscaleHint.Stopped);
        await app.Sessions.RunAsync(session, SessionAction.Detach);
        var window = Assert.Single(app.Sessions.FloatingWindows);

        await session.OpenTailscaleCommand.ExecuteAsync(null);
        Assert.Equal(1, app.Tailscale.OpenAppCalls);
        Assert.Empty(app.Dialogs.Shown);

        app.Tailscale.OpenAppResult = false;
        await session.OpenTailscaleCommand.ExecuteAsync(null);

        var error = Assert.IsType<MessageViewModel>(Assert.Single(app.Dialogs.Shown));
        Assert.Equal("Tailscale을 열지 못했습니다", error.Title);
        Assert.Equal((typeof(MessageViewModel), window.Owner), app.Dialogs.Owners[^1]);
    }

    [Fact]
    public async Task DownloadTailscale_OpensTheDownloadPage_FailureOffersTheAddressToCopy()
    {
        var (app, session) = SessionViewModelTailscaleTests.SavedSessionInError();
        session.TailscaleHint = SessionViewModelTailscaleTests.Hint(TailscaleHint.NotInstalled);
        await app.Sessions.RunAsync(session, SessionAction.Detach);
        var window = Assert.Single(app.Sessions.FloatingWindows);

        await session.DownloadTailscaleCommand.ExecuteAsync(null);
        Assert.Equal([new Uri("https://tailscale.com/download")], app.Launcher.OpenedUrls);
        Assert.Empty(app.Dialogs.Shown);

        app.Launcher.Succeeds = false;
        await session.DownloadTailscaleCommand.ExecuteAsync(null);

        var error = Assert.IsType<MessageViewModel>(Assert.Single(app.Dialogs.Shown));
        Assert.Equal("https://tailscale.com/download", error.Detail);
        Assert.Equal("주소 복사", error.SecondaryText);
        Assert.Equal((typeof(MessageViewModel), window.Owner), app.Dialogs.Owners[^1]);
    }

    [Fact]
    public async Task RemoteAccessGuide_OpensSettingsAtItsSection_OverTheSessionsWindow()
    {
        var (app, session) = SessionViewModelTailscaleTests.SavedSessionInError();
        app.UseRealModals();
        session.TailscaleHint = SessionViewModelTailscaleTests.Hint(TailscaleHint.PeerOffline);
        await app.Sessions.RunAsync(session, SessionAction.Detach);
        var window = Assert.Single(app.Sessions.FloatingWindows);

        await session.ShowRemoteAccessGuideCommand.ExecuteAsync(null);

        var settings = Assert.IsType<SettingsViewModel>(Assert.Single(app.Dialogs.Shown));
        Assert.Equal(SettingsSection.RemoteAccess, settings.SelectedSection);
        Assert.Equal((typeof(SettingsViewModel), window.Owner), app.Dialogs.Owners[^1]);
    }

    /// <summary>In the main window the modals belong to the main window.</summary>
    [Fact]
    public async Task InTheMainWindow_TheModalsBelongToIt()
    {
        var (app, session) = SessionViewModelTailscaleTests.SavedSessionInError();
        app.Tailscale.OpenAppResult = false;

        await session.OpenTailscaleCommand.ExecuteAsync(null);
        await session.ShowRemoteAccessGuideCommand.ExecuteAsync(null);

        Assert.Equal([(typeof(MessageViewModel), DialogOwner.Main), (typeof(SettingsViewModel), DialogOwner.Main)], app.Dialogs.Owners);
    }
}
