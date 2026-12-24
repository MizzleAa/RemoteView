using System.Globalization;
using RemoteView.App.Resources;

namespace RemoteView.App.ViewModels;

/// <summary>
/// How the screens write what Tailscale reports about a device (VP-02, VP-03): its OS and when it was last seen. These
/// texts are shown on screen only, never logged (docs/plans/VPN.md §5.6).
/// </summary>
internal static class TailscaleText
{
    /// <summary>"Windows", "Linux", "macOS", "iOS", "Android" for the OS values Tailscale uses (case ignored), the value itself for others, "OS 모름" when empty.</summary>
    public static string OsName(string? os)
    {
        var value = os?.Trim() ?? string.Empty;
        return value.ToUpperInvariant() switch
        {
            "" => Strings.Os_Unknown,
            "WINDOWS" => Strings.Os_Windows,
            "LINUX" => Strings.Os_Linux,
            "MACOS" or "DARWIN" => Strings.Os_MacOs,
            "IOS" => Strings.Os_Ios,
            "ANDROID" => Strings.Os_Android,
            _ => value,
        };
    }

    /// <summary>The OS runs on a phone or tablet (the device list shows a phone icon).</summary>
    public static bool IsMobile(string? os) => os?.Trim().ToUpperInvariant() is "IOS" or "ANDROID";

    /// <summary>
    /// When a device was last seen, in local time: "오늘 23:10", "어제 23:10", "12월 18일 23:10", or "2025-12-18" for another
    /// year (DESIGN-SYSTEM §2.7, §3.2 'Tailscale 기기 상세').
    /// </summary>
    public static string LastSeen(DateTimeOffset lastSeen, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = TimeZoneInfo.ConvertTime(lastSeen, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var format = local.Date == today ? Strings.LastSeen_Today
            : local.Date == today.AddDays(-1) ? Strings.LastSeen_Yesterday
            : local.Year == today.Year ? Strings.LastSeen_ThisYear
            : Strings.LastSeen_OtherYear;
        return string.Format(CultureInfo.CurrentCulture, format, local.DateTime);
    }
}
