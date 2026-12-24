using RemoteView.Core.Model;

namespace RemoteView.UiTests;

/// <summary>
/// VP-02 in the app (docs/plans/VPN.md step 2b): [Tailscale 기기] in the connection editor and quick connect, and the
/// 'Tailscale 기기' modal. This PC's Tailscale is a made-up status file (REMOTEVIEW_TEST_TAILSCALE, <see cref="TailscaleFixture"/>)
/// or a state — no Tailscale process starts. A picked address is never saved and never connected to (VPN.md safety rules):
/// the editor is cancelled, quick connect closed. Snapshots: connection-editor-tailscale, tailscale-devices,
/// tailscale-devices-stopped — light and dark.
/// </summary>
[Trait("Category", "UI")]
public sealed class TailscaleDevicesTests
{
    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void Editor_PicksADevice_FillsHostAndName(ThemeMode theme)
    {
        var name = theme.ToString().ToLowerInvariant();
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, theme);
            using var app = AppSession.Launch(data, new Dictionary<string, string>(StringComparer.Ordinal) { [AppSession.TailscaleVariable] = TailscaleFixture.Running(data) });
            RemoteAccessTests.WaitForSwitches(app);

            // [Tailscale 기기] on the host's label line of a new RDP connection.
            var editor = app.OpenFromSidebar("Sidebar.NewConnection", "Modal.ConnectionEditor");
            var picker = app.FindIn(editor, "Modal.ConnectionEditor.PickTailscaleDevice");
            app.WaitUntil(() => !picker.IsOffscreen, "[Tailscale 기기]");
            app.Capture($"connection-editor-tailscale-{name}");

            // The modal: online first, then Windows, then by name; this PC is not listed.
            AppSession.Invoke(picker);
            var devices = app.WaitForModal("Modal.TailscaleDevices");
            app.WaitUntil(() => AppSession.Visible(devices, "Modal.TailscaleDevices.Device").Count == 3, "the three devices");
            Assert.Equal(["rv-test-home", "rv-test-phone", "rv-test-office"], AppSession.Visible(devices, "Modal.TailscaleDevices.Device").Select(row => row.Name));
            Assert.Equal("rv-test-home.tailnet-test.ts.net", app.FindIn(devices, "Modal.TailscaleDevices.AddressPreview").Name);
            Assert.Equal("기기 3대", app.FindIn(devices, "Modal.FooterNote").Name);
            app.Capture($"tailscale-devices-{name}");

            AppSession.Invoke(app.FindIn(devices, "Modal.Primary")); // [선택]
            app.WaitForClosed("Modal.TailscaleDevices");
            app.WaitUntil(() => Value(app.FindIn(editor, "Modal.ConnectionEditor.Host")) == "rv-test-home.tailnet-test.ts.net", "the host");
            Assert.Equal("rv-test-home", Value(app.FindIn(editor, "Modal.ConnectionEditor.Name")));
            Assert.Equal("3389", Value(app.FindIn(editor, "Modal.ConnectionEditor.Port")));
            app.WaitForFocus("Modal.ConnectionEditor.Host");

            // Not saved: cancel and discard the changes.
            AppSession.Invoke(app.FindIn(editor, "Modal.Secondary"));
            var discard = app.WaitForModal("Modal.Confirm");
            AppSession.Invoke(app.FindIn(discard, "Modal.Primary"));
            app.WaitForClosed("Modal.ConnectionEditor");
            var saved = Path.Combine(data, "connections.json");
            Assert.False(File.Exists(saved) && File.ReadAllText(saved).Contains("rv-test-home", StringComparison.Ordinal), "The picked device was not saved.");
            RemoteAccessTests.AssertNoDeviceInTheLog(app);
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    /// <summary>Quick connect: the picked device's IP fills the address; nothing connects (the modal is closed).</summary>
    [Fact]
    public void QuickConnect_PicksADevice_FillsTheAddress()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, ThemeMode.Light);
            using var app = AppSession.Launch(data, new Dictionary<string, string>(StringComparer.Ordinal) { [AppSession.TailscaleVariable] = TailscaleFixture.Running(data) });
            RemoteAccessTests.WaitForSwitches(app);

            var quick = app.OpenFromSidebar("Sidebar.QuickConnect", "Modal.QuickConnect");
            AppSession.Invoke(app.FindIn(quick, "Modal.QuickConnect.PickTailscaleDevice"));
            var devices = app.WaitForModal("Modal.TailscaleDevices");
            app.WaitUntil(() => AppSession.Visible(devices, "Modal.TailscaleDevices.Device").Count == 3, "the devices");
            AppSession.Select(app.FindIn(devices, "Modal.TailscaleDevices.AddressKind.Ip"));
            app.WaitUntil(() => app.FindIn(devices, "Modal.TailscaleDevices.AddressPreview").Name == "100.64.0.11", "the IP to fill in");
            AppSession.Invoke(app.FindIn(devices, "Modal.Primary"));
            app.WaitForClosed("Modal.TailscaleDevices");

            app.WaitUntil(() => Value(app.FindIn(quick, "Modal.QuickConnect.Address")) == "100.64.0.11", "the address");
            app.WaitForFocus("Modal.QuickConnect.Address");
            app.CloseModal(quick);
            Assert.Empty(SessionLayoutTests.TabNames(app));
            Assert.Equal(0, app.CountInLog("connecting to"));
            RemoteAccessTests.AssertNoDeviceInTheLog(app);
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    /// <summary>Tailscale is off: the modal says so, with [Tailscale 열기] (the switch only logs it) and [다시 확인]; nothing to choose.</summary>
    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void Picker_Stopped_ShowsTheCause(ThemeMode theme)
    {
        var name = theme.ToString().ToLowerInvariant();
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, theme);
            using var app = AppSession.Launch(data, new Dictionary<string, string>(StringComparer.Ordinal) { [AppSession.TailscaleVariable] = "stopped" });
            RemoteAccessTests.WaitForSwitches(app);

            var quick = app.OpenFromSidebar("Sidebar.QuickConnect", "Modal.QuickConnect");
            AppSession.Invoke(app.FindIn(quick, "Modal.QuickConnect.PickTailscaleDevice"));
            var devices = app.WaitForModal("Modal.TailscaleDevices");
            var problem = app.FindIn(devices, "Modal.TailscaleDevices.Problem");
            app.WaitUntil(() => problem.Name == "Tailscale이 꺼져 있습니다", "the cause");
            Assert.Single(AppSession.Visible(devices, "Modal.TailscaleDevices.Open"));
            Assert.Single(AppSession.Visible(devices, "Modal.TailscaleDevices.Recheck"));
            Assert.Empty(AppSession.Visible(devices, "Modal.TailscaleDevices.List"));
            Assert.Empty(AppSession.Visible(devices, "Modal.TailscaleDevices.Download"));
            Assert.False(app.FindIn(devices, "Modal.Primary").IsEnabled);
            app.Capture($"tailscale-devices-stopped-{name}");

            AppSession.Invoke(app.FindIn(devices, "Modal.TailscaleDevices.Open"));
            app.WaitUntil(() => app.CountInLog("Test Tailscale: the app would open") == 1, "[Tailscale 열기]");
            app.CloseModal(devices);
            app.CloseModal(quick);
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    private static string Value(FlaUI.Core.AutomationElements.AutomationElement element) => element.Patterns.Value.Pattern.Value.Value;
}
