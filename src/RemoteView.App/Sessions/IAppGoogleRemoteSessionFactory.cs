using RemoteView.Core.Model;
using RemoteView.Core.Sessions;

namespace RemoteView.App.Sessions;

/// <summary>
/// The app's Google Remote session factory (user decision 2026-12-21 "항상 앱 안", docs/plans/GR.md §9).
/// <see cref="IGoogleRemoteSessionFactory.Create"/> opens every Google Remote connection in the app (B) — whatever way it
/// was stored with: the stored <see cref="GoogleRemoteSettings.Launch"/> is never read. <see cref="CreateBrowserWindow"/>
/// is the emergency browser window (A) of the session actions' "브라우저로 열기", this time only. The Core contract stays as
/// it is; only the session workspace asks for a browser window.
/// </summary>
public interface IAppGoogleRemoteSessionFactory : IGoogleRemoteSessionFactory
{
    /// <summary>
    /// The emergency way: the connection in a browser window (A, <see cref="GoogleRemoteLaunch.Browser"/>) with the
    /// automatic browser (D16). Only <c>SessionWorkspace.OpenInBrowser</c> — the session actions' "브라우저로 열기" — asks
    /// for it: no status screen offers the browser, and a tab reopened with new settings opens in the app (review fixes n4,
    /// n1 of 2026-12-21, docs/plans/GR.md §9.6). UI thread.
    /// </summary>
    /// <exception cref="ArgumentException">The connection is not a Google Remote connection.</exception>
    IGoogleRemoteSession CreateBrowserWindow(ResolvedConnection connection);
}
