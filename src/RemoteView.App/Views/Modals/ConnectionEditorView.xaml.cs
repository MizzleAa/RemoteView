using System.Windows;
using System.Windows.Threading;
using RemoteView.App.ViewModels.Modals.Editor;

namespace RemoteView.App.Views.Modals;

public partial class ConnectionEditorView
{
    private ConnectionEditorViewModel? _viewModel;

    public ConnectionEditorView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.TailscaleDevicePicked -= OnTailscaleDevicePicked;
        }

        _viewModel = e.NewValue as ConnectionEditorViewModel;
        if (_viewModel is not null)
        {
            _viewModel.TailscaleDevicePicked += OnTailscaleDevicePicked;
        }
    }

    /// <summary>
    /// Focus handling (review fix m2): [클립보드의 링크 사용] goes away once the link is in the field, so the keyboard
    /// focus moves to the device link — caret at its end — instead of staying on a button that is gone. Runs after the
    /// command (the click comes first).
    /// </summary>
    private void OnUseClipboardLinkClick(object sender, RoutedEventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            DeviceUrlBox.Focus();
            DeviceUrlBox.CaretIndex = DeviceUrlBox.Text.Length;
        });

    /// <summary>
    /// Focus handling (VP-02, DESIGN-SYSTEM §3.2 '편집기·빠른 연결의 [Tailscale 기기]'): a picked device filled the host, so the
    /// keyboard focus goes to the host field — caret at its end — once the device modal is gone.
    /// </summary>
    private void OnTailscaleDevicePicked(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            HostBox.Focus();
            HostBox.CaretIndex = HostBox.Text.Length;
        });
}
