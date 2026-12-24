namespace RemoteView.App.Services;

/// <summary>
/// Puts keyboard focus back after the last open modal has closed (DESIGN-SYSTEM §3.1: "모달을 닫으면 직전 활성 세션으로
/// 포커스를 돌려준다") and after tab switches: the active session (<c>Views.Sessions.SessionFocusRestorer</c>).
/// </summary>
public interface IFocusRestorer
{
    void RestoreFocus();
}
