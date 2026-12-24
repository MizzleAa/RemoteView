using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RemoteView.App.Services;
using RemoteView.App.ViewModels.Modals;
using RemoteView.App.Views.Sessions;

namespace RemoteView.App.Views.Modals;

/// <summary>
/// <see cref="IDialogService"/> with <see cref="ModalWindow"/> and <see cref="ScrimWindow"/>. The outermost modal is
/// owned by the window its <see cref="DialogOwner"/> names — the main window, or a detached session window (LY-07) — and
/// dims only that window; nested modals are owned by the modal below them. After the last modal the
/// <see cref="IFocusRestorer"/> gives the focus back to the active session (resolved when needed: the session
/// workspace it uses depends on this service). UI thread only.
/// </summary>
public sealed class DialogService(IServiceProvider services, ILogger<DialogService> logger) : IDialogService
{
    private readonly Stack<ModalWindow> _open = new();

    public event EventHandler? ModalsClosed;

    public bool IsModalOpen => _open.Count > 0;

    public Task<bool> ShowModalAsync<TViewModel>(Action<TViewModel>? initialize = null, DialogOwner owner = default)
        where TViewModel : ModalViewModel
    {
        var viewModel = services.GetRequiredService<TViewModel>();
        initialize?.Invoke(viewModel);
        return ShowModalAsync(viewModel, owner);
    }

    public async Task<bool> ShowModalAsync(ModalViewModel viewModel, DialogOwner owner = default)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        var target = OwnerWindow(owner);
        var ownerWindow = _open.Count > 0 ? _open.Peek() : target;
        var outermost = _open.Count == 0;

        // Dim whatever is below: the owner window for the first modal, the modal underneath for a nested one.
        ScrimWindow? scrim = null;
        if (ownerWindow is { IsVisible: true } && ownerWindow.WindowState != WindowState.Minimized)
        {
            scrim = new ScrimWindow(ownerWindow);
            scrim.ShowOverTarget();
        }

        var window = new ModalWindow(viewModel, this);
        if (ownerWindow is { IsVisible: true })
        {
            window.Owner = ownerWindow;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        logger.LogDebug("Modal opened: {Modal} (owner {Owner})", viewModel.AutomationId, owner.WindowId?.ToString() ?? "main window");
        _open.Push(window);
        try
        {
            window.ShowDialog();
        }
        finally
        {
            _open.Pop();
            logger.LogDebug("Modal closed: {Modal} (result {Result})", viewModel.AutomationId, viewModel.Result);
            if (scrim is not null)
            {
                // Also when the modal failed to show: never leave a window dimmed.
                await scrim.CloseAnimatedAsync();
            }
        }

        if (outermost && _open.Count == 0)
        {
            services.GetService<IFocusRestorer>()?.RestoreFocus();
            ModalsClosed?.Invoke(this, EventArgs.Empty);
        }

        return viewModel.Result;
    }

    public Task<bool> ShowConfirmAsync(string title, string message, string confirmText, bool isDanger = false) =>
        ShowModalAsync(MessageViewModel.Confirm(title, message, confirmText, isDanger));

    public Task ShowErrorAsync(string title, string message, string? detail = null) =>
        ShowModalAsync(MessageViewModel.Error(title, message, detail));

    public Task ShowInfoAsync(string title, string message) =>
        ShowModalAsync(MessageViewModel.Info(title, message));

    /// <summary>The detached window <paramref name="owner"/> names while it is open, otherwise the main window.</summary>
    private static Window? OwnerWindow(DialogOwner owner)
    {
        var main = Application.Current?.MainWindow;
        if (owner.WindowId is not Guid id)
        {
            return main;
        }

        return Application.Current?.Windows.OfType<FloatingSessionWindow>()
            .FirstOrDefault(window => window.WindowId == id && window.IsInLayout && window.IsVisible) ?? main;
    }
}
