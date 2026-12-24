using RemoteView.Core.Sessions;
using RemoteView.Rdp.ActiveX;

namespace RemoteView.Rdp;

/// <summary>
/// Remote display values (pure). Limits come from MS-RDPEDISP 2.2.2.2.1 DISPLAYCONTROL_MONITOR_LAYOUT: width 200..8192
/// and even, height 200..8192, physical size 10..10000 mm (otherwise ignored), desktop scale 100..500 %, device scale
/// 100 / 140 / 180 % (otherwise the desktop scale is ignored too).
/// </summary>
internal static class RdpDisplayMath
{
    public const int MinDesktopSize = 200;
    public const int MaxDesktopSize = 8192;
    public const int MinDesktopScale = 100;
    public const int MaxDesktopScale = 500;

    private const int MinPhysicalMm = 10;
    private const int MaxPhysicalMm = 10_000;

    /// <summary>Clamps to 200..8192 and makes the width even.</summary>
    public static (int Width, int Height) NormalizeDesktopSize(int width, int height)
    {
        var w = Math.Clamp(width, MinDesktopSize, MaxDesktopSize) & ~1;
        var h = Math.Clamp(height, MinDesktopSize, MaxDesktopSize);
        return (w, h);
    }

    /// <summary>Scale in percent (100 = 96 dpi): unknown (&lt;= 0) becomes 100, others are clamped to 100..500.</summary>
    public static int NormalizeScale(int scalePercent) =>
        scalePercent <= 0 ? MinDesktopScale : Math.Clamp(scalePercent, MinDesktopScale, MaxDesktopScale);

    /// <summary>
    /// DesktopScaleFactor is the monitor scale. DeviceScaleFactor (used by modern apps only) is the largest of
    /// 100 / 140 / 180 that does not exceed it: 125 → 100, 150 and 175 → 140, 200 and above → 180.
    /// </summary>
    public static (uint DesktopScaleFactor, uint DeviceScaleFactor) ScaleFactors(int scalePercent)
    {
        var desktop = NormalizeScale(scalePercent);
        var device = desktop >= 180 ? 180 : desktop >= 140 ? 140 : 100;
        return ((uint)desktop, (uint)device);
    }

    /// <summary>
    /// Physical size in millimeters of <paramref name="width"/> x <paramref name="height"/> pixels at
    /// 96 dpi x scale / 100. Returns (0, 0) when either side is outside 10..10000 mm (the server ignores such values).
    /// </summary>
    public static (uint WidthMm, uint HeightMm) PhysicalSizeMm(int width, int height, int scalePercent)
    {
        // mm = pixels / dpi * 25.4 with dpi = 96 * scale / 100, kept as whole numbers until the division.
        var divisor = 96.0 * NormalizeScale(scalePercent);
        var widthMm = (int)Math.Round(width * 2540.0 / divisor, MidpointRounding.AwayFromZero);
        var heightMm = (int)Math.Round(height * 2540.0 / divisor, MidpointRounding.AwayFromZero);
        return IsPhysicalSizeValid(widthMm) && IsPhysicalSizeValid(heightMm) ? ((uint)widthMm, (uint)heightMm) : (0, 0);
    }

    /// <summary>The UpdateSessionDisplaySettings arguments for a pane of the given size.</summary>
    public static RdpDisplayUpdate ToDisplayUpdate(SessionDisplay display)
    {
        var (width, height) = NormalizeDesktopSize(display.Width, display.Height);
        var (widthMm, heightMm) = PhysicalSizeMm(width, height, display.ScalePercent);
        var (desktopScale, deviceScale) = ScaleFactors(display.ScalePercent);
        return new RdpDisplayUpdate((uint)width, (uint)height, widthMm, heightMm, desktopScale, deviceScale);
    }

    private static bool IsPhysicalSizeValid(int millimeters) => millimeters is >= MinPhysicalMm and <= MaxPhysicalMm;
}
