# 계획: MVP (M1 + M2 + M3, M0 로컬 검증 포함)

- 작성: 2026-12-18 (오케스트레이터)
- 근거: 사용자 지시 "사이드바 왼쪽, 탭과 화면 분할 모두 가능, 개발 수행"
- 관련: [PRD](../PRD.md), [ARCHITECTURE](../ARCHITECTURE.md), [DESIGN-SYSTEM](../DESIGN-SYSTEM.md), [RDP-HOSTING-GUIDE](../rdp/RDP-HOSTING-GUIDE.md)

## 1. 범위

| 포함 (P0) | 제외 (이후 마일스톤) |
| --- | --- |
| SH-01–05, CM-01–04, CM-06, SS-01–08, SS-10, SS-11, LY-01–04, RD-01·02·03(드라이브 전체)·05, RD-E04, RD-R13, RD-B01–B07, ST-01(일반·정보), ST-02(포터블), ST-03 | CM-05·07·09·10, 백업 복구 UI(백업 저장 자체는 포함), .rdp 형식, SH-06·07, SS-09·12, LY-05–08, 게이트웨이·환경 UI(모델만) |

## 2. 안전 규칙 (모든 에이전트)

- **이 PC(localhost, 127.x.x.x, 이 PC 이름)로 RDP 연결을 시도하지 않는다.** 사용자의 현재 콘솔 세션을 끊을 수 있다.
- 로컬 연결 테스트는 존재하지 않는 호스트 `rv-smoke.invalid`로만 한다(DNS 실패 경로).
- 테스트와 앱 실행 검증은 실제 `%APPDATA%\RemoteView`를 건드리지 않는다. 환경 변수 `REMOTEVIEW_DATA_DIR`로 임시 폴더를 지정한다.
- 직접 띄운 프로세스만 종료한다. 사용자가 실행 중인 프로세스는 종료하지 않는다.

## 3. 솔루션 구성

```text
RemoteView.slnx
Directory.Build.props        ARCHITECTURE §8 (경고=오류, Nullable, ImplicitUsings …)
Directory.Packages.props     중앙 패키지 버전 (아래 목록, 최신 안정판으로 고정)
lib/interop/MSTSCLib.dll     scripts/rdp-typelib.ps1 -Mode Interop
src/RemoteView.Core               net10.0
src/RemoteView.Infrastructure     net10.0-windows
src/RemoteView.Rdp                net10.0-windows, UseWindowsForms
src/RemoteView.App                net10.0-windows, UseWPF + UseWindowsForms, WinExe
tests/RemoteView.Core.Tests | Infrastructure.Tests | Rdp.Tests | App.Tests | UiTests
```

패키지 목록(Directory.Packages.props에 모두 등록):

- **앱**: WPF-UI, CommunityToolkit.Mvvm, Microsoft.Extensions.DependencyInjection, Microsoft.Extensions.Logging.Abstractions, Serilog, Serilog.Sinks.File, Serilog.Extensions.Logging, System.Security.Cryptography.ProtectedData
- **테스트**: xunit.v3.mtp-off, xunit.runner.visualstudio, Microsoft.NET.Test.Sdk, FlaUI.UIA3
  - (1단계 변경) xUnit v3 4.x의 기본 패키지 `xunit.v3`는 Microsoft Testing Platform v2를 켜므로, .NET 10 SDK에서 verify.ps1이 쓰는 VSTest 모드 `dotnet test`가 실패한다("Testing with VSTest target is no longer supported…"). 같은 프레임워크에서 MTP만 끈 `xunit.v3.mtp-off`를 쓴다. 테스트 프로젝트는 `OutputType=Exe`다.

## 4. 레이어 경계 계약 (이름 고정 — 바꾸려면 이 문서를 먼저 고친다)

### 4.1 Core — `RemoteView.Core.Model`

- `ConnectionDocument { int SchemaVersion; SettingsSet Defaults; List<CredentialProfile> CredentialProfiles; List<Node> Nodes }`
- `Node`(abstract): `Guid Id, Guid? ParentId, string Name, int Order`
  - `FolderNode : Node { SettingsOverrides Settings }`
  - `ConnectionNode : Node { string Host, int Port = 3389, string? Description, SettingsOverrides Settings }`
- `SettingsOverrides { CredentialsSettings? Credentials, DisplaySettings? Display, ResourceSettings? Resources, ExperienceSettings? Experience, SecuritySettings? Security, GatewaySettings? Gateway }`. 그룹 값이 null이면 상위에서 상속한다.
- `SettingsSet`: SettingsOverrides와 같은 그룹 구성이지만 모두 non-null이다. `SettingsSet.Default`는 mstsc 기본 동작과 같은 값이다.
- 설정 그룹(불변 record)과 기본값:

  | 그룹 | 필드 = 기본값 |
  | --- | --- |
  | CredentialsSettings | `CredentialMode Mode`(Direct·Prompt; Profile은 M4) = Prompt, `string? UserName`, `string? Domain`, `ProtectedSecret? Password` |
  | DisplaySettings | `DisplaySizeMode SizeMode`(FitToPane·Fixed) = FitToPane, `int Width` = 1920, `int Height` = 1080, `ColorDepth ColorDepth`(15·16·24·32) = 32, `ResizeMode ResizeMode`(Dynamic·SmartSizing·None) = Dynamic |
  | ResourceSettings | `bool Clipboard` = true, `DriveRedirection Drives`(None·All) = None, `bool Printers` = true, `bool SmartCards` = true, `bool Ports` = false, `AudioPlayback Audio`(Local=0·Remote=1·None=2) = Local, `bool Microphone` = false, `KeyboardHook Keyboard`(Local=0·Remote=1·FullScreenOnly=2) = FullScreenOnly |
  | ExperienceSettings | `NetworkConnectionType ConnectionType` = AutoDetect, `bool BitmapCaching` = true, `bool AutoReconnect` = true, `int MaxReconnectAttempts` = 20 |
  | SecuritySettings | `ServerAuthentication ServerAuth`(Connect=0·DoNotConnect=1·Warn=2) = Warn, `bool Nla` = true, `bool AdminSession` = false |
  | GatewaySettings | `GatewayUsage Usage`(None·Always·Detect) = None, `string? Host`, `GatewayCredentials Credentials`(SameAsRemote·Separate·Prompt) = SameAsRemote, `string? UserName`, `string? Domain`, `ProtectedSecret? Password` (UI는 M5) |
- `ProtectedSecret(string Scheme, string Data)`: 평문 필드가 없다. `ToString()`은 마스킹 값을 돌려준다.
- `ResolvedConnection(Guid? ConnectionId, string Name, string Host, int Port, CredentialsSettings Credentials, DisplaySettings Display, ResourceSettings Resources, ExperienceSettings Experience, SecuritySettings Security, GatewaySettings Gateway, IReadOnlyDictionary<SettingsGroup, SettingOrigin> Origins)`
  - `SettingOrigin`은 Self / Folder(Guid id, string name) / Defaults 중 하나다.
  - 빠른 연결은 ConnectionId가 null이다.

### 4.2 Core — 서비스와 추상화

- 네임스페이스(1단계에서 확정): 서비스는 `RemoteView.Core.Services`, 추상화(`IConnectionStore`·`ICredentialProtector`·`IAppSettingsStore`·`DataStoreException`)는 `RemoteView.Core.Abstractions`, `AppSettings`·`ThemeMode`는 `RemoteView.Core.Model`이다.
- `InheritanceResolver.Resolve(ConnectionDocument doc, Guid connectionId) → ResolvedConnection`
  - 그룹별로 연결 → 부모 폴더들 → Defaults 순으로 찾는다.
  - `ResolveForQuickConnect(SettingsSet defaults, string host, int port)`도 둔다.
- `ConnectionValidator`: 이름·호스트 필수, 포트 1–65535, 고정 해상도 범위(200–8192). 결과는 필드별 오류 목록이다.
- `HostAddressParser.TryParse("host[:port]")`: IPv6 `[::1]:3390` 형식도 지원한다.
- `ConnectionCatalog`(Core, 메모리 모델 + 변경 알림 + 저장 위임):
  - `Load()`, `SaveAsync()`
  - `GetChildren(Guid? parentId)`, `Find(Guid)`, `AddFolder(name, parentId)`, `AddConnection(ConnectionNode)`, `Update(Node)`
  - `Delete(Guid) → 삭제된 노드 수`(폴더는 하위까지), `Move(Guid id, Guid? newParent, int index)`
  - `Search(string query)`(이름·호스트·설명, 대소문자 무시)
  - `Resolve(Guid connectionId)`, `Defaults { get; set; }`
  - `event Changed`
- 추상화:
  - `IConnectionStore { ConnectionDocument Load(); void Save(ConnectionDocument doc); }`
  - `ICredentialProtector { ProtectedSecret Protect(string plain); string Unprotect(ProtectedSecret secret); }`
  - `IAppSettingsStore { AppSettings Load(); void Save(AppSettings s); }`
  - `AppSettings`: `ThemeMode Theme`(System·Light·Dark) = System, `List<Guid> RecentConnectionIds`(최대 10)
- `RemoteView.Core.Sessions`:

```csharp
public enum SessionState { Idle, Connecting, LoggingOn, Connected, Reconnecting, Disconnecting, Disconnected, Error }
public enum DisconnectKind { LocalUser, RemoteUser, Server, Network, Authentication, Fatal, Unknown }
public sealed record DisconnectInfo(int Reason, int ExtendedReason, DisconnectKind Kind, string Description);
public readonly record struct SessionDisplay(int Width, int Height, int ScalePercent); // 물리 픽셀, 100 = 96dpi

public interface IRdpSession : IDisposable
{
    Guid Id { get; }
    Guid? ConnectionId { get; }
    string DisplayName { get; }
    string Host { get; }
    SessionState State { get; }
    DisconnectInfo? LastDisconnect { get; }
    DateTimeOffset? ConnectedAt { get; }
    (int Width, int Height)? RemoteSize { get; }
    bool IsFullScreen { get; }
    event EventHandler? StateChanged;
    event EventHandler? FocusReleased;       // Ctrl+Alt+←/→
    event EventHandler? FullScreenChanged;
    event EventHandler? MinimizeRequested;
    event EventHandler? RemoteSizeChanged;
    void Connect();                           // UI 스레드. 설정 적용 후 연결
    void Disconnect();
    void Reconnect();
    void SendCtrlAltDel();                    // Connected·LoggingOn에서만 보낸다
    void SetFullScreen(bool fullScreen);      // Connected에서만
    void UpdateDisplay(SessionDisplay display); // 패널 크기 변경 시 호출. 디바운스는 세션 안에서. 반영은 Connected에서만
    void FocusSession();
    Task CloseAsync(TimeSpan timeout);        // RequestClose/Disconnect → OnDisconnected 대기 → (시간 초과 + 아직 연결됨: Disconnect → 2초 더) → 정리
}
public interface IRdpSessionFactory { IRdpSession Create(ResolvedConnection connection); }
```

- (리뷰 수정, 2026-12-18) **LoggingOn**: 전송 계층이 연결된 뒤(`OnConnected`) 로그인이 끝나기(`OnLoginComplete`) 전이다. NLA를 쓰지 않는 연결의 원격 로그온 화면, 로그온 배너, 암호 변경 화면이 이때 보이고 사용자가 직접 입력해야 한다. 그래서 App은 이 상태에서 원격 화면을 보여 주고 포커스와 Ctrl+Alt+Del을 허용한다. 동적 해상도와 전체 화면은 Connected에서만 반영된다(로그인 전 크기는 저장했다가 로그인 직후 한 번 맞춘다). 닫기는 로그인 전과 같이 확인 없이 바로 끊는다.
- (리뷰 수정) 이벤트 계약: 세션은 자기 처리(상태, 닫기 마무리, 재연결 예약, `CloseAsync` 완료)를 끝낸 뒤 이벤트를 낸다. 구독자 예외는 구독자마다 잡아 Error 로그로 남기고 다음 구독자로 넘어간다(호출자에게 전파되지 않는다). `FocusReleased`·`MinimizeRequested`는 ActiveX 콜백이 끝난 뒤 UI 스레드에 Post되어 발생한다.
- (리뷰 수정) `CloseAsync(timeout)`: 제한 시간 안에 OnDisconnected가 오지 않았는데 컨트롤이 아직 연결되어 있으면 `Disconnect()`를 호출하고 최대 2초(`RdpSession.CloseDisconnectGrace`) 더 기다린 뒤 해제한다. 최악의 경우 timeout + 2초가 걸린다.

### 4.3 Rdp → App

- `RemoteView.Rdp.IRdpSessionView { System.Windows.Forms.Control HostControl { get; } }`: RdpSession이 구현한다. App의 SessionView(View 계층)만 캐스팅해서 쓴다.
- `RdpHostPanel`은 핸들 생성·파괴를 로그로 남긴다(`Rdp host handle created/destroyed`). UI 테스트가 재생성 여부를 확인하는 근거다.
- (리뷰 수정, 2026-12-18) `RdpHostPanel`은 UI 문자열을 갖지 않는다(접근성 이름 없음). App이 세션을 만든 뒤 리소스 문자열로 `HostControl.AccessibleName`(필요하면 `AccessibleDescription`)을 설정한다. 이 속성은 핸들을 다시 만들지 않는다(단위 테스트로 확인).
- (리뷰 수정) 포커스: ActiveX는 연결될 때 스스로 포커스를 가져가지 않는다(`GrabFocusOnConnect`=false, 숨은 탭이나 다른 패널의 세션이 포커스를 빼앗지 않게). 활성 세션이 LoggingOn·Connected가 되면 App이 `FocusSession()`을 부른다(메인 창이 활성일 때만).

### 4.4 Infrastructure

- `AppPaths`
  - 데이터 폴더: `REMOTEVIEW_DATA_DIR` → 포터블(실행 폴더에 `portable` 파일이 있으면 `<exe>\data`) → `%APPDATA%\RemoteView` 순으로 정한다.
  - 로그 폴더: `%LOCALAPPDATA%\RemoteView\logs`. 데이터 폴더를 재정의했으면 `<data>\logs`.
- `JsonConnectionStore`: 원자적 저장, `backups\` 10개 보관, schemaVersion 1, 노드 다형성(kind)을 처리한다.
- `JsonAppSettingsStore`, `DpapiCredentialProtector`(CurrentUser + 엔트로피), `Logging.Create(paths) → ILoggerFactory`(Serilog 파일, 7일)

### 4.5 App

- DI 구성은 `App.xaml.cs`에서 한다. Generic Host는 쓰지 않는다.
- 셸:
  - MainWindow(FluentWindow, Mica) = TitleBar / [Sidebar 48px | 1px | LayoutHost] — (리뷰 수정 U7) 메인 창은 Mica 없이 단색 바탕(`RV.Color.Background`), 모달만 Mica. DESIGN-SYSTEM §6
  - Sidebar 순서는 DESIGN-SYSTEM §2.1을 따른다.
- 모달:
  - `IDialogService.ShowModal<TViewModel>(...)`가 ScrimWindow와 ModalWindow(S/M/L)를 띄운다.
  - 연결 목록, 연결 편집(기본·디스플레이·로컬 리소스·보안), 빠른 연결, 레이아웃, 세션 작업, 설정(일반·정보), 확인
- 레이아웃(ADR-0003):
  - `LayoutService`(순수): 프리셋 Tabs·Columns2·Rows2·OnePlusTwo·Grid2x2, Pane 목록, 세션 분배·이동
  - `LayoutHost`, `PaneView`(탭 줄 + SessionStack), `SessionView`(WindowsFormsHost + 상태 화면), `SessionViewRegistry`
- 문자열: `Strings.resx`(한국어). 빌드 시 강타입 클래스를 생성한다(EmbeddedResource의 StronglyTyped* 메타데이터). VS 전용 Designer 파일에 의존하지 않는다.
  - (3단계 확인) WPF는 로컬 형식을 참조하는 XAML을 `*_wpftmp` 임시 프로젝트로 컴파일하므로, App csproj의 `RvGenerateStringsForWpfTemporaryAssembly` 타깃이 그 프로젝트에서도 `ResGen`을 실행한다. XAML에서는 `{x:Static res:Strings.Key}`로 쓴다.
- (3단계 확정) App 내부 계약 — 4단계가 붙는 자리:
  - `Services.ISessionWorkspace { bool HasSessions; void Open(ResolvedConnection); bool TryActivate(Guid connectionId); SessionState? GetState(Guid connectionId); event EventHandler? SessionsChanged; }`
    - 연결 목록(Enter·더블클릭), 빠른 연결, 빈 상태의 최근 연결이 `Open`을 호출한다. `Open`은 이미 열린 저장 연결이면 그 세션을 활성화하고(SS-02), 저장 연결을 최근 목록(`IAppSettingsService.AddRecentConnection`)에 넣는다.
    - 3단계 구현은 `PendingSessionWorkspace`(로그 + "다음 단계" 안내)였다. 4단계에서 `SessionWorkspace`로 바꿨다.
  - `Services.IFocusRestorer.RestoreFocus()`: 마지막 모달이 닫힌 뒤 DialogService가 부른다. 3단계 `MainWindowFocusRestorer`(메인 창 활성화) → 4단계 `SessionFocusRestorer`(활성 세션 `FocusSession()`).
  - `Services.IDialogService { bool IsModalOpen; event ModalsClosed; ShowModalAsync(ModalViewModel); ShowModalAsync<TViewModel>(Action<TViewModel>?); ShowConfirmAsync; ShowErrorAsync; ShowInfoAsync }`
    - 모달 뷰모델은 `ViewModels.Modals.ModalViewModel`(제목, S/M/L, 기본·보조 버튼, `IsDirty`, `Close(result)`, `OnClosed()`)을 상속한다. 본문 View는 `Views/Modals/ModalTemplates.xaml`에 DataTemplate으로 잇는다(레이아웃·세션 작업 모달도 같은 방식).
  - 세션 영역 컨테이너: `MainWindow.SessionContainer`(ContentControl `SessionHost`)에 LayoutHost를 넣는다. 빈 상태는 `ShellViewModel.ShowEmptyState`(= `!HasSessions`)일 때만 보이므로 세션 위에 겹치지 않는다.
  - 사이드바 명령: `ShellViewModel.OpenLayoutCommand`(3단계는 안내), `OpenSessionActionsCommand`·`ToggleFullScreenCommand`(CanExecute = `HasSessions`, 본문은 4단계), 제목은 `ShellViewModel.Title`(4단계에서 활성 세션 이름을 붙인다).

- (4단계 확정) 세션과 레이아웃 — 실제 구현:
  - `Sessions` 네임스페이스(WPF·WinForms·MSTSCLib 참조 없음, ArchitectureTests가 확인):
    - `LayoutService`(순수): `LayoutPreset { Tabs, Columns2, Rows2, OnePlusTwo, Grid2x2 }`, `PaneState { Id, SessionIds, ActiveSessionId }`, `AddSession`·`RemoveSession`·`Activate`·`ActivatePane`·`MoveSession(sessionId, paneId, index)`(index는 꺼낸 뒤 기준, 범위 안으로 맞춤)·`ActivateNext`·`ApplyPreset`·`ReplaceSession`, `Changed` 이벤트. 분배 규칙은 ARCHITECTURE §6.2.
    - `SessionWorkspace : ISessionWorkspace`(싱글턴, `ISessionWorkspace`로도 등록): `IRdpSessionFactory`로 UI 스레드에서 세션을 만든다. 저장 연결은 세션 하나(다시 열면 활성화 + 최근 목록), 빠른 연결은 항상 새 탭. 탭 제목이 겹치면 "이름 (2)". `Panes`(`PaneViewModel`)를 `LayoutService`와 맞추고 `LayoutChanged`·`FocusRequested`·`FocusReleased`·`MinimizeRequested`를 낸다. 닫기 순서: `CloseAsync(5초)` → 레이아웃에서 뺌 → `ISessionViewRegistry.Release`(WindowsFormsHost.Child 분리) → `Dispose`. 저장 연결이 바뀌면 탭 제목을 따라 바꾸고, 설정이 바뀐 세션은 [다시 연결] 때 새 세션으로 바꾼다(같은 탭 위치). 삭제된 연결의 세션은 빠른 연결이 된다.
    - `SessionViewModel`: 상태 화면(`SessionScreen { Progress, Remote, Disconnected, Error }`, 끊김 종류별 한국어 요약 + Windows 설명 + "오류 코드 n"), 탭 툴팁(호스트·사용자·상태·연결 시간), `Start()`·`UpdateDisplay`·`Focus`, [다시 연결]·[취소]·[편집]·[닫기].
  - `Services.ISessionViewRegistry.Release(Guid)` — View 쪽 `Views.Sessions.SessionViewRegistry`가 구현한다(세션당 `SessionView` 하나, 재생성 없음).
  - `Views.Sessions`: `SessionView`(WindowsFormsHost + 상태 화면, 상태 화면이 보이는 동안 호스트는 Hidden, 크기·DPI 변경 시 물리 픽셀로 `UpdateDisplay`, 배치가 끝난 뒤 `ApplicationIdle`에 연결 시작), `PaneView`(탭 줄: 클릭 선택, 가운데 클릭 닫기, 다른 패널 탭 줄·빈 패널로 드래그 이동 + 2px 삽입선 / SessionStack: 선택 세션만 Visible, 나머지 Collapsed / 빈 패널 안내), `LayoutHost`(Grid 하나 + GridSplitter, PaneView는 Pane Id로 재사용, 구분선 더블클릭 = 균등), `SessionFocusRestorer : IFocusRestorer`(모달이 닫히거나 탭이 바뀐 뒤 활성 세션 `FocusSession()`, 원격 화면이 없으면 상태 화면의 첫 버튼. 메인 창이 비활성이면 포커스를 가져가지 않는다).
  - `DialogService`는 `IFocusRestorer`를 필요할 때 `IServiceProvider`로 꺼낸다(세션 작업 공간 → 대화 상자 서비스 → 포커스 복원 → 세션 작업 공간 순환을 끊기 위해).
  - 모달: `LayoutViewModel`(S, 프리셋 타일 5개 + 숫자 키 1–5, 고르면 즉시 적용하고 닫힘), `SessionActionsViewModel`(S, 정보 카드 + 동작. 고른 동작은 모달이 닫힌 뒤 `SessionWorkspace.RunAsync`가 실행한다 — Ctrl+Alt+Del·전체 화면은 세션 포커스가 필요해서). 빠른 연결 세션의 "연결 저장"은 `ConnectionEditorViewModel.InitializeFromConnection`(이름·호스트·포트·사용자 이름을 채움, 암호는 옮기지 않음).
  - 셸: 제목 "RemoteView — {활성 세션}", Ctrl+Tab·Ctrl+Shift+Tab·Ctrl+W, `FocusReleased` → 첫 사이드바 버튼에 포커스, `MinimizeRequested` → 창 최소화, 종료(SS-11): 세션이 있으면 "활성 세션 n개를 닫고 종료할까요?" → `CloseAllAsync`(병렬 CloseAsync → 분리 → Dispose) → 창 닫기.
  - 활성 패널: 탭·탭 줄·빈 패널·상태 화면 클릭으로 바뀐다. 원격 화면(ActiveX HWND) 클릭은 WPF가 받지 못하므로 메인 창이 `WM_PARENTNOTIFY`(버튼 누름)를 받아 커서 아래 패널을 활성으로 한다(`LayoutHost.ActivateAt`, 포커스는 옮기지 않는다).
  - 3단계의 `PendingSessionWorkspace`, `MainWindowFocusRestorer`는 지웠다. 새 NuGet 패키지는 없다.

- (리뷰 수정, 2026-12-18) App 계약 변경 — rv-ui-dev:
  - LoggingOn: `SessionViewModel.Screen`=Remote(원격 로그온 화면을 보여 준다), `StateText`="로그온하는 중", `Focus()`는 `ShowsRemote`(LoggingOn·Connected·Reconnecting)일 때 `FocusSession()`. 상태 점은 Connecting 색. 세션 작업 모달의 연결 끊기·Ctrl+Alt+Del은 LoggingOn에서도, 전체 화면은 Connected에서만.
  - 포커스 정책: `SessionViewModel.Ready`(LoggingOn·Connected가 됨) → `SessionWorkspace`가 활성 세션이고, 모달이 없고, 메인 창이 활성이고, 다른 세션에 입력 중이 아닐 때만 `FocusRequested`. 조건 판단에 쓰는 `Services.IKeyboardFocusState { bool IsMainWindowActive; Guid? FocusedSessionId; }`는 `Views.Sessions.KeyboardFocusState`가 구현한다. `SessionWorkspace` 생성자에 이 인자가 추가됐다.
  - (재리뷰 수정 M1·m1) `Ready`는 `EventHandler<SessionReadyEventArgs>`(`RemoteWasShown`)다. `IKeyboardFocusState`에 `bool ShellHasFocus`를 더했다. 메인 창이 비활성일 때 원격 화면이 처음 나타나면 대기 표시를 남기고, 메인 창 `Activated` 뒤(Background) `SessionWorkspace.OnMainWindowActivated()`가 포커스를 준다. `SessionFocusRestorer`는 창이 비활성이면 `SessionWorkspace.DeferFocusUntilActivated()`를 부른다. 세션에 이미 포커스가 있으면 다시 주지 않고, 이미 보이던 원격 화면(로그온 → 바탕 화면, 자동 재연결)은 셸에 포커스가 있으면 가져오지 않는다. 규칙은 ARCHITECTURE §6.3.
  - (재리뷰 수정 m2) 종료: `SessionWorkspace.IsShuttingDown`이 켜지면 PropertyChanged를 낸다. `ShellViewModel`은 사이드바 명령 7개와 `OpenRecentCommand`를 비활성으로 하고, `ConfirmExitAsync`는 예외를 내지 않는다(세션 정리 실패는 로그 후 `true`, 질문 창을 띄우지 못하면 로그 후 '예'). `ShellViewModel`·`MainWindow` 생성자에 `ILogger<T>`가 추가됐다.
  - 접근성: `SessionViewModel.HostAccessibleName`("원격 화면: {제목}")을 `SessionView`가 `HostControl.AccessibleName`에 넣고 제목이 바뀌면 갱신한다.
  - 닫기 추적: `SessionWorkspace`가 진행 중인 닫기를 `Dictionary<Guid, Task>`로 기록한다. `CloseAsync`는 진행 중이면 그 작업을 돌려주고, `CloseAllAsync`는 `IsShuttingDown`을 켠 뒤(이후 `Open`은 무시) 새 닫기와 진행 중인 닫기를 세션이 빌 때까지 기다린다. `ShellViewModel.CloseTabCommand`·`OpenSessionActionsCommand`와 `SessionViewModel.CloseCommand`는 `AllowConcurrentExecutions`.
  - 읽기 전용 안내: Core `DataStoreErrorKind.Inaccessible`(파일 잠금·권한 오류, `JsonConnectionStore`가 IOException·UnauthorizedAccessException을 감싼다). `CatalogLoadFailure(Kind, Message, FilePath)`의 `UserMessage`가 종류별 문구(손상·새 버전·접근 불가)를 고른다.
  - 모달 위치: `ModalWindow`가 첫 배치와 첫 렌더 뒤 소유자 창의 보이는 영역 가운데로 다시 맞춘다(물리 픽셀).
  - 테스트 스위치: 환경 변수 `REMOTEVIEW_TEST_HOST_PROBE=1`이면 세션이 연결하지 않고(Idle 유지) 상태 화면 대신 호스트 패널을 보여 준다(UI 테스트 `HostRenderingTests`, M0 V1). (재리뷰 수정 m3) Debug 빌드에서만 읽고(`#if DEBUG`, Release는 항상 꺼짐), 켜져 있으면 시작할 때 Warning 로그를 남긴다. verify의 UI 테스트는 Debug 빌드를 쓴다.

## 5. 작업 단계 (포그라운드, 순차)

| 단계 | 담당 | 내용 | 완료 조건 |
| --- | --- | --- | --- |
| 1 | rv-core-dev | 솔루션·빌드 설정·CPM, Core(§4.1–4.2), Infrastructure(§4.4), Core/Infrastructure 테스트 | verify 통과. "저장 파일에 평문 없음", 상속 해석, 검증, 원자적 저장·백업 테스트 |
| 2 | rv-rdp-dev | 인터롭 생성, Rdp 프로젝트(§4.3, RDP-HOSTING-GUIDE), Mapper 테스트, `rv-smoke.invalid` 연결 스모크(STA, Category=UI) | verify Full 통과. 이벤트 싱크와 DisconnectInfo가 실제로 동작함을 확인. 가이드의 (M0 검증) 로컬 항목 갱신 |
| 3 | rv-ui-dev | App 셸: DI, 테마·토큰, MainWindow + 왼쪽 사이드바 + 빈 상태, 모달 인프라 + 딤, 연결 목록·편집·빠른 연결·설정 모달, UiTests 프로젝트(스모크 + 스냅샷) | verify Full 통과. 라이트/다크 스냅샷 검토 |
| 4 | rv-ui-dev | 세션과 레이아웃: SessionView, LayoutService/Host/PaneView(탭 드래그 이동), 레이아웃·세션 작업 모달, 전체 화면, 포커스, 동적 해상도, 종료 흐름, 최근 연결, 상태 점 | verify Full 통과. 레이아웃을 바꿔도 호스트 핸들이 재생성되지 않음을 UI 테스트로 확인 |
| 5 | rv-tester | 수용 기준 ↔ 테스트 매핑, 누락 테스트, Full 검증, TESTING §5 갱신 | 매핑 표 |
| 6 | rv-reviewer | 전체 리뷰. Blocker/Major는 담당 에이전트가 수정 | 승인 |

## 6. 수용 기준 → 검증

| 기준 | 검증 |
| --- | --- |
| CM-01 필수값·포트 검증, 재시작 후 유지, 평문 없음 | Core/Infrastructure 단위 테스트 + UI 스모크(추가 → 재실행 → 목록 확인) |
| CM-03 검색 1,000개 100ms 이내 | ConnectionCatalog 성능 테스트(느슨한 상한) |
| SH-02 모달 열고 닫아도 세션 유지 | UI 테스트(호스트 핸들 생성 로그 1회) + QA-11 |
| LY-01–04 프리셋, 이동, 세션 보존 | LayoutService 단위 테스트 + UI 테스트(핸들 재생성 없음) + QA-11 |
| SS-04 끊김 사유 | Rdp 스모크(`rv-smoke.invalid` → DNS 실패 DisconnectInfo) + QA-12 |
| RD-01·03·05, SS-05·06·08·10·11 | Mapper 단위 테스트 + 실 서버 QA(사용자) |

## 7. 위험

- 이벤트 싱크(ConnectionPointCookie)가 .NET 10에서 동작하는지 → 2단계 스모크로 확인한다.
- Mica 창 안의 WindowsFormsHost 렌더링 → 3·4단계 스냅샷으로 확인한다. (리뷰 수정 U7) WPF-UI는 Mica일 때 클라이언트 영역 전체를 DWM 유리 영역으로 만들어 GDI 픽셀 뒤로 바탕이 비칠 수 있다. 메인 창의 Mica를 끄고 `HostRenderingTests`(호스트 영역 픽셀)와 QA-28로 확인한다(spikes/M0-results.md V1).
- 재부모화 시 세션 유지 → 연결 전 상태는 4단계 UI 테스트로, 연결 후 상태는 사용자 QA-11로 확인한다.
