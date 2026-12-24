using Microsoft.Extensions.Logging;
using MSTSCLib;
using RemoteView.Rdp.ActiveX;

namespace RemoteView.Rdp.Settings;

/// <summary>
/// Applies an <see cref="RdpConnectPlan"/> to the ActiveX before <c>Connect()</c>, in the order of
/// RDP-HOSTING-GUIDE §3. Thin on purpose: every decision is made by <see cref="RdpSettingsMapper"/>. Each property is
/// set separately so one failure does not stop the others; failures are logged with the member name and HRESULT
/// (never the value). Only the server and the port are required. UI thread only.
/// </summary>
internal static class RdpSettingsApplier
{
    /// <summary>Returns false when a required setting could not be applied (the connection must not start).</summary>
    public static bool Apply(IMsRdpClient9 client, object? ocx, RdpConnectPlan plan, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(logger);

        var apply = new Applier(logger);
        var nonScriptable = ocx as IMsRdpClientNonScriptable5;
        var extended = ocx as IMsRdpExtendedSettings;
        if (nonScriptable is null)
        {
            logger.LogWarning("RDP control lacks {Interface}; those settings are skipped", nameof(IMsRdpClientNonScriptable5));
        }

        if (extended is null)
        {
            logger.LogWarning("RDP control lacks {Interface}; those settings are skipped", nameof(IMsRdpExtendedSettings));
        }

        // 1. Server and port
        apply.Set("Server", () => client.Server = plan.Server, required: true);
        var advanced = apply.Get("AdvancedSettings9", () => client.AdvancedSettings9, required: true);
        if (advanced is null)
        {
            return false;
        }

        apply.Set("AdvancedSettings9.RDPPort", () => advanced.RDPPort = plan.Port, required: true);

        // 2. Credentials. The plaintext is taken from the plan right here and not kept.
        apply.Set("UserName", () => client.UserName = plan.UserName ?? string.Empty);
        apply.Set("Domain", () => client.Domain = plan.Domain ?? string.Empty);
        if (plan.Password?.Take() is { } password)
        {
            apply.Set("AdvancedSettings9.ClearTextPassword", () => advanced.ClearTextPassword = password);
        }

        if (nonScriptable is not null)
        {
            apply.Set("NonScriptable.AllowPromptingForCredentials", () => nonScriptable.AllowPromptingForCredentials = plan.AllowPromptingForCredentials);
            apply.Set("NonScriptable.PromptForCredentials", () => nonScriptable.PromptForCredentials = plan.PromptForCredentials);
        }

        // 3. Display
        apply.Set("DesktopWidth", () => client.DesktopWidth = plan.DesktopWidth);
        apply.Set("DesktopHeight", () => client.DesktopHeight = plan.DesktopHeight);
        apply.Set("ColorDepth", () => client.ColorDepth = plan.ColorDepth);
        apply.Set("AdvancedSettings9.SmartSizing", () => advanced.SmartSizing = plan.SmartSizing);

        // 4. DPI (VT_UI4)
        if (extended is not null)
        {
            apply.SetExtended(extended, "DesktopScaleFactor", plan.DesktopScaleFactor);
            apply.SetExtended(extended, "DeviceScaleFactor", plan.DeviceScaleFactor);
        }

        // 5. Local resources and keyboard
        apply.Set("AdvancedSettings9.RedirectClipboard", () => advanced.RedirectClipboard = plan.RedirectClipboard);
        apply.Set("AdvancedSettings9.RedirectDrives", () => advanced.RedirectDrives = plan.RedirectDrives);
        if (nonScriptable is not null)
        {
            apply.Set("NonScriptable.RedirectDynamicDrives", () => nonScriptable.RedirectDynamicDrives = plan.RedirectDynamicDrives);
        }

        apply.Set("AdvancedSettings9.RedirectPrinters", () => advanced.RedirectPrinters = plan.RedirectPrinters);
        apply.Set("AdvancedSettings9.RedirectSmartCards", () => advanced.RedirectSmartCards = plan.RedirectSmartCards);
        apply.Set("AdvancedSettings9.RedirectPorts", () => advanced.RedirectPorts = plan.RedirectPorts);
        apply.Set("AdvancedSettings9.AudioCaptureRedirectionMode", () => advanced.AudioCaptureRedirectionMode = plan.AudioCaptureRedirection);
        var secured = apply.Get("SecuredSettings3", () => client.SecuredSettings3);
        if (secured is not null)
        {
            apply.Set("SecuredSettings3.AudioRedirectionMode", () => secured.AudioRedirectionMode = plan.AudioRedirectionMode);
            apply.Set("SecuredSettings3.KeyboardHookMode", () => secured.KeyboardHookMode = plan.KeyboardHookMode);
        }

        // 6. Performance
        apply.Set("AdvancedSettings9.NetworkConnectionType", () => advanced.NetworkConnectionType = plan.NetworkConnectionType);
        apply.Set("AdvancedSettings9.BandwidthDetection", () => advanced.BandwidthDetection = plan.BandwidthDetection);
        apply.Set("AdvancedSettings9.PerformanceFlags", () => advanced.PerformanceFlags = plan.PerformanceFlags);
        apply.Set("AdvancedSettings9.BitmapPersistence", () => advanced.BitmapPersistence = plan.BitmapPersistence);

        // 7. Security
        apply.Set("AdvancedSettings9.AuthenticationLevel", () => advanced.AuthenticationLevel = plan.AuthenticationLevel);
        apply.Set("AdvancedSettings9.EnableCredSspSupport", () => advanced.EnableCredSspSupport = plan.EnableCredSspSupport);
        apply.Set("AdvancedSettings9.ConnectToAdministerServer", () => advanced.ConnectToAdministerServer = plan.ConnectToAdministerServer);

        // 8. Gateway (only when one is used; otherwise the ActiveX defaults stay: no gateway)
        if (plan.Gateway is { } gateway)
        {
            ApplyGateway(apply, client, gateway);
        }

        // 9. Behavior
        apply.Set("AdvancedSettings9.EnableAutoReconnect", () => advanced.EnableAutoReconnect = plan.EnableAutoReconnect);
        apply.Set("AdvancedSettings9.MaxReconnectAttempts", () => advanced.MaxReconnectAttempts = plan.MaxReconnectAttempts);
        apply.Set("AdvancedSettings9.GrabFocusOnConnect", () => advanced.GrabFocusOnConnect = plan.GrabFocusOnConnect);
        apply.Set("AdvancedSettings9.HotKeyFocusReleaseLeft", () => advanced.HotKeyFocusReleaseLeft = plan.HotKeyFocusReleaseLeft);
        apply.Set("AdvancedSettings9.HotKeyFocusReleaseRight", () => advanced.HotKeyFocusReleaseRight = plan.HotKeyFocusReleaseRight);
        if (extended is not null)
        {
            apply.SetExtended(extended, "AllowAxToContainerEvents", plan.AllowAxToContainerEvents);
        }

        apply.Set("AdvancedSettings9.DisplayConnectionBar", () => advanced.DisplayConnectionBar = plan.DisplayConnectionBar);
        apply.Set("AdvancedSettings9.PinConnectionBar", () => advanced.PinConnectionBar = plan.PinConnectionBar);
        apply.Set("AdvancedSettings9.ConnectionBarShowMinimizeButton", () => advanced.ConnectionBarShowMinimizeButton = plan.ConnectionBarShowMinimizeButton);
        apply.Set("AdvancedSettings9.ConnectionBarShowRestoreButton", () => advanced.ConnectionBarShowRestoreButton = plan.ConnectionBarShowRestoreButton);
        apply.Set("AdvancedSettings9.ContainerHandledFullScreen", () => advanced.ContainerHandledFullScreen = plan.ContainerHandledFullScreen);
        apply.Set("FullScreenTitle", () => client.FullScreenTitle = plan.FullScreenTitle);

        // 10. Redirection warning dialog
        if (nonScriptable is not null)
        {
            apply.Set("NonScriptable.ShowRedirectionWarningDialog", () => nonScriptable.ShowRedirectionWarningDialog = plan.ShowRedirectionWarningDialog);
        }

        return apply.Succeeded;
    }

    private static void ApplyGateway(Applier apply, IMsRdpClient9 client, RdpGatewayPlan gateway)
    {
        var transport = apply.Get("TransportSettings4", () => client.TransportSettings4);
        if (transport is null)
        {
            return;
        }

        apply.Set("TransportSettings4.GatewayHostname", () => transport.GatewayHostname = gateway.Hostname);
        apply.Set("TransportSettings4.GatewayUsageMethod", () => transport.GatewayUsageMethod = gateway.UsageMethod);
        apply.Set("TransportSettings4.GatewayProfileUsageMethod", () => transport.GatewayProfileUsageMethod = gateway.ProfileUsageMethod);
        apply.Set("TransportSettings4.GatewayCredsSource", () => transport.GatewayCredsSource = gateway.CredsSource);
        apply.Set("TransportSettings4.GatewayCredSharing", () => transport.GatewayCredSharing = gateway.CredSharing);
        if (gateway.UserName is { } userName)
        {
            apply.Set("TransportSettings4.GatewayUsername", () => transport.GatewayUsername = userName);
        }

        if (gateway.Domain is { } domain)
        {
            apply.Set("TransportSettings4.GatewayDomain", () => transport.GatewayDomain = domain);
        }

        if (gateway.Password?.Take() is { } password)
        {
            apply.Set("TransportSettings4.GatewayPassword", () => transport.GatewayPassword = password);
        }
    }

    private sealed class Applier(ILogger logger)
    {
        public bool Succeeded { get; private set; } = true;

        public void Set(string member, Action set, bool required = false)
        {
            try
            {
                set();
            }
            catch (Exception ex) when (ComErrors.IsComFailure(ex))
            {
                Fail(member, ex, required);
            }
        }

        public T? Get<T>(string member, Func<T> get, bool required = false)
            where T : class
        {
            try
            {
                return get();
            }
            catch (Exception ex) when (ComErrors.IsComFailure(ex))
            {
                Fail(member, ex, required);
                return null;
            }
        }

        public void SetExtended(IMsRdpExtendedSettings extended, string name, object value) =>
            Set("ExtendedSettings." + name, () =>
            {
                var boxed = value;
                extended.set_Property(name, ref boxed);
            });

        private void Fail(string member, Exception exception, bool required)
        {
            if (required)
            {
                Succeeded = false;
                logger.LogError(
                    "Required RDP setting {Member} failed: {ExceptionType} HRESULT 0x{HResult:X8}",
                    member,
                    exception.GetType().Name,
                    exception.HResult);
            }
            else
            {
                logger.LogWarning(
                    "RDP setting {Member} not applied: {ExceptionType} HRESULT 0x{HResult:X8}",
                    member,
                    exception.GetType().Name,
                    exception.HResult);
            }
        }
    }
}
