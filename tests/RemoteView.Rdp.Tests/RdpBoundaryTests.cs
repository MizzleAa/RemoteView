using RemoteView.Core.Model;
using RemoteView.Core.Sessions;
using RemoteView.Rdp.Settings;

namespace RemoteView.Rdp.Tests;

/// <summary>
/// Boundary values of the remote display limits (MS-RDPEDISP 2.2.2.2.1: width and height 200..8192 with an even width,
/// physical size 10..10000 mm, desktop scale 100..500 %) and of a fixed size stored outside them (SS-06, RD-D01, RD-D04).
/// </summary>
public sealed class RdpBoundaryTests
{
    [Theory]
    [InlineData(199, 199, 200, 200)]
    [InlineData(200, 200, 200, 200)]
    [InlineData(201, 201, 200, 201)]
    [InlineData(8191, 8191, 8190, 8191)]
    [InlineData(8192, 8192, 8192, 8192)]
    [InlineData(8193, 8193, 8192, 8192)]
    [InlineData(-1, -1, 200, 200)]
    [InlineData(int.MaxValue, int.MaxValue, 8192, 8192)]
    [InlineData(int.MinValue, int.MinValue, 200, 200)]
    public void NormalizeDesktopSize_AtTheProtocolLimits(int width, int height, int expectedWidth, int expectedHeight) =>
        Assert.Equal((expectedWidth, expectedHeight), RdpDisplayMath.NormalizeDesktopSize(width, height));

    [Theory]
    [InlineData(int.MinValue, 100)]
    [InlineData(0, 100)]
    [InlineData(1, 100)]
    [InlineData(99, 100)]
    [InlineData(100, 100)]
    [InlineData(101, 101)]
    [InlineData(499, 499)]
    [InlineData(500, 500)]
    [InlineData(501, 500)]
    [InlineData(int.MaxValue, 500)]
    public void NormalizeScale_StaysWithinOneHundredToFiveHundred(int scale, int expected) =>
        Assert.Equal(expected, RdpDisplayMath.NormalizeScale(scale));

    [Theory]
    [InlineData(35, 0u)] // 9.26 mm: below 10 mm, the server would ignore it
    [InlineData(36, 10u)] // 9.525 mm rounds to 10 mm
    [InlineData(37797, 10000u)] // 10000.46 mm
    [InlineData(37798, 0u)] // 10000.72 mm rounds to 10001 mm: above the limit
    public void PhysicalSizeMm_AtTheTenAndTenThousandMillimeterLimits(int width, uint expectedWidthMm)
    {
        var (widthMm, heightMm) = RdpDisplayMath.PhysicalSizeMm(width, 1080, 100);

        Assert.Equal(expectedWidthMm, widthMm);
        Assert.Equal(expectedWidthMm == 0 ? 0u : 286u, heightMm); // Both sides are dropped together.
    }

    [Theory]
    [InlineData(100, 100)]
    [InlineData(200, 500)]
    [InlineData(500, 200)]
    public void ToDisplayUpdate_SmallestPaneAtAnyScale_HasAValidPhysicalSize(int scale, int height)
    {
        var update = RdpDisplayMath.ToDisplayUpdate(new SessionDisplay(1, height, scale));

        Assert.Equal(200u, update.DesktopWidth);
        Assert.InRange(update.PhysicalWidthMm, 10u, 10_000u);
        Assert.InRange(update.PhysicalHeightMm, 10u, 10_000u);
    }

    [Theory]
    [InlineData(9000, 150, 8192, 200)]
    [InlineData(1023, 767, 1022, 767)]
    [InlineData(0, 0, 200, 200)]
    public void Map_FixedSizeOutsideTheProtocolLimits_IsClampedBeforeConnecting(int width, int height, int expectedWidth, int expectedHeight)
    {
        // A hand-edited or imported file can hold sizes the editor would reject (ConnectionValidator: 200..8192).
        var connection = TestConnections.Default() with
        {
            Display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = width, Height = height },
        };

        var plan = RdpSettingsMapper.Map(connection, new SessionDisplay(1600, 900, 100), new FakeCredentialProtector());

        Assert.Equal((expectedWidth, expectedHeight), (plan.DesktopWidth, plan.DesktopHeight));
        Assert.Equal(RdpResizeBehavior.None, plan.ResizeBehavior);
    }
}
