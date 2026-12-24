using RemoteView.App.ViewModels.Modals;

namespace RemoteView.App.Services;

/// <summary>
/// The window a modal belongs to (LY-07, ARCHITECTURE §6.1): the modal is centered on it and only that window is dimmed.
/// View models name a detached window by its id (they never see window types); the default is the main window.
/// </summary>
public readonly record struct DialogOwner(Guid? WindowId)
{
    /// <summary>The main window (sidebar commands, app-wide messages).</summary>
    public static DialogOwner Main => default;

    /// <summary>A detached session window (its ⋯ button, its shortcuts, the status screen of a session it shows).</summary>
    public static DialogOwner ForWindow(Guid windowId) => new(windowId);
}

/// <summary>
/// Opens modal windows (ADR-0005: every control UI is a modal). The outermost modal dims its owner window (the main
/// window or a detached one, <see cref="DialogOwner"/>) with a separate scrim window (never a WPF overlay: it has to
/// cover session HWNDs too). Modals opened from a modal stack on top of it. After the last modal closes, focus goes back
/// through <see cref="IFocusRestorer"/>.
/// </summary>
public interface IDialogService
{
    /// <summary>True while any modal is open.</summary>
    bool IsModalOpen { get; }

    /// <summary>Raised after the last open modal has closed and focus was restored.</summary>
    event EventHandler? ModalsClosed;

    /// <summary>
    /// Shows <paramref name="viewModel"/> over <paramref name="owner"/> (the main window by default) and returns true when
    /// it closed through its primary action.
    /// </summary>
    Task<bool> ShowModalAsync(ModalViewModel viewModel, DialogOwner owner = default);

    /// <summary>
    /// Creates <typeparamref name="TViewModel"/> through dependency injection, lets <paramref name="initialize"/> set it
    /// up, shows it over <paramref name="owner"/> and returns true when it closed through its primary action.
    /// </summary>
    Task<bool> ShowModalAsync<TViewModel>(Action<TViewModel>? initialize = null, DialogOwner owner = default)
        where TViewModel : ModalViewModel;

    /// <summary>Asks a yes/no question. <paramref name="isDanger"/> styles the confirm button as a destructive action.</summary>
    Task<bool> ShowConfirmAsync(string title, string message, string confirmText, bool isDanger = false);

    /// <summary>Shows an error. <paramref name="detail"/> is secondary text (for example an exception message).</summary>
    Task ShowErrorAsync(string title, string message, string? detail = null);

    /// <summary>Shows an informational message.</summary>
    Task ShowInfoAsync(string title, string message);
}
