using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteView.App.Resources;
using RemoteView.App.Services;

namespace RemoteView.App.ViewModels.Modals;

/// <summary>
/// Settings → Google 원격 (GR-07, DESIGN-SYSTEM §3.2 '설정 Google 원격'): [구성 요소 점검…] (the components modal, GR-06)
/// and clearing the in-app Google sign-in (dimmed with a note while an in-app session is open, asked first, the result
/// reported in the settings footer). Every Google Remote connection opens in the app (user decision 2026-12-21,
/// docs/plans/GR.md §9), so there is no way of opening and no browser to choose here any more.
/// </summary>
public sealed partial class GoogleRemoteSettingsViewModel : ObservableObject
{
    private readonly IDialogService _dialogs;
    private readonly ISessionWorkspace _workspace;
    private readonly IInAppSignIn _signIn;
    private readonly Action<string, bool> _report;
    private bool _attached;

    /// <summary>The in-app sign-in is being cleared (the button is off meanwhile).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearSignInCommand))]
    private bool _isClearingSignIn;

    /// <param name="dialogs">Opens the components modal and the clearing's question over the settings.</param>
    /// <param name="workspace">Whether an in-app session is open (the sign-in cannot be cleared then).</param>
    /// <param name="signIn">Clears the in-app sign-in.</param>
    /// <param name="report">Shows a finished action in the settings footer: the text, and whether it is a success (check icon).</param>
    public GoogleRemoteSettingsViewModel(
        IDialogService dialogs,
        ISessionWorkspace workspace,
        IInAppSignIn signIn,
        Action<string, bool> report)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(signIn);
        ArgumentNullException.ThrowIfNull(report);
        _dialogs = dialogs;
        _workspace = workspace;
        _signIn = signIn;
        _report = report;
        _attached = true;
        workspace.SessionsChanged += OnSessionsChanged;
    }

    /// <summary>An in-app session is open: [로그인 정보 지우기] is dimmed and the row says to close them first.</summary>
    public bool IsInAppSessionOpen => _workspace.HasInAppSessions;

    /// <summary>The settings closed: stop following the sessions.</summary>
    public void Detach()
    {
        if (_attached)
        {
            _attached = false;
            _workspace.SessionsChanged -= OnSessionsChanged;
        }
    }

    /// <summary>
    /// [로그인 정보 지우기]: the in-app sessions' Google sign-in (their WebView2 user data folder). Only while none of them is
    /// open, and not while it is being cleared.
    /// </summary>
    private bool CanClearSignIn() => !IsInAppSessionOpen && !IsClearingSignIn;

    private void OnSessionsChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(IsInAppSessionOpen));
        ClearSignInCommand.NotifyCanExecuteChanged();
    }

    /// <summary>[구성 요소 점검…]: the components modal over the settings.</summary>
    [RelayCommand]
    private Task CheckComponentsAsync() => _dialogs.ShowModalAsync<ComponentsViewModel>();

    /// <summary>
    /// Asks first (a Danger button), then deletes the in-app browser's data. The result goes to the settings footer: done
    /// (check icon), or — when the in-app browser still holds its files — "다음에 시작할 때 지웁니다".
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanClearSignIn))]
    private async Task ClearSignInAsync()
    {
        if (!CanClearSignIn())
        {
            // An in-app session opened since the button was drawn: nothing to ask.
            return;
        }

        var confirmed = await _dialogs.ShowConfirmAsync(
            Strings.Settings_GoogleClearSignInTitle,
            Strings.Settings_GoogleClearSignInMessage,
            Strings.Settings_GoogleClearSignInConfirm,
            isDanger: true);
        if (!confirmed || !CanClearSignIn())
        {
            return;
        }

        IsClearingSignIn = true;
        try
        {
            switch (await _signIn.ClearAsync())
            {
                case InAppSignInClearResult.Cleared:
                    _report(Strings.Settings_GoogleSignInCleared, true);
                    break;
                case InAppSignInClearResult.AtNextStart:
                    _report(Strings.Settings_GoogleSignInClearAtNextStart, false);
                    break;
                case InAppSignInClearResult.NotDeleted:
                    _report(Strings.Settings_GoogleSignInNotDeleted, false);
                    break;
                default:
                    _report(Strings.Settings_GoogleClearSignInBusy, false);
                    break;
            }
        }
        finally
        {
            IsClearingSignIn = false;
        }
    }
}
