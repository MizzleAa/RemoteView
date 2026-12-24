using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using RemoteView.App.ViewModels.Modals;

namespace RemoteView.App.Views.Modals;

/// <summary>
/// Import modal body. Code-behind only moves the keyboard focus to the step's first element: once when the body is loaded
/// (the modal may open at any step — the file is read before it shows) and whenever the step changes (the modal window
/// focuses its first element only when it opens): the first source card, the master password box, the chosen destination
/// of the preview, the footer's buttons when done or failed — and, while the modal is busy, the busy title (or the
/// "checking" caption) rather than [취소], so a habitual Enter does not cancel (Esc still does). Enter and Esc keep working
/// while the body changes under the focus. While the modal is not the active window (a message over it, another app in
/// front) only the logical focus moves — keyboard focus would activate it — and the step is focused once the modal is
/// active again (review fix of the M4 re-review: the focus never stays on an element of the previous step).
/// </summary>
public partial class ImportView
{
    /// <summary>The step changed while the modal was not active: focus it on the next activation.</summary>
    private ModalWindow? _waitingForActivation;

    public ImportView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is ImportViewModel previous)
        {
            previous.PropertyChanged -= OnViewModelPropertyChanged;
        }

        if (e.NewValue is ImportViewModel current)
        {
            current.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    /// <summary>The step may have changed before this body existed (review fix m1): focus its first element once.</summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (DataContext is ImportViewModel viewModel)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => FocusStep(viewModel.Step));
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => StopWaitingForActivation();

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ImportViewModel.Step) || sender is not ImportViewModel viewModel)
        {
            return;
        }

        // After the new body and the footer buttons are laid out.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => FocusStep(viewModel.Step));
    }

    private void FocusStep(ImportStep step)
    {
        if (Window.GetWindow(this) is not ModalWindow window)
        {
            return;
        }

        var target = Target(step, window);
        if (!window.IsActive)
        {
            // Keyboard focus would activate the modal over whatever is in front: move the logical focus only (off the
            // element of the previous step), and focus the step for real once the modal is active again.
            if (target is not null)
            {
                FocusManager.SetFocusedElement(window, target);
            }

            WaitForActivation(window);
            return;
        }

        target?.Focus();
    }

    /// <summary>The element that gets the focus at <paramref name="step"/>, or null.</summary>
    private UIElement? Target(ImportStep step, ModalWindow window) => step switch
    {
        // Back from a failed file whose new dialog was cancelled: the footer button that had the focus went away.
        ImportStep.Source => MremoteNgChoice,
        ImportStep.Password => MasterPasswordBox,
        ImportStep.Unlocking => CheckingText,
        ImportStep.Reading or ImportStep.Decrypting or ImportStep.Importing => BusyTitle,
        ImportStep.Preview => NewFolderOption.IsChecked == true ? NewFolderOption : TopLevelOption,
        ImportStep.Done or ImportStep.Failed => window.FooterFocusTarget,
        _ => null,
    };

    private void WaitForActivation(ModalWindow window)
    {
        if (ReferenceEquals(_waitingForActivation, window))
        {
            return;
        }

        StopWaitingForActivation();
        _waitingForActivation = window;
        window.Activated += OnWindowActivated;
    }

    private void StopWaitingForActivation()
    {
        if (_waitingForActivation is { } window)
        {
            window.Activated -= OnWindowActivated;
            _waitingForActivation = null;
        }
    }

    /// <summary>The modal is active again: the current step gets the keyboard focus (once Windows restored its own).</summary>
    private void OnWindowActivated(object? sender, EventArgs e)
    {
        StopWaitingForActivation();
        if (DataContext is ImportViewModel viewModel)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => FocusStep(viewModel.Step));
        }
    }
}
