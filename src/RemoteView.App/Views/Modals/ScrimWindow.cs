using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using RemoteView.App.Interop;

namespace RemoteView.App.Views.Modals;

/// <summary>
/// The dim layer under a modal (DESIGN-SYSTEM §3.1, §6): a separate transparent top-level window exactly over the main
/// window's visible frame, so it also covers session HWNDs (a WPF overlay could not). It never takes focus or input
/// focus away from the modal. It is owned by the main window at the Win32 level only, so WPF-UI's theme updates (which
/// walk WPF-owned windows) leave this layered window alone.
/// </summary>
internal sealed class ScrimWindow : Window
{
    private readonly Window _target;
    private readonly Border _fill;

    public ScrimWindow(Window target)
    {
        ArgumentNullException.ThrowIfNull(target);
        _target = target;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Title = string.Empty;
        AutomationProperties.SetAutomationId(this, "Scrim");

        _fill = new Border { Opacity = 0, IsHitTestVisible = true };
        _fill.SetResourceReference(Border.BackgroundProperty, "RV.Color.Scrim");
        var rounded = target.WindowState != WindowState.Maximized && Environment.OSVersion.Version.Build >= 22000;
        _fill.CornerRadius = rounded ? (CornerRadius)FindResource("RV.Radius.Card") : default;
        Content = _fill;

        new WindowInteropHelper(this).Owner = new WindowInteropHelper(target).Handle;
        SourceInitialized += OnSourceInitialized;
    }

    /// <summary>Shows the layer over the target window and fades it in.</summary>
    public void ShowOverTarget()
    {
        Show();
        Animate(1, "RV.Motion.Normal");
    }

    /// <summary>Fades the layer out, then closes it.</summary>
    public Task CloseAnimatedAsync()
    {
        var completion = new TaskCompletionSource();
        var duration = (Duration)FindResource("RV.Motion.Fast");
        if (duration.TimeSpan <= TimeSpan.Zero)
        {
            Close();
            return Task.CompletedTask;
        }

        var animation = new DoubleAnimation(0, duration);
        animation.Completed += (_, _) =>
        {
            Close();
            completion.TrySetResult();
        };
        _fill.BeginAnimation(OpacityProperty, animation);
        return completion.Task;
    }

    private void Animate(double to, string durationKey)
    {
        var duration = (Duration)FindResource(durationKey);
        if (duration.TimeSpan <= TimeSpan.Zero)
        {
            _fill.Opacity = to;
            return;
        }

        _fill.BeginAnimation(OpacityProperty, new DoubleAnimation(to, duration) { EasingFunction = (IEasingFunction)FindResource("RV.Motion.Ease") });
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        var style = NativeMethods.GetWindowLongPtr(handle, NativeMethods.GwlExStyle).ToInt64();
        NativeMethods.SetWindowLongPtr(
            handle,
            NativeMethods.GwlExStyle,
            new IntPtr(style | NativeMethods.WsExNoActivate | NativeMethods.WsExToolWindow));

        var targetHandle = new WindowInteropHelper(_target).Handle;
        if (NativeMethods.TryGetVisibleBounds(targetHandle, out var bounds))
        {
            NativeMethods.SetWindowPos(
                handle,
                IntPtr.Zero,
                bounds.Left,
                bounds.Top,
                bounds.Width,
                bounds.Height,
                NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate | NativeMethods.SwpNoOwnerZOrder);
        }
    }
}
