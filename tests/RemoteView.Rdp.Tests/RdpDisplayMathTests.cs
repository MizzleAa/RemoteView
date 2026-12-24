using RemoteView.Core.Sessions;
using RemoteView.Rdp.ActiveX;

namespace RemoteView.Rdp.Tests;

public sealed class RdpDisplayMathTests
{
    [Theory]
    [InlineData(1920, 1080, 1920, 1080)]
    [InlineData(1921, 1081, 1920, 1081)] // width must be even, height may be odd (MS-RDPEDISP)
    [InlineData(201, 300, 200, 300)]
    [InlineData(150, 100, 200, 200)]
    [InlineData(0, 0, 200, 200)]
    [InlineData(9000, 8193, 8192, 8192)]
    public void NormalizeDesktopSize_ClampsAndMakesWidthEven(int width, int height, int expectedWidth, int expectedHeight) =>
        Assert.Equal((expectedWidth, expectedHeight), RdpDisplayMath.NormalizeDesktopSize(width, height));

    [Theory]
    [InlineData(100, 100u, 100u)]
    [InlineData(125, 125u, 100u)]
    [InlineData(139, 139u, 100u)]
    [InlineData(140, 140u, 140u)]
    [InlineData(150, 150u, 140u)]
    [InlineData(175, 175u, 140u)]
    [InlineData(180, 180u, 180u)]
    [InlineData(200, 200u, 180u)]
    [InlineData(-5, 100u, 100u)]
    [InlineData(50, 100u, 100u)]
    [InlineData(900, 500u, 180u)]
    public void ScaleFactors_DeviceScaleIsLargestPlateauNotAboveDesktopScale(int scale, uint desktop, uint device) =>
        Assert.Equal((desktop, device), RdpDisplayMath.ScaleFactors(scale));

    [Theory]
    [InlineData(1920, 1080, 100, 508u, 286u)]
    [InlineData(1920, 1080, 150, 339u, 191u)]
    [InlineData(3840, 2160, 200, 508u, 286u)]
    [InlineData(200, 200, 100, 53u, 53u)]
    public void PhysicalSizeMm_UsesScaledDpi(int width, int height, int scale, uint widthMm, uint heightMm) =>
        Assert.Equal((widthMm, heightMm), RdpDisplayMath.PhysicalSizeMm(width, height, scale));

    [Fact]
    public void PhysicalSizeMm_OutOfRange_IsZeroSoTheServerIgnoresIt()
    {
        Assert.Equal((0u, 0u), RdpDisplayMath.PhysicalSizeMm(20, 20, 100));
        Assert.Equal((0u, 0u), RdpDisplayMath.PhysicalSizeMm(50_000, 1080, 100));
    }

    [Fact]
    public void ToDisplayUpdate_CombinesSizeScaleAndPhysicalSize()
    {
        var update = RdpDisplayMath.ToDisplayUpdate(new SessionDisplay(1601, 901, 150));

        Assert.Equal(new RdpDisplayUpdate(1600, 901, 282, 159, 150, 140), update);
    }
}
