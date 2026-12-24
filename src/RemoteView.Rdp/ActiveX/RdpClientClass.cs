namespace RemoteView.Rdp.ActiveX;

/// <summary>A creatable RDP ActiveX class (CoClass) and its CLSID.</summary>
internal sealed record RdpClientClass(string Name, string Clsid)
{
    /// <summary>
    /// Creation order (docs/rdp/RDP-HOSTING-GUIDE.md §1.2): newest first, NotSafeForScripting classes only (the
    /// scripting-safe classes restrict the password and redirection settings). Every class here implements
    /// IMsRdpClient9, the interface this project uses. CLSIDs are from docs/rdp/mstscax-api.md.
    /// </summary>
    /// <remarks>
    /// On Windows 11 (mstscax 10.0.26100.10248, 2026-12-18) MsRdpClient12NotSafeForScripting is registered but fails
    /// with CLASS_E_CLASSNOTAVAILABLE, so the control is created from MsRdpClient11NotSafeForScripting.
    /// </remarks>
    public static IReadOnlyList<RdpClientClass> DefaultOrder { get; } =
    [
        new("MsRdpClient12NotSafeForScripting", "{3F859AA3-C2D4-4FAA-B0E4-FD0C9C4E5E3A}"),
        new("MsRdpClient11NotSafeForScripting", "{1DF7C823-B2D4-4B54-975A-F2AC5D7CF8B8}"),
        new("MsRdpClient10NotSafeForScripting", "{A0C63C30-F08D-4AB4-907C-34905D770C7D}"),
        new("MsRdpClient9NotSafeForScripting", "{8B918B82-7985-4C24-89DF-C33AD2BBFBCD}"),
    ];
}
