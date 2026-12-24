using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using RemoteView.App.ViewModels.Modals;

namespace RemoteView.App.Views.Modals;

public partial class QuickConnectView
{
    private QuickConnectViewModel? _viewModel;

    public QuickConnectView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.TailscaleDevicePicked -= OnTailscaleDevicePicked;
        }

        _viewModel = e.NewValue as QuickConnectViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.TailscaleDevicePicked += OnTailscaleDevicePicked;
        }
    }

    // Focus handling: when the user asks for the optional user name field, move the caret there (not when the field only
    // comes back because the address stopped being a device link).
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(QuickConnectViewModel.IsUserNameVisible) && _viewModel is { IsUserNameVisible: true })
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => UserNameBox.Focus());
        }
    }

    /// <summary>
    /// Focus handling (review fix m2): [클립보드의 링크 사용] goes away once the link is the address, so the keyboard focus
    /// moves to the address — caret at its end, Enter connects — instead of staying on a button that is gone. Runs after
    /// the command (the click comes first).
    /// </summary>
    private void OnUseClipboardLinkClick(object sender, RoutedEventArgs e) => FocusAddressEnd();

    /// <summary>
    /// Focus handling (VP-02): a picked Tailscale device filled the address, so the focus goes to it — caret at its end,
    /// Enter connects — once the device modal is gone.
    /// </summary>
    private void OnTailscaleDevicePicked(object? sender, EventArgs e) => FocusAddressEnd();

    private void FocusAddressEnd() =>
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            AddressBox.Focus();
            AddressBox.CaretIndex = AddressBox.Text.Length;
        });
}
