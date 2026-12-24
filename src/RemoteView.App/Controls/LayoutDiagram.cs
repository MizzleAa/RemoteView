using System.Windows;
using System.Windows.Media;
using RemoteView.App.Sessions;

namespace RemoteView.App.Controls;

/// <summary>
/// A small picture of a layout preset (layout modal tiles): filled rounded panes with a gap, like the Windows 11 snap
/// layouts. The tab preset shows two tab marks above a single pane. Drawn directly (no child elements), pixel-snapped.
/// </summary>
public sealed class LayoutDiagram : FrameworkElement
{
    public static readonly DependencyProperty PresetProperty = DependencyProperty.Register(
        nameof(Preset),
        typeof(LayoutPreset),
        typeof(LayoutDiagram),
        new FrameworkPropertyMetadata(LayoutPreset.Tabs, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill),
        typeof(Brush),
        typeof(LayoutDiagram),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(
        nameof(Gap),
        typeof(double),
        typeof(LayoutDiagram),
        new FrameworkPropertyMetadata(2d, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double Radius = 2;

    public LayoutPreset Preset
    {
        get => (LayoutPreset)GetValue(PresetProperty);
        set => SetValue(PresetProperty, value);
    }

    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public double Gap
    {
        get => (double)GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    /// <summary>The pane rectangles of <paramref name="preset"/> inside a <paramref name="width"/> × <paramref name="height"/> box.</summary>
    public static IReadOnlyList<Rect> Panes(LayoutPreset preset, double width, double height, double gap)
    {
        var halfWidth = (width - gap) / 2;
        var halfHeight = (height - gap) / 2;
        var right = halfWidth + gap;
        var bottom = halfHeight + gap;
        return preset switch
        {
            LayoutPreset.Columns2 => [new(0, 0, halfWidth, height), new(right, 0, halfWidth, height)],
            LayoutPreset.Rows2 => [new(0, 0, width, halfHeight), new(0, bottom, width, halfHeight)],
            LayoutPreset.OnePlusTwo =>
            [
                new(0, 0, halfWidth, height),
                new(right, 0, halfWidth, halfHeight),
                new(right, bottom, halfWidth, halfHeight),
            ],
            LayoutPreset.Grid2x2 =>
            [
                new(0, 0, halfWidth, halfHeight),
                new(right, 0, halfWidth, halfHeight),
                new(0, bottom, halfWidth, halfHeight),
                new(right, bottom, halfWidth, halfHeight),
            ],
            _ => TabPanes(width, height, gap),
        };
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        if (Fill is not { } fill || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        foreach (var pane in Panes(Preset, ActualWidth, ActualHeight, Gap))
        {
            drawingContext.DrawRoundedRectangle(fill, null, Snap(pane, dpi), Radius, Radius);
        }
    }

    /// <summary>Two short tab marks on top, then one pane.</summary>
    private static Rect[] TabPanes(double width, double height, double gap)
    {
        var tabHeight = Math.Max(2, Math.Round(height / 7));
        var tabWidth = Math.Round(width / 4);
        var top = tabHeight + gap;
        return
        [
            new(0, 0, tabWidth, tabHeight),
            new(tabWidth + gap, 0, tabWidth, tabHeight),
            new(0, top, width, height - top),
        ];
    }

    private static Rect Snap(Rect rect, DpiScale dpi)
    {
        static double Round(double value, double scale) => Math.Round(value * scale) / scale;
        var left = Round(rect.Left, dpi.DpiScaleX);
        var top = Round(rect.Top, dpi.DpiScaleY);
        return new Rect(left, top, Math.Max(0, Round(rect.Right, dpi.DpiScaleX) - left), Math.Max(0, Round(rect.Bottom, dpi.DpiScaleY) - top));
    }
}
