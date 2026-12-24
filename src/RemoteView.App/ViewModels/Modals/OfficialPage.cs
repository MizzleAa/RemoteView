using RemoteView.App.Resources;
using RemoteView.App.Services;

namespace RemoteView.App.ViewModels.Modals;

/// <summary>
/// Opens one of the app's fixed official pages (<see cref="Core.Services.ComponentLinks"/>: download pages, the Tailscale
/// guide) in the default browser. When that fails, an error modal shows the address with [주소 복사] (GR-06, VP-01) over
/// <c>owner</c> — the same message as the components modal. The app never downloads or installs anything itself.
/// </summary>
internal static class OfficialPage
{
    public static async Task OpenAsync(
        ISystemLauncher launcher,
        IDialogService dialogs,
        IClipboardText clipboard,
        Uri page,
        DialogOwner owner = default)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(clipboard);
        ArgumentNullException.ThrowIfNull(page);
        if (!launcher.OpenUrl(page))
        {
            await dialogs.ShowModalAsync(
                MessageViewModel.ErrorWithCopy(Strings.Components_OpenFailedTitle, Strings.Components_OpenFailedMessage, page.AbsoluteUri, clipboard),
                owner);
        }
    }
}
