using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using RemoteView.App.ViewModels.Modals;

namespace RemoteView.App.Views.Modals;

/// <summary>
/// 'Tailscale 기기' body. Code-behind only handles input and the keyboard focus: a double click on a device chooses it
/// (like Enter, the modal's primary button), and when the check answers after the modal opened the focus moves to what
/// appeared — the selected device of the list, or the first button of the problem — so it never stays on the ring that
/// went away. While the modal is not the active window only the logical focus moves (keyboard focus would activate it).
/// </summary>
public partial class TailscaleDevicesView
{
    private TailscaleDevicesViewModel? _viewModel;

    public TailscaleDevicesView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = e.NewValue as TailscaleDevicesViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TailscaleDevicesViewModel.ShowsList) or nameof(TailscaleDevicesViewModel.ShowsProblem)
            && _viewModel is { IsLoading: false })
        {
            // After the list or the problem is laid out.
            Dispatcher.BeginInvoke(DispatcherPriority.Input, FocusContent);
        }
    }

    private void FocusContent()
    {
        if (_viewModel is null || Window.GetWindow(this) is not { } window)
        {
            return;
        }

        UIElement? target = _viewModel.ShowsList
            ? DeviceList.ItemContainerGenerator.ContainerFromItem(DeviceList.SelectedItem) as ListBoxItem ?? (UIElement)DeviceList
            : ProblemButtons.Children.OfType<UIElement>().FirstOrDefault(button => button.IsVisible && button.IsEnabled);
        if (target is null)
        {
            return;
        }

        if (window.IsActive)
        {
            target.Focus();
        }
        else
        {
            FocusManager.SetFocusedElement(window, target);
        }
    }

    /// <summary>A double click on a device chooses it ([선택]).</summary>
    private void OnDeviceDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel?.PrimaryCommand is { } choose && choose.CanExecute(null))
        {
            e.Handled = true;
            choose.Execute(null);
        }
    }
}
