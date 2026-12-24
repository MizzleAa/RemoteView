using RemoteView.App.ViewModels.Modals;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;

namespace RemoteView.App.Tests;

/// <summary>
/// The connection editor's [Tailscale 기기] (VP-02; DESIGN-SYSTEM §3.2 '편집기·빠른 연결의 [Tailscale 기기]'; VPN.md D6): every
/// RDP connection, Tailscale installed or not (review fix m4); a picked device fills the host and — only when it is
/// empty — the name; the port stays; cancelling changes nothing. The device modal is the real one over the test's Tailscale.
/// </summary>
public sealed class ConnectionEditorTailscaleTests
{
    /// <summary>Review fix m4: there for every RDP connection, whether this PC has Tailscale or not — nothing is detected.</summary>
    [Fact]
    public void Picker_AlwaysForRdp_InstalledOrNot()
    {
        foreach (var installed in new[] { false, true })
        {
            var app = new TestApp();
            app.Components.Set(RemoteComponent.Tailscale, installed, installed ? TailscaleSamples.Version : null);
            var editor = app.CreateEditor();
            editor.InitializeNew(null);
            Assert.True(editor.ShowsTailscalePicker);

            var changes = new List<string?>();
            editor.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
            editor.Protocol = ConnectionProtocol.GoogleRemote;
            Assert.False(editor.ShowsTailscalePicker);
            Assert.Contains(nameof(editor.ShowsTailscalePicker), changes);
            editor.Protocol = ConnectionProtocol.Rdp;
            Assert.True(editor.ShowsTailscalePicker);

            Assert.DoesNotContain(RemoteComponent.Tailscale, app.Components.Probed);
        }
    }

    [Fact]
    public async Task Pick_FillsHost_AndNameOnlyWhenEmpty()
    {
        var app = PickerApp(pick: "rv-test-b");
        var editor = app.CreateEditor();
        editor.InitializeNew(null);
        editor.PortText = "3390";
        var picked = 0;
        editor.TailscaleDevicePicked += (_, _) => picked++;

        await editor.PickTailscaleDeviceCommand.ExecuteAsync(null);

        Assert.Equal(typeof(TailscaleDevicesViewModel), Assert.Single(app.Dialogs.Requested));
        Assert.Equal("rv-test-b.tailnet-test.ts.net", editor.Host);
        Assert.Equal("rv-test-b", editor.Name);
        Assert.Equal("3390", editor.PortText);
        Assert.Equal(1, picked);
        Assert.True(editor.IsDirty);

        // A name the user typed stays.
        editor.Name = "집 PC";
        await editor.PickTailscaleDeviceCommand.ExecuteAsync(null);
        Assert.Equal("집 PC", editor.Name);
        Assert.Equal("rv-test-b.tailnet-test.ts.net", editor.Host);
    }

    [Fact]
    public async Task Pick_Cancelled_ChangesNothing()
    {
        var app = PickerApp(pick: null);
        var editor = app.CreateEditor();
        editor.InitializeEdit(TestApp.Web01);
        var picked = 0;
        editor.TailscaleDevicePicked += (_, _) => picked++;

        await editor.PickTailscaleDeviceCommand.ExecuteAsync(null);

        Assert.Equal("web-01.contoso.test", editor.Host);
        Assert.Equal("web-01", editor.Name);
        Assert.False(editor.IsDirty);
        Assert.Equal(0, picked);
    }

    /// <summary>
    /// An app with Tailscale installed and two devices; the device modal is the real one and the "user" picks
    /// <paramref name="pick"/> by name — or cancels (null).
    /// </summary>
    internal static TestApp PickerApp(string? pick)
    {
        var app = TestApp.WithSample();
        app.Components.Set(RemoteComponent.Tailscale, true, TailscaleSamples.Version);
        app.Tailscale.Snapshot = TailscaleSamples.Running(
            TailscaleSamples.Device("rv-test-a", "100.64.0.11"),
            TailscaleSamples.Device("rv-test-b", "100.64.0.12"));
        app.UseRealModals();
        app.Dialogs.OnShow = (modal, _) =>
        {
            if (modal is not TailscaleDevicesViewModel devices || pick is null)
            {
                return false;
            }

            devices.SelectedDevice = devices.Devices.Single(row => row.Name == pick);
            devices.PrimaryCommand.Execute(null);
            return devices.Result;
        };
        return app;
    }
}

/// <summary>
/// Quick connect's [Tailscale 기기] (VP-02): always there (review fix m4 — without Tailscale its modal says how to install
/// it); a picked device fills the address — nothing connects (Enter or [연결] does), the modal stays open; cancelling
/// changes nothing.
/// </summary>
public sealed class QuickConnectTailscaleTests
{
    /// <summary>
    /// Review fix m4 (the user's "다운로드 링크도 같이 안내"): on a PC without Tailscale the picker opens the device modal,
    /// which offers the download page and '외부 접속 준비'; the address stays and nothing is detected by quick connect.
    /// </summary>
    [Fact]
    public async Task Picker_WithoutTailscale_OpensTheInstallGuide()
    {
        var app = new TestApp();
        app.UseRealModals();
        TailscaleDevicesViewModel? shown = null;
        app.Dialogs.OnShow = (modal, _) =>
        {
            shown = modal as TailscaleDevicesViewModel;
            return false; // The user closes it.
        };
        var quick = app.CreateQuickConnect();
        quick.Address = "rv-smoke.invalid";

        await quick.PickTailscaleDeviceCommand.ExecuteAsync(null);

        Assert.NotNull(shown);
        Assert.Equal(TailscaleDevicesProblem.NotInstalled, shown.Problem);
        Assert.Equal("이 PC에 Tailscale이 없습니다", shown.ProblemTitle);
        Assert.True(shown.ShowsDownload);
        Assert.True(shown.ShowsGuide);
        Assert.Equal("rv-smoke.invalid", quick.Address);
        Assert.Empty(app.Workspace.Opened);
        Assert.DoesNotContain(RemoteComponent.Tailscale, app.Components.Probed);
    }

    [Fact]
    public async Task Pick_FillsTheAddress_DoesNotConnect()
    {
        var app = ConnectionEditorTailscaleTests.PickerApp(pick: "rv-test-a");
        var quick = app.CreateQuickConnect();
        var closed = false;
        quick.CloseRequested += (_, _) => closed = true;
        var picked = 0;
        quick.TailscaleDevicePicked += (_, _) => picked++;

        await quick.PickTailscaleDeviceCommand.ExecuteAsync(null);

        Assert.Equal("rv-test-a.tailnet-test.ts.net", quick.Address);
        Assert.Empty(app.Workspace.Opened);
        Assert.False(closed);
        Assert.Equal(1, picked);
        Assert.True(quick.PrimaryCommand.CanExecute(null));
    }

    [Fact]
    public async Task Pick_Cancelled_ChangesNothing()
    {
        var app = ConnectionEditorTailscaleTests.PickerApp(pick: null);
        var quick = app.CreateQuickConnect();
        quick.Address = "rv-smoke.invalid";

        await quick.PickTailscaleDeviceCommand.ExecuteAsync(null);

        Assert.Equal("rv-smoke.invalid", quick.Address);
        Assert.Empty(app.Workspace.Opened);
    }
}
