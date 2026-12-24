using System.Drawing;
using System.Globalization;
using FlaUI.Core.AutomationElements;
using RemoteView.Core.Model;

namespace RemoteView.UiTests;

/// <summary>
/// ROADMAP M0 V1 (review risk U7): the RDP window is a GDI-drawn WinForms child (WindowsFormsHost → RdpHostPanel →
/// ActiveX) and must be drawn opaque on the main window. A Mica backdrop extends the DWM frame over the whole client
/// area, where GDI pixels (alpha 0) can let the backdrop show through. With REMOTEVIEW_TEST_HOST_PROBE=1 a quick
/// connection stays Idle (it never connects) and shows its host panel (solid black) instead of the connecting screen;
/// the captured host area must be that black in both themes. Also checks the host's accessible name (U1). The session is
/// then detached into its own window (LY-07), whose host must be just as opaque (the detached window has no Mica either).
/// Measurements go to artifacts/logs/host-probe-&lt;theme&gt;.txt, the windows to
/// artifacts/screenshots/host-probe-&lt;theme&gt;.png and host-probe-floating-&lt;theme&gt;.png.
/// </summary>
[Trait("Category", "UI")]
public sealed class HostRenderingTests
{
    /// <summary>Largest channel value accepted as the panel's black (RdpHostPanel.BackColor) after capture.</summary>
    private const int BlackTolerance = 12;

    private static readonly Dictionary<string, string> Probe = new(StringComparer.Ordinal) { ["REMOTEVIEW_TEST_HOST_PROBE"] = "1" };

    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void IdleHostPanel_IsDrawnOpaqueOverTheWindowBackdrop(ThemeMode theme)
    {
        var name = theme == ThemeMode.Dark ? "dark" : "light";
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, theme);
            using var app = AppSession.Launch(data, Probe);
            app.QuickConnect();

            // U1: the host control carries the localized accessible name of its tab ("원격 화면: {title}").
            var host = app.WaitForName("원격 화면: " + AppSession.SmokeHost);
            app.Capture($"host-probe-{name}"); // In front, pointer parked on the title bar, animations settled.
            var bounds = host.BoundingRectangle;
            Assert.True(bounds.Width > 100 && bounds.Height > 100, $"Unexpected host bounds {bounds}.");

            var area = Rectangle.Inflate(bounds, -8, -8);
            var hostColor = Sample(app, app.Main, area);
            // For comparison: the window backdrop in the empty middle of the sidebar (no buttons, no text).
            var window = app.MainWindowElement().BoundingRectangle;
            var sidebar = new Rectangle(window.Left + 8, window.Top + (window.Height / 2), 32, 40);
            var backdrop = Sample(app, app.Main, sidebar);

            // LY-07: a detached window holds the session too and must be just as solid (it has no Mica either).
            var floating = DetachedWindowTests.Detach(app);
            var floatingHost = AppSession.WaitForName(floating, "원격 화면: " + AppSession.SmokeHost);
            app.CaptureWindow(floating, $"host-probe-floating-{name}");
            var floatingArea = Rectangle.Inflate(floatingHost.BoundingRectangle, -8, -8);
            var floatingColor = Sample(app, floating, floatingArea);
            var report = string.Join(
                Environment.NewLine,
                $"theme: {name}",
                $"host area (physical px): {area}",
                $"host: {hostColor}",
                $"window backdrop (sidebar): {backdrop}",
                $"verdict: {(hostColor.Max <= BlackTolerance ? "opaque (the panel's black)" : "NOT opaque (the backdrop shows through)")}",
                $"detached window host area (physical px): {floatingArea}",
                $"detached window host: {floatingColor}",
                $"detached window verdict: {(floatingColor.Max <= BlackTolerance ? "opaque (the panel's black)" : "NOT opaque (the backdrop shows through)")}");
            var logs = Path.Combine(AppSession.RepoRoot, "artifacts", "logs");
            Directory.CreateDirectory(logs);
            File.WriteAllText(Path.Combine(logs, $"host-probe-{name}.txt"), report);

            Assert.True(hostColor.Max <= BlackTolerance, "The RDP host area is not drawn opaque over the window backdrop:" + Environment.NewLine + report);
            Assert.True(floatingArea.Width > 100 && floatingArea.Height > 100, $"Unexpected detached host bounds {floatingArea}.");
            Assert.True(floatingColor.Max <= BlackTolerance, "The RDP host area of the detached window is not drawn opaque:" + Environment.NewLine + report);

            // The detached window is sized "pane + its chrome": the remote desktop keeps its resolution.
            Assert.Equal(bounds.Size, floatingHost.BoundingRectangle.Size);

            // The probe never connects: nothing reached a computer.
            Assert.Equal(0, app.CountInLog("connecting to"));
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    /// <summary>Per-channel minimum, maximum and mean over a grid of samples (the screen as composed by DWM).</summary>
    private static ColorStats Sample(AppSession app, Window window, Rectangle area)
    {
        using var bitmap = app.ReadScreen(window, area);
        var (count, sumR, sumG, sumB) = (0, 0L, 0L, 0L);
        var (min, max) = (255, 0);
        var stepX = Math.Max(1, bitmap.Width / 32);
        var stepY = Math.Max(1, bitmap.Height / 32);
        for (var x = 0; x < bitmap.Width; x += stepX)
        {
            for (var y = 0; y < bitmap.Height; y += stepY)
            {
                var pixel = bitmap.GetPixel(x, y);
                (sumR, sumG, sumB) = (sumR + pixel.R, sumG + pixel.G, sumB + pixel.B);
                min = Math.Min(min, Math.Min(pixel.R, Math.Min(pixel.G, pixel.B)));
                max = Math.Max(max, Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)));
                count++;
            }
        }

        return new ColorStats(count, (int)(sumR / count), (int)(sumG / count), (int)(sumB / count), min, max);
    }

    private readonly record struct ColorStats(int Samples, int MeanR, int MeanG, int MeanB, int Min, int Max)
    {
        public override string ToString() =>
            string.Create(CultureInfo.InvariantCulture, $"mean RGB({MeanR}, {MeanG}, {MeanB}), channel min {Min}, max {Max}, {Samples} samples");
    }
}
