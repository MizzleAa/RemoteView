# 아키텍처

> 결정 근거는 [ADR-0001~0007](adr/)에 있다. RDP 세부 사항은 [rdp/RDP-HOSTING-GUIDE.md](rdp/RDP-HOSTING-GUIDE.md)를 본다. Google 원격(M7, 1단계 Core·Infrastructure 구현 — 나머지는 계획)은 §5A와 [plans/GR.md](plans/GR.md)를 본다. 외부 접속(M8, VPN — Tailscale 연동, 1a·1b단계 Core·Infrastructure와 2a–2c단계 App 구현 — 3단계 테스트 정리·Full 검증은 계획)은 §5B와 [plans/VPN.md](plans/VPN.md)를 본다.

## 1. 개요

```text
┌──────────────────────────── RemoteView.App (WPF) ────────────────────────────┐
│ MainWindow: TitleBar · Sidebar(왼쪽) · LayoutHost(PaneView ▸ SessionView)     │
│ FloatingSessionWindow(분리 창): TitleBar · PaneView ▸ SessionView            │
│ Modals: 연결 목록 · 연결 편집 · 빠른 연결 · 레이아웃 · 세션 작업 · 설정       │
│ ShellViewModel · LayoutService · DialogService(+ScrimWindow) · ThemeService  │
└───────────────┬─────────────────────────────────────┬────────────────────────┘
                │                                     │
┌───────────────▼────────────────┐   ┌────────────────▼───────────────────────┐
│ RemoteView.Rdp (WinForms 호스트)│   │ RemoteView.Infrastructure              │
│ RdpAxHost · RdpHostPanel        │   │ JsonConnectionStore · Backup · Paths   │
│ RdpSession(상태 머신)           │   │ DpapiCredentialProtector · Importers   │
│ RdpSettingsMapper / Applier     │   │ Serilog 구성                           │
└───────────────┬────────────────┘   └────────────────┬───────────────────────┘
                └──────────────────┬──────────────────┘
                        ┌──────────▼──────────┐
                        │ RemoteView.Core      │ 모델 · 상속 해석 · 검증 · .rdp 형식
                        │ (순수, net10.0)      │ 추상화(IRdpSession, IConnectionStore …)
                        └──────────────────────┘
```

Google 원격(M7)은 새 프로젝트 없이 들어간다(§5A). Core·Infrastructure·App 모두 구현했다(2026-12-21부터 항상 앱 안).

- Core: 공통 세션 계약 `IRemoteSession`과 링크 해석 `GoogleRemoteLink`
- Infrastructure: 구성 요소 감지 `ComponentProbe`
- App: `GoogleRemote` 폴더 — 브라우저 창 세션, WebView2 세션

외부 접속(M8 — Core·Infrastructure는 1단계, App은 2단계 구현)도 새 프로젝트·패키지 없이 들어간다(§5B). RDP 계층과 저장 스키마는 바뀌지 않는다. 외부 접속은 호스트 칸에 들어간 VPN 주소일 뿐이다.

- Core: `Tailscale/`(상태 모델·파서·주소 판별·진단, 순수), `ITailscale`·`IRemoteDesktopHostProbe`
- Infrastructure: `Tailscale/LocalTailscale`(설치·서비스·`status --json`), `Components/RemoteDesktopHostProbe`
- App: 설정 '외부 접속', 'Tailscale 기기' 모달, 세션 상태 화면 안내

## 2. 프로젝트

| 프로젝트 | TFM | 책임 | 의존 |
| --- | --- | --- | --- |
| RemoteView.Core | net10.0 | 도메인 모델, 설정 그룹, 상속 해석, 검증, 가져오기 계획(`Import/`), .rdp 텍스트 형식과 매핑(`Formats/`), mRemoteNG XML 읽기(`MremoteNgXml`, 안전한 XmlReader)와 매핑(`MremoteNgMapper`, 해독·보호된 암호는 주입받음), 추상화(`IRdpSession`, `IRdpSessionFactory`, `IConnectionStore`, `IConnectionBackupStore`, `ICredentialProtector`, `IAppSettingsStore`, `IRdpFileService`, `IMremoteNgImporter`). M7 1단계: `IRemoteSession`(`IRdpSession`의 기반)·`IGoogleRemoteSession(Factory)`·`IComponentProbe`, `GoogleRemoteLink`·`ComponentLinks`(순수). M8 1단계: `Tailscale/`(상태 모델·`status --json` 파서·주소 판별·진단, 순수, `System.Text.Json`), `ITailscale`·`TailscaleSnapshot`·`IRemoteDesktopHostProbe`, `RemoteComponent.Tailscale` | 없음 |
| RemoteView.Infrastructure | net10.0-windows | JSON 저장(원자적 쓰기·백업·복원·마이그레이션), DPAPI, 경로(일반/포터블), .rdp 파일 읽기·쓰기, mRemoteNG 복호화(AES-GCM 직접 구현·CBC·DPAPI)와 가져오기 세션, 로깅 구성. M7 1단계: 구성 요소 감지(`ComponentProbe`, 레지스트리·파일·`AssocQueryString` — internal 경계 뒤), `AppPaths.WebViewDataDirectory`. M8 1단계: `Tailscale/LocalTailscale`(설치 찾기·SCM 서비스 상태(`advapi32` P/Invoke)·고정 인수 CLI 실행 — internal 경계 `IServiceStatusReader`·`IProcessRunner` 뒤), `Components/RemoteDesktopHostProbe`(레지스트리만) | Core, System.Security.Cryptography.ProtectedData, Serilog(.Sinks.File, .Extensions.Logging). BouncyCastle은 Infrastructure.Tests 전용(교차 검증) |
| RemoteView.Rdp | net10.0-windows (UseWindowsForms) | ActiveX 호스팅, 세션 수명·이벤트, 설정 매핑(순수)과 적용(COM), 끊김 사유 변환 | Core, lib/interop/MSTSCLib.dll |
| RemoteView.App | net10.0-windows (UseWPF + UseWindowsForms) | 셸, 사이드바, 모달, 레이아웃, 세션 뷰, 테마, DI 구성, 단일 인스턴스. M7 계획: Google 원격 세션(`GoogleRemote` 폴더 — 브라우저 창·WebView2) | Core, Infrastructure, Rdp, WPF-UI, CommunityToolkit.Mvvm, Microsoft.Extensions.DependencyInjection. M7(앱 안 방식을 넣을 때만): Microsoft.Web.WebView2 |
| tests/RemoteView.{Core,Infrastructure,Rdp,App}.Tests | 대상과 같음 | xUnit v3 단위 테스트 | |
| tests/RemoteView.UiTests | net10.0-windows | FlaUI 스모크·스냅샷 (`Category=UI`), 앱 종단 간 실 서버 테스트 (`Category=Integration`) | FlaUI.UIA3 |

실 RDP 서버 테스트(`Category=Integration`, 환경 변수가 있을 때만)는 별도 프로젝트 없이 Rdp.Tests(`RdpRealServerTests`)와 UiTests(`RealServerTests`)에 있다(TESTING §4).

앱이 의존하는 패키지는 위 목록이 전부가 되도록 한다. 추가할 때는 ADR이나 PROGRESS.md에 사유를 남긴다.

## 3. 도메인 모델 (Core)

```text
ConnectionDocument
 ├─ SchemaVersion : int
 ├─ Defaults      : SettingsSet              // 전역 기본값 (모든 그룹이 non-null)
 ├─ CredentialProfiles : [CredentialProfile]
 └─ Nodes         : [Node]                   // 평면 목록 + ParentId (트리는 읽을 때 재구성)

Node        { Id: Guid, ParentId: Guid?, Name, Order }
 ├─ Folder     : Node { Settings: SettingsOverrides }
 └─ Connection : Node { Protocol: Rdp|GoogleRemote, Host, Port, Description,
                        GoogleRemote: GoogleRemoteSettings?, Settings: SettingsOverrides }   // Protocol·GoogleRemote: M7 1단계, 스키마 3

GoogleRemoteSettings { DeviceUrl?, Launch: Browser|InApp }          // M7 1단계. DeviceUrl = 정규화한 장치 링크, null = 장치 목록

SettingsOverrides { Credentials?, Display?, Resources?, Experience?, Security?, Gateway? }   // null = 상위에서 상속
CredentialsSettings { Mode: Direct|Prompt|Profile, UserName, Domain, Password: ProtectedSecret?, ProfileId? }   // ProfileId는 Mode=Profile일 때만 (M4, 스키마 2)
CredentialProfile   { Id, Name(유일, 대소문자 무시), UserName, Domain, Password: ProtectedSecret? }
DisplaySettings     { SizeMode: FitToPane|Fixed|FullScreen, Width, Height, ColorDepth, ResizeMode: Dynamic|SmartSizing|Scroll, UseMultimon, Scale … }
ResourceSettings    { Clipboard, Drives: None|All|Selected, SelectedDrives, DynamicDrives, Printers, SmartCards, Ports,
                      AudioPlayback: Local|Remote|None, AudioCapture, KeyboardHook: Local|Remote|FullScreenOnly … }
ExperienceSettings  { ConnectionType, Wallpaper, FontSmoothing, DesktopComposition, FullWindowDrag, MenuAnimations, Themes,
                      BitmapCaching, AutoReconnect, MaxReconnectAttempts }
SecuritySettings    { ServerAuth: Connect|DoNotConnect|Warn, Nla, AdminSession … }
GatewaySettings     { Usage: None|Always|Detect|BypassLocal, Host, CredentialsMode: SameAsRemote|Separate|Prompt, UserName, Domain, Password? }

ProtectedSecret     { Scheme: "dpapi-user-v1", Data: base64 }       // 평문 필드는 존재하지 않는다
ResolvedConnection  = Host/Port + 모든 그룹이 채워진 SettingsSet + 그룹별 출처(Self | Folder(id) | Defaults)
                      + CredentialProfileId(실효 자격 증명이 나온 프로필, M4)
                      + Protocol, GoogleRemote(M7 1단계 — 노드 값을 옮긴다. GoogleRemote는 Google 원격일 때만 있고 그때는 null이 아니다)
InheritedSettings   = (Values: SettingsSet, Origins)                 // 폴더 안에 놓일 노드가 물려받는 값 (M4)
```

- `InheritanceResolver.Resolve(connection, document)`: 그룹마다 연결 → 부모 폴더 → … → Defaults 순으로 처음 만나는 non-null 값을 채택하고 출처를 기록한다. 순수 함수이며 단위 테스트가 필수다.
- 프로필 펼치기(M4 D1): 고른 Credentials 그룹이 `Mode=Profile`이면 연결용 `Resolve`는 그 프로필 값으로 `{ Mode=Direct, UserName, Domain, Password }`를 만들고 `CredentialProfileId`에 프로필 id를 남긴다. 프로필이 없으면(삭제·손상 파일) `{ Mode=Prompt }`로 해석하고(Windows가 묻는다) `CredentialProfileId`에는 그 id를 남긴다. `Origins[Credentials]`는 그룹을 고른 위치 그대로다. 그래서 Rdp 계층은 Profile을 볼 일이 없다(받더라도 기존 규칙상 '묻기').
- `InheritanceResolver.ResolveInherited(folderId, defaults, findNode)`: 폴더 `folderId`(null = 최상위) 안에 바로 놓일 노드가 물려받는 값과 출처. 프로필을 펼치지 않는다(편집기의 '상위 설정 사용' 표시, 가져오기 접기 기준). 없는 폴더·폴더가 아닌 id·순환에서는 걷기를 멈춘다.
- 자격 증명 프로필(CM-07): `ConnectionCatalog`가 추가·수정·삭제·사용 수를 맡는다. 프로필을 삭제하면 그 프로필을 자기 그룹으로 쓰던 노드(와 전역 기본값)는 '연결 시 묻기'로 바뀌고 프로필의 사용자 이름·도메인은 남는다(D2). 노드를 추가하거나 참조를 새로 바꿀 때 없는 프로필 id는 거부한다. 손상 파일에서 읽은 끊어진 참조는 그대로 두고(연결 시 묻기로 해석) 다른 편집을 막지 않는다.
- 스키마 버전 2(M4): `CredentialMode.Profile`("profile")과 `credentials.profileId`가 생겨 올렸다. 1 → 2 마이그레이션은 버전 번호만 바꾼다. MVP 빌드는 버전 2 파일을 '새 버전'으로 보고 읽기 전용으로 연다.
- 스키마 버전 3(M7, [plans/GR.md](plans/GR.md) §5.1 — **1단계 구현 확정 2026-12-19**): 연결의 `protocol`("rdp" | "googleRemote")과 `googleRemote`(`deviceUrl`, `launch`)를 더했다.
  - 2 → 3 마이그레이션은 번호만 바꾼다. `protocol`이 없는 노드는 RDP다. 이 빌드는 RDP 노드에도 `"protocol": "rdp"`를 쓴다. 알 수 없는 `protocol`·`launch` 값은 `InvalidFormat`, 버전 4 이상은 '새 버전'이다. M4 빌드는 v3 파일을 읽기 전용으로 연다.
  - 카탈로그는 Google 원격 노드를 `host = ""`, `port = 3389`, `settings = {}`, 정규화한 장치 링크로 맞춘다(추가·수정·가져오기, 그리고 `Load`의 복구). `Load`는 `googleRemote`가 없으면 기본값을 넣고, 장치 링크가 아닌 값은 버린다(장치 목록으로 열림). 그래서 메모리의 링크는 늘 정규화한 값 또는 null이다. RDP 노드에는 `googleRemote`가 없다. 종류는 바꿀 수 없다(`Update`가 거부).
  - 버린 링크는 다음 저장 때 파일에서도 사라지므로 `Load()`가 `CatalogLoadResult`(`DroppedDeviceLinkIds`·`DroppedDeviceLinkCount`)로 알리고, App이 Warning 로그(개수·연결 id만, 링크 없음)를 남긴다(GR 리뷰 m2). 장치 링크 형식(`GoogleRemoteLink.TryNormalizeDeviceUrl`이 받는 모양)을 넓히면 스키마 버전을 올린다. 그래야 옛 빌드가 새 파일을 읽기 전용으로 열고 새 링크를 지우지 않는다.
  - 해석은 Google 원격에서도 RDP 그룹을 지금처럼 채우지만 App은 쓰지 않는다(폴더의 RDP 설정은 Google 원격 세션에 영향이 없다).
  - .rdp 내보내기(`RdpFileMapper.ToRdp`, Google 원격이면 `ArgumentException`)와 RDP 세션 팩터리에는 RDP 연결만 간다.
- 설정 그룹은 불변 record다. 편집은 ViewModel의 편집용 사본에서 하고, 검증을 거쳐 저장한다.
- 기본값은 mstsc의 기본 동작과 같게 한다. 예: 클립보드 켬, 오디오는 이 컴퓨터에서 재생, Windows 키는 전체 화면에서만 원격, NLA 켬, 서버 인증은 '경고'.

`connections.json` 예:

```json
{
  "schemaVersion": 2,
  "defaults": { "display": { "sizeMode": "fitToPane", "resizeMode": "dynamic", "colorDepth": 32 } },
  "credentialProfiles": [
    { "id": "6f1c…", "name": "운영 관리자", "userName": "admin", "domain": "CORP",
      "password": { "scheme": "dpapi-user-v1", "data": "AQAAANCMnd8B…" } }
  ],
  "nodes": [
    { "kind": "folder", "id": "a1…", "parentId": null, "name": "운영", "order": 0,
      "settings": { "credentials": { "mode": "profile", "profileId": "6f1c…" } } },
    { "kind": "connection", "id": "b2…", "parentId": "a1…", "name": "web-01", "order": 0,
      "host": "10.0.0.11", "port": 3389, "settings": {} }
  ]
}
```

## 4. 저장소·보안 (Infrastructure)

| 파일 | 위치 | 비고 |
| --- | --- | --- |
| connections.json | `%APPDATA%\RemoteView\` (포터블: `<실행 폴더>\data\`) | 원자적 저장(.tmp → File.Replace). 저장할 때마다 `backups\connections-<UTC>.json`에 최근 10개를 보관한다 |
| connections.unreadable-\<UTC\>.json | 위와 같음 | 백업을 복원할 때 읽을 수 없던(손상·새 스키마) 현재 파일의 보존본. 자동으로 지우지 않는다 (M4 D11) |
| settings.json | 위와 같음 | 테마, 시작 동작, 창 위치 등 앱 설정. M7 1단계: Google 원격 기본 실행 방식(`googleRemoteDefaultLaunch`, 기본 `"browser"`)·브라우저(`googleRemoteBrowser`, 기본 `"auto"`). 버전은 1 그대로이고 속성만 더한다(없으면 기본값, 옛 빌드는 무시). 2026-12-21(항상 앱 안): 두 속성은 읽고 그대로 다시 쓰지만 앱은 쓰지 않는다(§5A) |
| layout.json | 위와 같음 | 마지막 레이아웃과 열린 세션 ID (LY-06) |
| logs\ | `%LOCALAPPDATA%\RemoteView\logs` | Serilog, 7일 롤링, 비밀 정보 마스킹 |
| WebView2\ | `%LOCALAPPDATA%\RemoteView\WebView2` (데이터 폴더를 재정의했거나 포터블이면 `<data>\WebView2`, 로그 폴더와 같은 규칙. `AppPaths.WebViewDataDirectory`, M7 1단계 구현. `EnsureDirectories`는 만들지 않는다) | Google 원격 앱 안 방식만. WebView2 사용자 데이터(Google 로그인 쿠키 등, Chromium이 DPAPI로 보호). 앱은 내용을 읽지 않는다. 설정 'Google 원격'의 '로그인 정보 지우기'가 폴더를 지운다(앱 안 세션이 없을 때, 잠겨 있으면 다음 시작 때) |

- `ICredentialProtector`는 DPAPI CurrentUser 범위와 앱 고유 엔트로피를 쓴다. 복호화는 연결 직전에만 하고, 결과는 ActiveX에 넘긴 뒤 참조를 버린다.
- 백업 목록·검사·복원(CM-11, M4): `JsonConnectionStore`가 `IConnectionBackupStore`도 구현한다.
  - `ListBackups()`: `backups\connections-*.json`만, 최신순(이름의 UTC 시각 순). `SavedAt`은 그 내용이 저장된 시각(파일 수정 시각)이다.
  - `TryInspect(backup)`: 마이그레이션까지 해 보고 스키마 버전(파일의 원래 버전)과 연결·폴더·프로필 수를 돌려준다. 손상·새 스키마·읽기 실패면 null.
  - `Restore(backup)`(D11): 백업을 먼저 읽고 마이그레이션·역직렬화까지 검증한다. 실패하면 `DataStoreException`(새 스키마는 `UnsupportedSchemaVersion`)이고 아무것도 바꾸지 않는다. 검증되면 현재 스키마로 다시 쓴다. 이때 현재 파일이 읽히면 평소 저장처럼 `backups\`에 남기고(10개 정리), 읽히지 않으면(손상·새 스키마) 데이터 폴더에 `connections.unreadable-<UTC>.json`으로 보존한다. 둘 다 File.Replace의 백업 인자로 원자적으로 옮긴다. 현재 파일이 잠겨 있으면 `IOException` 계열이 그대로 나가고 아무것도 바뀌지 않는다.
  - 손상 파일 보존 규칙: 읽을 수 없는 `connections.json`은 덮어쓰지 않는다. 시작 시에는 읽기 전용으로 열고(App), 복원할 때만 위 보존본으로 옮긴다.
- 쓰기 완료 뒤에는 던지지 않는다(M4 재리뷰, 2026-12-19): `JsonConnectionStore.Save`·`Restore`는 새 내용이 자리에 들어가지 못했을 때만 예외를 낸다. 들어간 뒤의 정리(10개를 넘는 오래된 백업 지우기)는 최선 노력이다. 백업 폴더 목록을 읽지 못하거나 백업을 지우지 못하면 Warning 로그(경로·예외 형식만)를 남기고 다음 저장 때 다시 정리한다. 그래서 App이 '저장 실패'를 받아 메모리를 되돌렸는데 파일에는 새 내용이 있는 일이 없다. 로그는 생성자의 `ILogger<JsonConnectionStore>?`(선택)로 남긴다. `JsonAppSettingsStore.Save`와 `.rdp` 내보내기(`RdpFileService.Export`)는 `AtomicFile.Write`가 마지막 단계라 쓰기 뒤에 던질 단계가 없다.
- 내보내기에서 암호 포함을 고르면 PBKDF2-SHA256(600,000회 이상)과 AES-GCM(96-bit nonce)으로 암호화한다. 기본은 암호 제외다. → **M4에서 제외**(M4 D6). PC 이전용 암호 포함 내보내기는 PRD CM-13(P2, 제안)이다.
- .rdp 파일(CM-10, M4): 형식은 Core(`Formats/RdpFile` 파서·직렬화, `RdpFileMapper` ↔ 모델, 순수), 파일 읽기·쓰기는 Infrastructure(`Import/RdpFileService : IRdpFileService`, `Import/TextFileReader`)다.
  - 줄 형식 `key:type:value`(앞의 콜론 두 개로만 나눈다. 값에 콜론이 있어도 된다). 키는 대소문자를 무시하고 같은 키는 마지막 값을 쓴다. 형식이 틀린 줄은 세고 무시한다. `GetInt`/`GetString`은 그 형식(`i`/`s`)의 항목만 읽는다.
  - 읽기(D10): 파일당 1MB 상한, `FileShare.ReadWrite | Delete`로 연다. BOM(UTF-8, UTF-16 LE/BE)으로 판별하고, BOM이 없으면 엄격한 UTF-8, 실패하면 시스템 ANSI 코드 페이지(`CodePagesEncodingProvider`, 공유 프레임워크라 패키지 없음)로 읽는다. BOM이 없는데 NUL 바이트가 있으면 UTF-16(LE/BE)으로 본다(UTF-8로는 "성공"하지만 깨진 글자가 되므로).
  - 가져오기 매핑은 [plans/M4.md](plans/M4.md) §4.7이다. 키가 없으면 mstsc 기본 동작(= RemoteView 기본값)으로 보고, 그룹마다 물려받을 값(`InheritedSettings`)과 같으면 null(상속)로 접는다(D5b). 쓰이지 않는 값(창에 맞춤일 때의 크기, 게이트웨이를 쓰지 않을 때의 나머지)은 물려받을 값을 따른다. 암호 키(`password 51` 등)는 읽지 않고 경고만 남긴다. 파일별 실패는 `Skipped(UnreadableFile)`이고 나머지 파일은 계속 가져온다.
  - 쓰기: 표의 키를 모두 명시적으로 쓴다(mstsc 기본값이 RemoteView와 다른 `screen mode id`(2 = 전체 화면)·`authentication level`(3) 때문). 암호 키는 절대 쓰지 않는다. UTF-16 LE BOM + CRLF, `AtomicFile`(.tmp → 교체)로 쓴다. `RdpFileService.GetDefaultFileName(이름)`은 파일 이름에 쓸 수 없는 문자를 `_`로 바꾼 기본 이름을 준다(App의 저장 대화 상자용).
- mRemoteNG 가져오기(CM-09, M4 3·4단계): 형식 읽기와 매핑은 Core(`Formats/MremoteNgXml`·`MremoteNgMapper`, 순수), 파일·복호화는 Infrastructure(`Import/MremoteNg/MremoteNgImporter : IMremoteNgImporter`)다. 형식과 암호화는 [ADR-0004 'M4 확정 사항'](adr/0004-credential-storage.md), 매핑 표는 [plans/M4.md](plans/M4.md) §4.6이다.
  - 파이프라인: **열기**(`Open`: 20MB까지 읽기 전용·공유로 읽고, 루트 속성(ConfVersion, EncryptionEngine, BlockCipherMode, KdfIterations, FullFileEncryption, KeyProtection, Protected)으로 방식을 고르고, 본문이 암호화되지 않았으면 노드 트리도 읽는다. 기본 암호 "mR3m"(또는 DPAPI)로 잠금 해제를 시도한다) → **잠금 해제**(필요하면 사용자 마스터 암호, `TryUnlock`) → **병렬 해독**(`BuildPlan`: 매핑에 필요한 암호 값만 `Parallel.ForEach`(코어 수)로 풀고 바로 DPAPI로 보호) → **매핑**(그룹 단위로 접어 `ImportPlan`) → **미리 보기**(App) → **커밋**(`ConnectionCatalog.AddImported`, 전부 아니면 무변경) → 저장.
  - 방식: ConfVersion 2.6+ AES-256-GCM(PBKDF2-HMAC-SHA1), 2.6 미만과 파일 전체 암호문은 AES-128-CBC(MD5 키), `KeyProtection="Dpapi"`는 DPAPI. AES-GCM은 128-bit nonce라 .NET `AesGcm`(96-bit 전용)으로는 풀 수 없어 **직접 구현**했다(`GcmCipher`, NIST SP 800-38D). 앱에는 BouncyCastle을 넣지 않고 테스트에서만 교차 검증한다.
  - 안전: XML은 DTD 금지·외부 자원 없음, 상한은 파일 20MB(해독한 본문 20M 문자), 노드 100,000개, 폴더 중첩 100, KdfIterations 1,000,000. 원본 파일은 절대 쓰지 않는다(mRemoteNG가 켜 둔 채여도 읽는다). 오류는 `ImportException`(FileNotFound·FileTooLarge·Unreadable·NotSupportedFormat·UnsupportedVersion·UnsupportedEncryption·Corrupt)이고 메시지·Detail에 파일 내용과 암호를 넣지 않는다.
  - 평문: 해독한 암호는 즉시 `ICredentialProtector`로 보호하고, 접기 비교는 무작위 키 HMAC 지문으로 한다. 마스터 암호의 키 재료는 세션 Dispose에서 지운다. 로그에는 개수·방식·ConfVersion만 남긴다.

## 5. RDP 계층 (Rdp)

| 구성 요소 | 역할 |
| --- | --- |
| `RdpAxHost : AxHost` | ActiveX를 생성한다. CLSID는 MsRdpClient12 → 11 → 10 → 9 NotSafeForScripting 순으로 폴백한다. `RdpEventSink`(IMsTscAxEvents)를 ConnectionPointCookie로 연결한다 |
| `RdpAxControl : IRdpControl` (internal) | ActiveX 호출 경계. RdpAxHost 하나를 감싸며, MSTSCLib를 호출하는 곳은 이것과 RdpSettingsApplier뿐이다. RdpSession이 소유하고 UI 스레드에서만 호출한다. 단위 테스트는 가짜 IRdpControl로 상태 머신을 검증한다 |
| `RdpHostPanel` (WinForms UserControl) | 세션마다 하나씩 있고 **세션 수명 동안 유지된다**. 재연결할 때는 안쪽의 RdpAxHost만 바꾼다(OnFatalError 이후) |
| `RdpSettingsMapper` (순수) | `ResolvedConnection` + 런타임 값(패널 크기, DPI)을 받아 `RdpConnectPlan`을 만든다. 단위 테스트 대상이다 |
| `RdpSettingsApplier` (COM) | Plan을 연결 전에 ActiveX에 적용한다. 얇게 유지한다 |
| `RdpSession : IRdpSession, IRdpSessionView` (internal) | 상태 머신, 명령(Connect/Disconnect/Reconnect/SendCtrlAltDel/SetFullScreen/UpdateDisplay/CloseAsync), .NET 이벤트. 공개 진입점은 `RdpSessionFactory`다 |
| `DisconnectInfo` | discReason, ExtendedDisconnectReason, `GetErrorDescription` 문구, 분류(`DisconnectKind`: LocalUser/RemoteUser/Server/Network/Authentication/Fatal/Unknown, `DisconnectClassifier`) |

### 세션 상태 머신

```text
  Idle ──Connect──▶ Connecting ──OnConnected──▶ LoggingOn ──OnLoginComplete──▶ Connected ──Disconnect──▶ Disconnecting ──▶ Disconnected
                       │                           │                            │    ▲                                       │
                       └──OnDisconnected(오류)─────┤          OnAutoReconnecting2  │    │  OnAutoReconnected                    │
                                                   ▼                            ▼    │                                       │
                                                 Error ◀──────OnFatalError────── Reconnecting                                 │
                                                   │                                                                         │
                                                   └───────────────────Reconnect(필요하면 새 RdpAxHost)◀──────────────────────┘
```

- `OnConnected`는 전송 계층 연결만 뜻한다. 이때 Connecting이면 **LoggingOn**이 된다(2026-12-18 리뷰 수정). Connected로 들어가는 시점은 `OnLoginComplete`다. `OnLoginComplete`는 Connecting·LoggingOn·Reconnecting에서만 Connected로 바꾸고, 그 밖의 상태에서 온 늦은 이벤트는 로그만 남긴다(재리뷰 수정. Connected에서 오면 크기 재연결이 끝난 것이다).
  - LoggingOn은 원격 로그온 화면에서 사용자가 입력해야 하는 단계다(NLA를 쓰지 않는 연결, 로그온 배너, 암호 변경). App은 원격 화면을 보여 주고 포커스와 Ctrl+Alt+Del(`SendCtrlAltDel`)을 허용한다.
  - 동적 해상도와 전체 화면은 Connected에서만 동작한다(로그인 전에는 ActiveX가 거부한다, RDP-HOSTING-GUIDE §5). 그 사이에 들어온 크기는 로그인 직후 한 번 맞춘다.
  - NLA를 쓰면 LoggingOn은 보통 사용자 입력 없이 지나간다(원격의 시작 화면이 잠깐 보이다가 OnLoginComplete). 실제 길이와 화면은 실 서버 확인 필요(QA-23).
- 끊김: OnDisconnected는 어느 상태에서 오든 사유가 1·2·3이면 Disconnected, 나머지면 Error다. `Disconnect`는 Connecting·LoggingOn·Connected·Reconnecting에서 Disconnecting으로 간다.
- `OnFatalError`가 오면 Error 상태가 되고 복구할 수 없다. 다시 연결하려면 RdpAxHost를 새로 만든다.
- 이벤트(리뷰 수정): 세션은 상태와 후처리(닫기 마무리·재연결 예약·해상도 갱신 예약·`CloseAsync` 완료)를 먼저 끝내고 .NET 이벤트를 마지막에 낸다. 구독자마다 예외를 격리해 로그로 남기므로 한 구독자가 실패해도 다른 구독자와 상태 머신은 계속된다. `FocusReleased`·`MinimizeRequested`는 ActiveX 콜백이 끝난 뒤 발생한다(Post).

## 5A. Google 원격 (M7 — 1·2a·2b·3단계 구현. 2026-12-21부터 **항상 앱 안**)

근거는 [ADR-0006](adr/0006-google-remote-desktop.md), 이름이 고정된 계약은 [plans/GR.md](plans/GR.md) §5와 §9다. 스파이크(GR-S0)에서 확정할 값(링크 형식, 허용 호스트, 로그인 거부 경로, 분리 창 허용)은 "(S0)"로 표시했다.

**항상 앱 안 (2026-12-21 사용자 결정, GR.md §9)** — 아래 절의 '두 방식'·'실행 방식으로 고른다'·'(실험)'보다 이것이 우선한다.

- 모든 Google 원격 연결은 (B) 앱 안 세션(`WebViewSession`)이다. 팩터리의 `Create`는 저장된 `GoogleRemoteSettings.Launch`를 보지 않는다. 설정의 `GoogleRemoteDefaultLaunch`·`GoogleRemoteBrowser`도 쓰지 않는다. 모델과 JSON은 호환을 위해 그대로 두고(읽어도 쓰지 않음), 데이터 마이그레이션은 없다. 새로 저장하는 연결은 `"inApp"`을 쓴다.
- (A) 브라우저 창 세션(`ExternalBrowserSession`)은 `SessionWorkspace.OpenInBrowser`(세션 작업 '브라우저로 열기')만 만든다 — App 인터페이스 `Sessions/IAppGoogleRemoteSessionFactory : IGoogleRemoteSessionFactory`의 `CreateBrowserWindow`. 브라우저는 늘 자동 규칙(`BrowserSelection.Choose(probe)`)이다. (2026-12-21 리뷰 반영, GR.md §9.6) 앱 안 오류 화면의 보조 [브라우저로 열기]는 없앴고(n4), 새 설정으로 다시 열면 늘 앱 안이므로(n1) `CreateBrowserWindow`를 부르는 곳은 `OpenInBrowser` 하나다(n2).
- `SessionWorkspace.ReopenInApp`([앱 안에서 다시 열기], `ISessionActions`)은 (A) 세션의 탭 자리를 앱 안 세션으로 바꾼다. 바뀐 (A) 세션은 탭을 닫을 때와 같은 `CloseAsync`로 정리되므로 추적 중인 창만 WM_CLOSE를 받는다.
- 설정이 바뀐 세션의 비교(`SameSettings`)는 Google 원격이면 장치 링크만 본다(저장된 `launch`는 여는 방식을 바꾸지 않는다). ~~같은 탭 자리에 새로 만든 세션은 세션의 방식을 유지한다(브라우저 창 세션의 [다시 열기]는 새 설정이어도 브라우저 창).~~ → (2026-12-21 리뷰 반영, GR.md §9.6)
  - (n1) 새 설정으로 같은 탭 자리에 다시 만드는 세션은 늘 앱 안이다(비상용 브라우저 창은 이번 한 번만).
  - (m3) 저장된 장치 링크가 없으면(장치 목록) 어느 장치와도 같다고 본다 — 장치를 고른 탭이 왕복해도 [다시 연결]이 장치 목록으로 돌아가지 않는다. (2026-12-24 재리뷰 N3, GR.md §9.7) 앱 안 브라우저가 끝나 새 세션이 필요한 [다시 연결]도, 여는 연결에 장치 링크가 없으면 그 탭이 보여 주던 장치로 연다.
  - (M1) 같은 탭 자리의 새 세션(`OpenInBrowser`·`ReopenInApp`·새 세션이 필요한 [다시 연결])은 탭의 지금 신원을 잇는다: `ConnectionId`는 탭의 것('연결 저장'으로 붙고 연결을 지우면 비워짐), 이름은 탭의 지금 이름(`_baseNames`). 세션을 만들 때의 연결 스냅숏(`SessionViewModel.Connection`)의 id·이름을 쓰지 않는다.
  - (n8) 사용자가 있던 탭(활성 세션)이 같은 자리의 새 Google 원격 세션으로 바뀌면, 작업 공간이 그 세션의 화면이 자리 잡을 때(상태 화면의 버튼 줄이 나올 때) 한 번 포커스를 요청한다(§6.3). 원격 화면은 `Ready` 규칙 그대로다.
- `Services/GoogleRemoteFeatures`(앱 안 여부·실험 플래그)는 없앴다. 목록 행·탭 툴팁·정보 카드는 "Google 원격"이다.

**1단계 구현 확정 (2026-12-19)**: 아래 표의 Core·Infrastructure 구성 요소(`IRemoteSession`·`IGoogleRemoteSession(Factory)`·`GoogleRemoteProblem`, `GoogleRemoteLink`·`ComponentLinks`, `IComponentProbe` → `ComponentProbe`)가 계약 이름 그대로 있다. 세부 확정값은 GR.md §5.1–5.4의 '1단계 구현 확정'이다. 요점: 링크 형식·페이지 분류는 `GoogleRemoteLink` 한 곳뿐이다(거부 경로는 잠정, S0-1. 허용 호스트는 2026-12-21 개인 계정 로그인 관찰로 일부 확정 — 로그인 쿠키를 설정하는 경유 호스트 `accounts.youtube.com`을 더했다. 표는 GR.md §5.2). `StartUrl`은 검증한 두 형식(장치 링크·`AccessUrl`)만 돌려준다. `ComponentProbe`의 레지스트리·파일·`AssocQueryString` 호출은 internal 경계(`IRegistryReader`·`IFileProbe`·`IUrlAssociation`) 뒤에 있다. App 구성 요소(아래 표의 App 행)는 2a단계부터다.

| 구성 요소 | 위치 | 역할 |
| --- | --- | --- |
| `IRemoteSession` | Core/Sessions | 모든 세션의 공통 계약(상태·연결·끊기·다시 연결·포커스·닫기). `IRdpSession`은 이것을 상속하고 RDP 전용 멤버만 남는다(Rdp 구현은 그대로) |
| `IGoogleRemoteSession`, `IGoogleRemoteSessionFactory`, `GoogleRemoteProblem` | Core/Sessions | 실행 방식, 지금 연 장치 링크, 문제 종류, 외부 창 앞으로 가져오기 |
| `GoogleRemoteLink`, `ComponentLinks` | Core/Services (순수) | 장치 링크 정규화·검증, 시작 주소, 탐색 페이지 분류(S0), 짧은 id. 구성 요소별 공식 안내 페이지 |
| `IComponentProbe` → `ComponentProbe` | Core/Abstractions → Infrastructure | Edge·Chrome·WebView2 런타임·CRD 호스트 감지(레지스트리·파일), 기본 https 처리기 |
| `GoogleRemoteSessionFactory` | App/GoogleRemote | ~~실행 방식으로 아래 둘 중 하나를 만든다~~ → (2026-12-21) `Create`는 늘 앱 안 세션, `CreateBrowserWindow`(App `IAppGoogleRemoteSessionFactory`)는 비상용 브라우저 창 세션 |
| `ExternalBrowserSession` + `IExternalWindows` | App/GoogleRemote | (A) 브라우저 앱 모드 실행과 창 추적. Win32는 `IExternalWindows` 뒤에만 있다 |
| `WebViewSession` + `IWebSessionView` + `WebViewEnvironmentProvider` + `WebViewPolicy` | App/GoogleRemote | (B) WebView2(WPF) 컨트롤 하나(세션 수명 동안), 공유 환경, 보안 설정. 판단 로직(`WebViewPolicy`)은 순수 함수 |

WebView2 형식은 `RemoteView.App.GoogleRemote` 밖으로 나가지 않는다. 그래서 시작과 RDP 경로에서는 WebView2 어셈블리를 읽지 않는다. ViewModel은 Core의 `IGoogleRemoteSession`만 안다(`ArchitectureTests`의 금지 어셈블리에 WebView2를 더한다).

**2a단계 구현 확정 (2026-12-19, rv-ui-dev)**: 세션 일반화와 (A) 브라우저 창 세션이 있다. 이름은 GR.md §5.5·§5.6 그대로이고, 계약에 없던 것은 아래처럼 정했다(GR.md의 '2a 구현 확정'에도 적었다).

- `SessionViewModel`은 `IRemoteSession`을 갖는다. `Rdp`·`GoogleRemote`는 연결 종류(`Protocol`)로 고르고, 세션이 그 종류가 아니면 생성자가 `ArgumentException`을 던진다. RDP 전용 이벤트(전체 화면·원격 크기·최소화)는 RDP일 때만 구독한다. 상태가 같아도 문제·창 추적이 바뀌면 상태 화면 속성을 모두 다시 알린다.
- `IsExternal`은 연결이 아니라 **세션의 실행 방식**(`IGoogleRemoteSession.Launch`)을 따른다. 2a에는 앱 안 세션이 없어서(`Services/GoogleRemoteFeatures.IsInAppAvailable` = false, 한 곳) 실행 방식이 '앱 안'인 연결도 `ExternalBrowserSession`(Launch = Browser)으로 열리고, 팩터리가 Info 로그를 남긴다.
- App 전용 인터페이스 `Sessions/IBrowserWindowSession : IGoogleRemoteSession`(internal): `Browser`(연 브라우저, 또는 직접 고른 채 없는 브라우저)와 `IsFindingWindow`(새 창을 찾는 중). 자리표시 문구("{브라우저} 창에서 …", 찾는 동안의 안내)에 쓴다. Core 계약은 바꾸지 않았다. 이 둘이 바뀔 때도 `StateChanged`가 난다.
- D16 브라우저 고르기는 순수 함수 `Services/BrowserSelection.Choose(BrowserPreference, IComponentProbe)` 하나다. 세션과 구성 요소 모달이 같이 쓴다.
- `IExternalWindows.FindNew`는 새 창을 **모두** 돌려준다(`IReadOnlyList<nint>`). 세션은 정확히 하나일 때만 추적하고, 둘 이상이면 그 자리에서 찾기를 그만둔다(추측하지 않는다). 창 비교는 실행 파일 이름(그 이름의 프로세스들이 가진 창)이다. 보이고, 소유자가 없고, 도구 창이 아닌 최상위 창만 센다. 찾은 창의 프로세스 id를 기억했다가 [창으로 이동]·닫기 전에 같은지 본다(핸들 재사용 방지).
- `ExternalBrowserSession`: 연결(Connected) 직전에 찾기를 시작하므로 Connected를 받은 화면은 바로 '찾는 중'이다. `Disconnect`는 추적 중인 창이 있을 때만 그 창을 닫고 끝나며, 세션 작업은 이 동작을 '창 닫기'로 부르고 추적 중일 때만 켠다. `Reconnect`(다시 열기)는 추적 중인 창을 먼저 닫고 새 창을 연다(추적하지 못한 창은 그대로). `BringToFront`는 창이 사라졌으면 그 자리에서 `WindowClosed`가 된다. UI 컨텍스트 없이 만들어지면 추적하지 않는다(Warning). `Dispose`는 어떤 창도 닫지 않는다(닫기는 `CloseAsync`).
- `SessionWorkspace`: 생성자에 `IGoogleRemoteSessionFactory`(UI 컨텍스트를 받는 internal 생성자도 같은 순서). 다시 열면(SS-02, 일괄 연결의 차례 포함) 탭을 보여 주고 추적 중인 창을 앞으로 가져온다. 설정 비교는 Google 원격이면 `Protocol`·`GoogleRemote`만이다. `OpenInBrowser`는 세션이 지금 보여 주는 장치를 유지하고, 저장 연결이면 새 세션의 `HasNewSettings`를 켜서 [다시 연결]이 저장된 방식으로 연다. 연결 저장에 넘기는 연결은 `ConnectionToSave(session)`이다(세션의 장치 링크, 장치 목록이면 원래 링크). `CanToggleFullScreen`·Ctrl+Alt+Del·전체 화면·원격 크기 로그는 RDP만, `CloseAllAsync`·종료 확인은 모든 종류를 센다(코드 변경 없음, 테스트로 고정).
- `SessionView`는 RDP일 때만 코드에서 WindowsFormsHost를 만든다(`Session.Host`, 상태 화면 아래). (A)는 호스트가 없고 상태 화면이 자리표시다. (B)의 `Session.WebHost` 자리는 3단계에서 같은 방식으로 더한다.
- 테스트 스위치(Debug 전용, 시작 로그 Warning): `REMOTEVIEW_TEST_BROWSER=fake|fake-nowindow|missing`(그 밖의 값은 missing)은 `GoogleRemote/TestExternalWindows`(프로세스를 띄우지 않는 가짜 창)와 `Services/TestComponentProbe`(fake: 가짜 경로의 Edge만 있고 기본 브라우저, missing: 브라우저 없음)를 쓴다. `REMOTEVIEW_TEST_COMPONENTS=missing:<이름>,…`은 감지 결과를 덮어쓴다.
- DI: `IComponentProbe` → `ComponentProbe`(싱글턴, 스위치면 `TestComponentProbe`로 감쌈), `IExternalWindows` → `ExternalWindows`(스위치면 `TestExternalWindows`), `IGoogleRemoteSessionFactory` → `GoogleRemoteSessionFactory`, `ComponentsViewModel`(일시). `AppServicesCompositionTests`가 컨테이너 전체를 검증한다.

**2b단계 구현 확정 (2026-12-19, rv-ui-dev)**: 관리 UI(편집기 종류·Google 원격 필드, 목록 행·내보내기 제외, 빈 상태, 설정 'Google 원격', 빠른 연결 장치 목록·클립보드 제안)가 있다. 세부는 GR.md §5.8 '2b 구현 확정'이다. 구조에 더한 것은 아래뿐이다.

- 클립보드는 `Services/IClipboardText`(`TryGetText`·`TrySetText`, 예외 없음) 뒤에 있다. 구현은 뷰 계층의 `Views/ClipboardText`(WPF `Clipboard`, 싱글턴)이고, ViewModel은 인터페이스만 안다. 클립보드에서는 정규화한 장치 링크만 남기고 나머지 텍스트는 바로 버리며, 내용은 로그에 남기지 않는다(예외 종류만).
- 테스트 스위치 `REMOTEVIEW_TEST_CLIPBOARD=<텍스트>`(Debug 전용, 시작 로그 Warning): `Services/TestClipboardText`(그 텍스트로 시작하는 앱 자기 클립보드, 쓰기는 메모리에만)로 바꿔 UI 테스트가 시스템 클립보드를 건드리지 않는다.
- '앱 안' 표시는 `Services/GoogleRemoteFeatures` 한 곳을 따른다(`IsInAppAvailable`, 새 `IsInAppExperimental`·`LaunchName`·`Effective`). 3단계가 플래그를 켜면 편집기·설정·목록 표시가 함께 바뀐다(화면은 `Effective`로 보이고, 저장된 '앱 안'은 사용자가 바꾸지 않으면 그대로 남는다).
- 세션의 '연결 편집·저장'은 2a 그대로 `ConnectionEditorViewModel.InitializeEdit`·`InitializeFromConnection`을 쓰고, 편집기가 연결 종류로 화면을 고른다(작업 공간 코드 변경 없음).

**리뷰 반영 (2026-12-20, rv-ui-dev — GR 1·2a·2b 리뷰, M4 재리뷰)**: 계약이 바뀐 것은 아래 셋이다. 세부는 GR.md §5.5·§5.6·§5.8의 '리뷰 반영'이다.

- `IExternalWindows`에 `Track`·`Forget`을 더했고 `IsAlive`·`Activate`·`RequestClose`는 추적 중인 창에만 동작한다(fail-closed). 창 찾기는 앱에 하나인 `GoogleRemote/BrowserWindowSearches`에 등록하고, 같은 브라우저의 찾기 기간이 겹치면 어느 세션도 추적하지 않는다(위 '2a단계 구현 확정'의 "UI 컨텍스트 없이 만들어지면 추적하지 않는다(Warning)"는 이제 앱 시작 때 한 번의 Warning이다).
- `SessionWorkspace`·`GoogleRemoteSessionFactory`의 공개 생성자는 `Services/UiThreadContext`를 받는다(§7). 생성 스레드의 컨텍스트를 잡지 않는다.
- `IClipboardText.TryGetText()`는 `TryGetTextAsync()`가 되었다. 구현(`Views/ClipboardText`)은 이 프로세스가 가진 클립보드를 읽지 않고, 읽기를 디스패처 Background 우선순위로 미룬다. ViewModel은 여전히 인터페이스만 안다(소스 규칙 `MvvmSourceTests`: `ViewModels\`·`Sessions\`에 `System.Windows.Clipboard`·`using System.Windows;` 없음).
- 그 밖: `CatalogService.Load`가 `CatalogLoadResult.DroppedDeviceLinkCount > 0`이면 Warning(개수와 연결 id만, 링크 없음), `JsonConnectionStore`가 `ILogger<JsonConnectionStore>`를 받는다(백업 정리 Warning), `SystemLauncher.OpenUrl`의 실패 로그는 예외 대신 형식 이름·오류 코드만이다.

### 상태 매핑 (`SessionState` 재사용)

| 상태 | (A) 브라우저 창 | (B) 앱 안 |
| --- | --- | --- |
| Connecting | 브라우저 고르기·실행(짧다) | 런타임 확인·환경·첫 탐색 |
| LoggingOn | — | Google 로그인 페이지를 보여 준다(입력 필요) |
| Connected | 실행함. 창 찾기는 뒤에서 계속한다(`CanBringToFront`) | `remotedesktop.google.com` 페이지(장치 목록·PIN·원격 화면) |
| Disconnecting | — | about:blank로 가는 중 |
| Disconnected | 창이 닫힘(`WindowClosed`) 또는 [연결 끊기] | [연결 끊기] |
| Error | `BrowserMissing`·`LaunchFailed` | `WebViewRuntimeMissing`·`WebViewFailed`·`NavigationFailed`·`SignInBlocked`·`UnsupportedPage` |

`Reconnecting`은 쓰지 않는다. 앱은 원격 세션이 실제로 그려지는지 알 수 없다(페이지를 읽지 않는다). 그래서 Connected는 'CRD 페이지가 열려 있음'을 뜻한다.

### (A) 브라우저 창 (2026-12-21부터 비상용 '브라우저로 열기'로만 만든다)

- 브라우저: 설정이 '자동'이면 기본 https 처리기(`AssocQueryString`)가 Edge·Chrome이면 그것, 아니면 Chrome → Edge 순이다. 직접 고른 브라우저가 없으면 `BrowserMissing`이다(다른 브라우저로 바꾸지 않는다).
- 실행: `Process.Start(exe)`에 인수 `--app=<GoogleRemoteLink.StartUrl>` 하나를 `ArgumentList`로 넘긴다(`UseShellExecute=false`). 평소 프로필이므로 이미 켜진 브라우저 프로세스로 넘어갈 수 있다(S0).
- 창 추적: 실행 직전에 그 실행 파일의 보이는 최상위 창 목록을 찍는다. 실행 뒤 10초 동안 500ms마다 새 창을 찾는다. 새 창이 둘 이상이거나 없으면 추적하지 않는다(엉뚱한 창을 건드리지 않는다). 찾으면 2초마다 살아 있는지 본다.
  - **리뷰 반영 (2026-12-20, GR 리뷰 Major A1)**: 찾기는 하나를 찾은 뒤에도 10초 내내 계속하고, 그사이 새 창이 더 보이면 추적을 푼다(닫지 않는다).
  - 앱에 하나인 **찾기 등록부** `GoogleRemote/BrowserWindowSearches`(DI 싱글턴, UI 스레드의 순수 로직)에 찾기마다 기간(시작 + 10초)을 등록한다. 같은 실행 파일의 기간이 겹치면 모두 추적하지 않는다(같은 세션의 이전 찾기도, 그만둔 찾기도 기간 동안은 센다). 진행 중이던 찾기는 겹치는 찾기가 시작되는 그 자리에서 알림을 받아 찾은 창을 놓는다. 다른 세션이 추적 중인 창은 후보가 아니다.
  - Win32 쪽(`IExternalWindows`)은 fail-closed다. 추적은 `Track`으로 시작하고(그때의 프로세스 id를 기억) `Forget`·`RequestClose`로 끝난다. 추적 중이 아닌 핸들은 `IsAlive`가 false이고 활성화·닫기를 하지 않는다. 그래서 같은 브라우저의 Google 원격을 10초 안에 둘 이상 열면(일괄 연결 포함) 그 탭들은 창을 추적하지 않는다(10초 뒤 [다시 열기]는 다시 추적한다). 이름·테스트는 [plans/GR.md](plans/GR.md) §5.6 '리뷰 반영'이다.
  - **재리뷰 반영 (2026-12-20)**: 찾기 기간은 반열린 구간 [시작, 끝)이고 등록부와 세션이 같은 규칙을 쓴다 — 끝 시각의 틱은 후보를 받지 않고 찾기를 끝낸다(그 순간 시작한 다른 찾기의 창을 가져가지 않는다). 경합된 탭은 그 브라우저의 찾기가 모두 끝날 때까지(`BrowserWindowSearches.BusyUntil`) [다시 열기]를 숨기고 경합 전용 안내를 보인다(`IBrowserWindowSession.IsWindowSearchContested`). GR.md §5.6 '재리뷰 반영'.
- 동작: [창으로 이동]은 `SW_RESTORE` + `SetForegroundWindow`(사용자가 앱에서 누른 직후라 허용된다). 닫기·연결 끊기·앱 종료는 추적한 창에만 `WM_CLOSE`를 보내고 기다리지 않는다. 다시 열기(SS-02)의 창 앞으로 가져오기는 사용자가 직접 열 때만이고, 일괄 연결의 차례는 탭만 보여 준다(리뷰 반영 n2).
- 외부 창을 앱 창 안으로 재부모화하지 않는다(ADR-0006 대안).
- 타이머는 `TimeProvider`로 만든다. 스레드 풀에서 울리면 앱의 UI 스레드 컨텍스트(`UiThreadContext`, §7)로 넘긴다(일괄 연결과 같은 방식). 팩터리가 생성자에서 받은 그 컨텍스트를 세션에 준다(`Create`를 부른 쪽의 컨텍스트가 아니다).

### (B) 앱 안 (WebView2 — 3단계 구현, 2026-12-21부터 모든 Google 원격 세션)

- 환경: 사용자 데이터 폴더 `AppPaths.WebViewDataDirectory`(§4) 하나와 환경 하나를 모든 세션이 공유한다(지연 생성, UI 스레드). 런타임 확인은 `CoreWebView2Environment.GetAvailableBrowserVersionString()`이다. `AdditionalBrowserArguments`는 쓰지 않는다.
- 탐색 전 설정: `IsPasswordAutosaveEnabled`·`IsGeneralAutofillEnabled`·`AreBrowserAcceleratorKeysEnabled`·`AreDevToolsEnabled`(Release)·`AreDefaultContextMenusEnabled`·`IsStatusBarEnabled`·`IsZoomControlEnabled`·`IsPinchZoomEnabled`·`IsSwipeNavigationEnabled` = false. `UserAgent`는 바꾸지 않는다.
- 탐색: `NavigationStarting`에서 `GoogleRemoteLink.Classify`로 판단한다.
  - 허용 목록 밖: 취소하고 `UnsupportedPage`(상태 화면에 그 호스트 이름 — `IInAppSession.RefusedHost`, 아래. 앱이 여는 호스트가 포트·사용자 이름 때문에 막혔으면 이름 없음 — GR.md §9.6 n6)
  - 로그인 거부 페이지(S0): `SignInBlocked`
  - Google 로그인(`accounts.google.com`, 그리고 로그인 쿠키를 설정하는 경유 호스트 `accounts.youtube.com` — 2026-12-21 관찰): LoggingOn
  - CRD 페이지: Connected
  - `SourceChanged`가 장치 세션이면 `DeviceUrl`을 바꾼다.
  - `NavigationCompleted` 실패(앱이 취소한 탐색 제외)는 `NavigationFailed`, `ProcessFailed`는 `WebViewFailed`다. 인증서 오류의 기본 동작(막음)은 바꾸지 않는다.
- 권한: `PermissionRequested`에서 `https://remotedesktop.google.com`의 `ClipboardRead`만 허용하고 나머지는 거부한다(묻는 창을 띄우지 않는다).
- 새 창: `NewWindowRequested`는 처리됨으로 하고, https이며 사용자가 누른 것만 세션마다 2초에 1개까지 기본 브라우저(`ISystemLauncher.OpenUrl`)로 연다(리뷰 반영 M3, `WebViewPolicy.ExternalOpen`). (2026-12-21 리뷰 반영 m1, GR.md §9.6) 행선지는 순수 `WebViewPolicy.NewWindow`가 먼저 가른다: CRD 장치 링크는 기본 브라우저가 아니라 앱 안 새 탭(세션이 App 전용 이벤트 `IInAppSession.DeviceRequested`를 UI 스레드의 다음 차례에 내고 작업 공간이 그 장치를 보여 주는 탭 → 그 링크의 저장 연결 → 빠른 세션 순으로 연다), 그 밖의 CRD 사이트 페이지는 열지 않음(로그 한 줄), 나머지 https만 기본 브라우저다. 빈도 규칙은 ~~셋 모두 같다~~ 여는 둘(장치, 기본 브라우저)에 걸린다. 열지 않는 CRD 페이지는 그 차례를 쓰지 않고, 로그만 자기 시각으로 2초에 한 줄까지다(2026-12-24 재리뷰, GR.md §9.7). 외부 앱 실행(외부 스킴)은 모두 거부한다(m7). 다운로드는 기본 동작이다(CRD 파일 전송).
- 키: `AcceleratorKeyPressed`에서 Ctrl+Alt+←/→를 잡아 `FocusReleased`를 낸다(콜백 뒤 Post). 나머지 키는 페이지(원격)로 간다. RDP처럼 세션에 포커스가 있으면 앱 단축키는 원격으로 간다 — WPF 컨트롤이 그 키를 버블링 KeyDown으로 다시 올려 창의 KeyBinding을 실행하던 것은 `WebViewElement`가 막는다(리뷰 반영 B1).
- 포커스: `CoreWebView2Controller.GotFocus`·`LostFocus`로 `IWebSessionView.HasFocus`를 유지한다(`IKeyboardFocusState.FocusedSessionId`가 쓴다). 원격 화면 클릭에 `WM_PARENTNOTIFY`가 오지 않으면(S0) `GotFocus`로 그 패널을 활성으로 한다.
- 수명: 컨트롤은 세션마다 하나이고 재생성하지 않는다. `Disconnect`는 about:blank로 간다. `CloseAsync`는 about:blank로 보낸 뒤 Dispose한다. 패널·창 이동은 SessionView를 옮기기만 한다. 실패하는 경로(S0-3)는 UI에서 막는다.

**3단계 구현 확정 (2026-12-20, rv-ui-dev — '앱 안 (실험)', GR-S0 전)**: 이름은 [plans/GR.md](plans/GR.md) §5.7 그대로이고, 세부 확정값은 거기의 '3단계 구현 확정'이다. 구조에 더한 것은 아래다.

```text
SessionView ──(IWebSessionView: HostElement · HasFocus)──▶ WebViewSession ──(IWebViewControl)──▶ WebViewControl ──▶ WebViewElement : WPF WebView2
                                                              │  (WebView2 형식 없음,                 │  (WebView2 형식은 여기부터)
SessionViewModel ──(IInAppSession: PageFailure · NeedsNewSession) ◀┘   판단은 WebViewPolicy)          └──▶ WebViewEnvironmentProvider ──▶ WebViewRuntime (NoInlining)
```

- **가벼움(D14)**: WebView2 형식은 `GoogleRemote`의 `WebView*` 형식(`WebViewControl`·`WebViewElement`·`WebViewEnvironmentProvider`·`WebViewRuntime`)에만 있다. 세션(`WebViewSession`)·판단(`WebViewPolicy`)·경계(`IWebViewControl`, `IWebSessionView`)·팩터리·뷰·ViewModel에는 없다. 시작 때 만들어지는 환경 제공자는 환경을 `Task<object>`로 들고 WebView2 호출을 인라인되지 않는 `WebViewRuntime`에 둔다. 팩터리는 컨트롤을 인라인되지 않는 메서드에서 만든다. 그래서 시작·RDP·브라우저 창(A) 경로는 `Microsoft.Web.WebView2.*`를 읽지 않는다(UI `WebViewHostTests`가 Debug 스위치 `REMOTEVIEW_TEST_ASSEMBLY_LOG`의 로그로 확인, `ArchitectureTests.WebView2Types_StayInsideTheGoogleRemoteNamespace`).
- **세션 ↔ 컨트롤**: `WebViewSession`은 WebView2를 모르고 `IWebViewControl`(경계 자신의 인수 형식)만 쓴다. 단위 테스트는 가짜 컨트롤로 상태 전이·장치 링크·닫기 순서·차단 감지·권한·새 창·키·포커스·실패를 본다.
- **App 전용 계약** `Sessions/IInAppSession`(Core 계약은 그대로): 페이지를 열지 못한 종류(`PageFailure`, 상태 화면 보조 문구)와 컨트롤을 다시 쓸 수 없는지(`NeedsNewSession`). 브라우저 프로세스가 끝났거나 WPF가 컨트롤을 닫았으면(아래) 작업 공간의 [다시 연결]이 같은 탭 자리에 새 세션을 만든다.
  - (사용자 결정 반영 2026-12-21) `RefusedHost`: `UnsupportedPage`일 때 막은 페이지의 호스트 이름만 담는다(ASCII `Uri.IdnHost`, http·https만 — 포트·사용자 이름·경로·쿼리 없음, 로그와 같은 값. http면 앞에 `http://`를 붙인다). 순수 `WebViewPolicy.RefusedHost`가 만들고 세션이 다시 열기·끊기·다른 문제에서 지운다. ViewModel은 주소를 받지 않고 이 이름만 상태 화면 보조 문구에 넣는다.
  - (2026-12-21 리뷰 반영 m1) `DeviceRequested`(`InAppDeviceRequestedEventArgs.DeviceUrl`, 정규화한 링크): 페이지가 새 창으로 CRD 장치를 열려 할 때(사용자 동작, 2초에 1개) 낸다. `SessionWorkspace`가 `Add`에서 구독하고 `Remove`에서 푼다. WebView2 형식은 없다. (2026-12-24 재리뷰, GR.md §9.7)
    - 새 탭은 요청한 세션의 패널에 연다(N2, §6.2). 그 장치를 보여 주는 탭이 다른 창에 있으면 그 창이 앞으로 나온다.
    - 새 탭은 '사용자가 기다리는 세션'이 되어 화면이 나오면 포커스를 받는다(N1, §6.3).
    - 저장 연결의 탭이 열려 있는데 다른 장치를 보여 주면 빠른 세션으로 연다. 비상용 브라우저 창 탭이면 탭만 보여 준다.
  - (사용자 결정 2026-12-21) 앱 안 방식은 브라우저로 유도하지 않는다. 앱 안 오류 화면의 주 버튼은 [다시 연결](앱 안에서 다시 연다)이고, ~~[브라우저로 열기]는 보조 선택지다~~ → (리뷰 반영 n4) 상태 화면에는 [브라우저로 열기]가 없다(바깥 창은 세션 작업에서만). 런타임 없음만 [구성 요소 확인]이 주 버튼이다. 규칙은 `SessionViewModel.ShowsReconnect`·`IsReconnectPrimary`에 있고(`IsOpenInBrowserPrimary`는 없앴다), 표는 GR.md §5.7 '사용자 결정 반영'과 DESIGN-SYSTEM §2.6이다.
- **WPF WebView2의 '시작한 창'과 앱의 시작 창(리뷰 반영 M1·M2)**: WPF `WebView2`는 초기화가 끝날 때 자기가 있던 창을 기억하고, 그 창이 닫히면 브라우저를 닫으며, 페이지의 `window.close()`에는 그 창을 닫는다(옮겨도 그대로, 어셈블리에서 확인). 그래서 모든 앱 안 브라우저는 앱 수명 동안 있는 **숨은 시작 창**(`GoogleRemote/WebViewStartWindow`, `Window`, 작업 표시줄 없음, DWM으로 가린 채 한 번 보였다 숨김 — 한 번도 보이지 않은 창에서는 HwndHost가 만들어지지 않는다)에서 시작한 뒤 세션의 `WebViewFrame`으로 옮겨진다. 시작 창의 Closing은 항상 취소하고, 앱 종료(`Application.Shutdown`)는 취소를 무시하고 마지막에 닫는다. 그래서 분리 창이 닫히거나 비어도 그 안에서 다시 만든 세션이 끝나지 않고, `window.close()`는 아무 창도 닫지 않는다. `Lost`(시작 창이 닫힘)는 앱 종료 때만 나는 안전망이다. 실험 결과는 GR.md §5.7 '리뷰 반영'. (재리뷰 2회차 m3) 브라우저를 시작할 때마다 숨은 시작 창을 그 세션의 프레임이 있는 창(없으면 메인 창) 자리로 물리 픽셀 그대로 옮긴 뒤 초기화한다(`Hold(컨트롤, 대상 창)`) — 브라우저가 보일 모니터의 배율로 시작한다. 배율이 다른 모니터에서의 동작은 QA-41·QA-17로 확인한다. 가림이 실패하면 한 번 보였다 숨기는 동안 화면 밖에 둔다.

```text
WebViewControl.StartAsync: [시작 창에 둠] ─EnsureCoreWebView2Async─▶ (WPF가 시작 창을 기억) ─▶ [WebViewFrame으로 옮김] ─▶ 설정 적용·이벤트 구독
SessionView ── HostElement = WebViewFrame (Session.WebHost, Pane 자동화 피어) ── 안에 WebViewElement(WPF WebView2)
```

- **패널 활성**: 웹 페이지 클릭은 브라우저 프로세스의 창으로 가므로 `WM_PARENTNOTIFY`에 기대지 않는다. WPF 컨트롤이 컨트롤러의 포커스를 WPF `GotFocus`로 올리므로, `PaneView`가 세션 영역의 `GotFocus` 중 웹 호스트(또는 그 안의 WebView2)에서 온 것으로 그 패널을 활성으로 한다(`SessionView.IsWebHost`). (리뷰 반영 m1) 오류·끊김으로 상태 화면이 나올 때 페이지에 포커스가 있었으면 상태 화면의 첫 버튼으로 옮긴다. (재리뷰 2회차) 브라우저 프로세스가 끝나거나 WPF가 컨트롤을 닫으면 세션은 오류 상태를 먼저 올리고 그 뒤에 `HasFocus`를 false로 한다(뷰가 그 순간 '페이지에 포커스가 있었음'을 볼 수 있게).
- **로그인 정보 지우기**: `WebViewEnvironmentProvider`가 `Services/IInAppSignIn`을 구현한다(앱 안 컨트롤이 있으면 지우지 않음 → 브라우저 프로세스 종료를 최대 5초 기다림 → Chromium 잠금 파일이 있으면 다음 시작 때). 설정 VM은 `ISessionWorkspace.HasInAppSessions`와 이 인터페이스만 안다.
  - (리뷰 반영 m4) 지우는 동안에는 새 환경을 만들지 않는다(`GetAsync`·`CreateAsync`가 그 삭제를 기다린다).
  - (리뷰 반영 m5) 앱 자신의 폴더만 지운다: 이름이 `WebView2`, 드라이브 루트·사용자 프로필·알려진 폴더가 아니고 그것을 품지도 않음, 접합점·링크가 아님, 앱이 만들 때 둔 표식 `remoteview.owner`가 있음. 아니면 `NotDeleted`. 환경을 만들 때 WebView2 재정의 환경 변수가 있으면 이름만 Warning.
  - (재리뷰 2회차 m5) 이전 빌드 인정 규칙(`EBWebView`만 있으면 앱 것)은 없앴다 — 그것은 모든 WebView2 사용자 데이터 폴더의 모양이라 `REMOTEVIEW_DATA_DIR`·포터블 `data`가 다른 앱의 폴더를 가리키면 그 프로필을 지울 수 있었다. 표식은 앱이 방금 만든 폴더나 빈 폴더에만 쓴다. 내용이 있는데 표식이 없는 폴더(와 링크)는 그대로 쓰되(앱 안 세션은 동작) 앱 것으로 만들지 않으므로 지우기는 늘 `NotDeleted`다(Warning, 경로 없음). 지울 때는 표식 밖을 먼저 지우고 표식은 마지막에 폴더와 함께 지운다 — 도중에 실패해도 다음 시작 때 앱 폴더로 알아본다.
  - (리뷰 반영 M4·m3) 컨트롤 해제는 처리기를 하나씩 떼고(닫힌 브라우저의 예외를 삼킴) 마지막에 반드시 WPF 컨트롤 Dispose와 `ControlDisposed()`를 부른다. 브라우저를 만드는 중이면 그 둘을 시작이 끝난 뒤로 미룬다.
- 테스트 스위치(Debug 전용, 시작 로그 Warning): `REMOTEVIEW_TEST_GOOGLE_START=about:blank|signin-blocked|navigation-failed|window-close|external-scheme`, `REMOTEVIEW_TEST_ASSEMBLY_LOG=1`, `REMOTEVIEW_TEST_DEVTOOLS=1`(Debug에서 페이지의 F12가 DevTools를 연다), `REMOTEVIEW_TEST_WEBVIEW_HOLD=<해제 파일>`(브라우저를 만든 직후 시작을 멈춤 — 시작 중 탭 닫기 UI 테스트용). 시뮬레이션 컨트롤 `GoogleRemote/WebViewTestControl`은 Debug 전용 파일이고, 시작 멈춤은 `WebViewControl`의 `#if DEBUG` 블록이다.
- DI: `WebViewEnvironmentProvider`(싱글턴, `IInAppSignIn`으로도), `GoogleRemoteSessionFactory`가 그것과 `ISystemLauncher`를 받는다. 시작 때 `StartPendingClear()`(파일만, 백그라운드).

### 로그 규칙

- 장치 링크는 `GoogleRemoteLink.ShortId`(끝 8자)만 남긴다.
- 탐색은 호스트와 `GoogleRemotePage` 분류만 남긴다. URL 쿼리·조각에는 로그인 리디렉션의 일회용 코드가 있으므로 남기지 않는다.
- 클립보드 내용과 문서 제목은 남기지 않는다.
- (리뷰 반영 m2) `ConnectionCatalog.Load`가 버린 장치 링크는 Warning 한 줄로 남긴다. 개수(`CatalogLoadResult.DroppedDeviceLinkCount`)와 연결 id만 쓰고, 버린 링크는 정규화되지 않은 값이라 `ShortId`로도 줄이지 않는다(남기지 않는다).
- (2a 확정) 브라우저 실행 실패는 실행 파일 이름과 예외만 남긴다(.NET의 시작 실패 메시지에는 인수가 들어가지 않는다). `ISystemLauncher.OpenUrl`은 호스트만, 거부한 링크는 스킴만 남긴다. (리뷰 반영 A2) `OpenUrl`의 셸 실행이 실패하면 예외를 로그에 넘기지 않는다. 셸 실행 실패 메시지에는 FileName(URL 전체와 쿼리)이 들어가므로 예외 형식 이름과 `NativeErrorCode`/`HResult`만 남긴다.
- (리뷰 반영 A4) 클립보드를 이 프로세스가 가지고 있어 읽지 않을 때는 Debug "The clipboard is owned by this process; not read"만 남긴다. 빠른 연결의 세션 이름은 "Google 원격 · {ShortId}"다. `GoogleRemoteLoggingTests`가 빠른 연결·작업 공간·팩터리·브라우저 창 세션의 모든 경로에서 장치 id 전체·`/access/session`·쿼리·조각이 로그에 없음을 확인한다.
- (3단계 확정) 앱 안 세션은 탐색의 호스트와 분류(`GoogleRemotePage`), 권한의 종류와 요청한 호스트, 새 창의 호스트, 장치는 `…{ShortId}`만 남긴다. 컨트롤을 만들지 못한 예외는 형식 이름과 HRESULT만 남긴다(메시지에 로컬 경로가 들 수 있다). 사용자 데이터 폴더 경로는 남기지 않는다. `WebViewSessionTests.Logs_HaveNoAddressQueryOrFullDeviceId`가 확인한다.
- (리뷰 반영) 기본 브라우저로 넘기지 않고 버린 요청(M3)은 첫 번째의 이유 한 줄과 개수만 남긴다(주소 없음). 외부 앱 실행 거부(m7)는 스킴만, WebView2 재정의 환경 변수(m5)는 이름만, 탐색 판단 실패(m6)는 예외 형식 이름만 남긴다.

## 5B. 외부 접속 — Tailscale 연동 (M8 — 1a·1b단계 Core·Infrastructure, 2a–2c단계 App 구현)

근거는 [ADR-0007](adr/0007-vpn-external-access.md)(2026-12-21 승인)이고, 이름이 고정된 계약은 [plans/VPN.md](plans/VPN.md) §5다.

- 외부 접속은 사용자가 설치한 Tailscale이 맡는다. RemoteView는 지금의 RDP 세션으로 Tailscale 주소(`100.64.0.0/10`, `fd7a:115c:a1e0::/48`, `*.ts.net`)에 연결한다.
- 앱은 읽기만 하고 안내만 한다. 연결 모델·RDP 계층·저장 형식은 그대로다.

```text
설정 '외부 접속' ───────────┐
'Tailscale 기기' 모달 ──────┼──▶ ITailscaleStatus (App 싱글턴: single-flight, 짧은 캐시)
TailscaleSessionHints ─────┘           │
  ▲ SessionViewModel.SessionChanged    ▼
  │                              ITailscale (Core) ──▶ LocalTailscale (Infrastructure)
  │                                                     ├─ TailscaleInstallation: 서비스 키 `Tailscale`의 ImagePath → 폴더
  │                                                     ├─ IServiceStatusReader: SCM(P/Invoke) 서비스 상태
  │                                                     └─ IProcessRunner: <폴더>\tailscale.exe status --json (창 없음, 5초, 4M자)
  └── TailscaleDiagnosis.Diagnose (Core, 순수) ◀── TailscaleStatusParser (Core, 순수)
```

| 구성 요소 | 위치 | 역할 |
| --- | --- | --- |
| `TailscaleStatus`·`TailscaleDevice`·`TailscaleBackendState` | Core/Tailscale | 표시·연결에 쓰는 값만 담는다(상태, 이 PC, 피어의 이름·DNS 이름·IP·OS·온라인·만료·마지막 연결, MagicDNS 켬). 계정·키·`AuthURL`·엔드포인트는 없다. `ToString()`에 이름·주소가 없다 |
| `TailscaleStatusParser` | Core/Tailscale (순수) | `status --json` → 모델이다. 4M자·깊이 64 상한을 둔다. 모르는 필드는 무시하고 형식이 다르면 기본값으로 둔다. DNS 이름은 ASCII 레이블만 받는다 |
| `TailscaleAddress`, `TailscaleDiagnosis` | Core/Tailscale (순수) | 주소 판별·기기 찾기와, (호스트, 스냅샷, 연결 중/실패) → 안내 종류. 100.64.0.0/10 IPv4는 CGNAT와 겹치므로 'Tailscale 없음'·'기기 없음'을 내지 않는다 |
| `ITailscale`·`TailscaleSnapshot`, `IRemoteDesktopHostProbe` | Core/Abstractions | 확인(`CheckAsync`)과 앱 띄우기(`OpenApp`), 이 PC가 RDP를 받을 수 있는지(에디션·켜짐·포트) |
| `RemoteComponent.Tailscale` | Core/Abstractions | 설치 여부·버전은 기존 `IComponentProbe`가 감지한다(레지스트리·파일, 동기). Google 원격용 구성 요소 모달에는 행이 없다(plans/VPN.md D3) |
| `LocalTailscale` (+ internal `TailscaleInstallation`·`IServiceStatusReader`·`IProcessRunner`) | Infrastructure/Tailscale | 설치 없음·서비스 멈춤이면 실행하지 않는다. 실행 파일은 서비스 `ImagePath` 폴더나 `%ProgramFiles%\Tailscale`의 전체 경로만 쓴다(`PATH`·셸 없음). 인수는 `status --json` 고정이다. 시간 초과·취소면 프로세스 트리를 끝낸다 |
| `RemoteDesktopHostProbe` | Infrastructure/Components | `EditionID`·`ProductName`·빌드, `fDenyTSConnections`(정책 값 우선), RDP-Tcp `PortNumber`. 레지스트리만 읽는다 |
| `ITailscaleStatus` → `TailscaleStatusCache` | App/Services | 앱 하나의 창구(UI 스레드)다. 동시 요청을 실행 하나로 묶고, 연결 시작은 2초 안의 결과를 다시 쓴다. [Tailscale 열기]는 결과를 버린다 |
| `TailscaleSessionHints` | App/Sessions | Tailscale 주소인 RDP 세션의 상태 전이를 따라 진단을 `SessionViewModel.TailscaleHint`에 넣는다. 연결을 기다리게 하지 않는다. 진단은 UI 스레드 컨텍스트의 다음 차례에 시작한다(`Connect()` 뒤). 세대 번호로 늦게 온 결과를 버린다. 연결 중에 세운 안내를 그 시도의 실패 진단에 넘긴다 |
| `RemoteAccessSettingsViewModel`, `TailscaleDevicesViewModel` | App/ViewModels/Modals | 설정 '외부 접속'(VP-01·04)과 'Tailscale 기기' 모달(VP-02). Core 추상화만 안다(MVVM 경계) |

- **확인 시점**: 앱 시작 때·주기적으로는 하지 않는다. 확인하는 때는 아래뿐이다.
  - 설정 섹션을 처음 열 때와 [다시 확인]
  - 기기 모달을 열 때
  - Tailscale 주소인 RDP 세션이 Connecting이 될 때와 Network·Unknown 끊김으로 Error가 될 때
- **스레드**: `CheckAsync`는 레지스트리·SCM·프로세스를 스레드 풀에서 다룬다(COM 없음). 부르는 쪽(UI 스레드)은 await로 결과를 받는다. 캐시와 세션 안내는 UI 스레드에서만 돈다.
- **상태 화면**: 안내는 호스트가 아니라 상태 화면(WPF) 안의 안내 상자다(에어스페이스 규칙 그대로). 연결 중 화면은 막는 원인만, 오류 화면은 전부 보인다. 버튼 [Tailscale 열기]·[Tailscale 받기](사용자 결정 2026-12-21)·[외부 접속 준비]는 `ISessionActions`에 더한 세 멤버로 작업 공간이 실행한다. 버튼 순서와 주 버튼 규칙은 DESIGN-SYSTEM §2.7이다.
- **로그 규칙**(plans/VPN.md §5.6)
  - 남기는 것: 확인 한 줄(가용성·BackendState·기기 수·온라인 수·MagicDNS·ms), 실패 종류·종료 코드·출력 길이, 세션별 안내 종류
  - 남기지 않는 것: `status --json` 출력, 표준 오류, 기기 이름·DNS 이름·IP·tailnet·계정·`AuthURL`, 실행 파일 전체 경로
  - RDP 계층의 기존 "connecting to {Host}" 줄은 그대로다.
- **테스트 스위치**(Debug 전용, 시작 로그 Warning): `REMOTEVIEW_TEST_TAILSCALE=missing|service-stopped|stopped|needs-login|needs-approval|unreadable|<JSON 파일>`, `REMOTEVIEW_TEST_RDP_HOST=on|off|home|unknown`. UI 테스트는 기본으로 `missing`·`on`이다. 세부는 plans/VPN.md §5.7이다.
- **1단계 구현 확정 (2026-12-21, rv-core-dev)** — 이름은 plans/VPN.md §5.1–5.3 그대로다. 계약에 없던 것은 그 절의 '1단계 구현 확정'에 있다. 요점은 아래와 같다.
  - Core 모델은 값으로 비교한다. `TailscaleStatus.OnlinePeerCount`를 더했다. 모델의 `ToString()`에는 상태·개수·OS 종류("windows"·"other OS")만 있다.
  - 주소 판별은 엄격하다. IPv4는 표준 점 표기만, IPv6은 영역·대괄호 없이(호스트는 대괄호 허용) 받는다. DNS 이름은 ASCII 레이블만 받는다. 이 PC 자신의 주소로 연결하면 진단은 None이다.
  - `RemoteDesktopHostEdition`은 `Unknown`이 기본값(0)이다.
  - 실행기(`WindowsProcessRunner`)
    - 전체 경로만 받고, 표준 입력은 바로 닫는다.
    - 익명 파이프 읽기는 취소할 수 없다. 그래서 제한 시간·취소가 토큰 콜백에서 프로세스 트리를 끝내고, 파이프가 닫혀 읽기가 끝난다.
    - 트리를 끝낸 뒤 파이프를 최대 2초 기다리고, 그래도 남은 읽기는 버린다.
  - 서비스 상태는 `advapi32` `LibraryImport`(SC_MANAGER_CONNECT·SERVICE_QUERY_STATUS)로 읽는다. 쓰는 권한은 열지 않는다.
  - 로그는 확인마다 한 줄이다. 가용성·BackendState·기기 수·온라인 수·MagicDNS·ms, 또는 실패 종류·종료 코드·오류 코드·출력 길이만 남긴다.
- **2단계 구현 확정 (2026-12-21, rv-ui-dev)** — 이름은 plans/VPN.md §5.4–5.5 그대로다. 계약에 없던 것은 그 계획의 §5.5A에 있다. 요점은 아래와 같다.
  - DI(`AppServices`): `ITailscale` → `LocalTailscale`, `ITailscaleStatus` → `TailscaleStatusCache`, `IRemoteDesktopHostProbe` → `RemoteDesktopHostProbe`(모두 싱글턴)와 `TailscaleDevicesViewModel`(일시)이다. Debug 스위치가 켜지면 앞의 둘이 `TestTailscale`·`TestRemoteDesktopHostProbe`로 바뀐다. 컨테이너를 만들 때는 아무것도 확인하지 않는다.
  - 캐시는 세대 번호를 둔다. 공유 확인은 늘 `CancellationToken.None`으로 돌고, 요청의 토큰은 그 요청의 기다림만 멈춘다. `OpenApp()`은 세대를 올려 캐시와 그때 돌던 확인의 결과를 버린다.
  - 세션 안내: `SessionWorkspace`가 `Add`에서 `TailscaleSessionHints.Attach`, `Remove`에서 `Detach`를 부른다. 생성자 순서는 `(…, IKeyboardFocusState, ITailscaleStatus, ISystemLauncher, IClipboardText, TimeProvider, ILogger, UiThreadContext)`다. 판별은 `TailscaleSessionHints.IsTailscaleHost(host, invalidHostsToo)`이고, `.invalid` 별칭은 Tailscale 스위치가 켜져 있고 `missing`이 아닐 때만이다(`TestSwitches.TailscaleAliasesInvalidHosts`, Release는 늘 거짓).
  - [Tailscale 받기]·설정·기기 모달의 [다운로드 페이지]는 같은 도우미(`OfficialPage.OpenAsync`)를 쓴다. 브라우저로 열지 못하면 주소와 [주소 복사]가 있는 오류 모달(`MessageViewModel.ErrorWithCopy`)이고, 상태 화면에서는 그 세션의 창 위에 뜬다.
  - Windows 설정 페이지는 `ISystemLauncher.OpenSettingsPage(WindowsSettingsPage)`로만 연다. 페이지는 `ms-settings:remotedesktop`·`ms-settings:powersleep` 둘로 고정이고, 로그에는 페이지 이름만 남긴다.
  - 구성 요소 모달(Google 원격)은 `ComponentsViewModel.Shown`(WebView2·Edge·Chrome·CRD 호스트)만 감지한다. Tailscale 감지는 설정 '외부 접속'만 한다(리뷰 반영 m4 — 편집기·빠른 연결의 [Tailscale 기기]는 늘 보이고 감지하지 않는다. 없으면 기기 모달이 '없음'을 말한다).
- **리뷰 반영 (2026-12-21, M8 리뷰)** — 세부는 plans/VPN.md §5.8이다.
  - `TailscaleSessionHints`는 작업 공간의 UI 컨텍스트(`UiThreadContext`)를 받아 진단을 그 다음 차례로 민다. RDP 세션이 Connecting을 알린 뒤 `Connect()`를 부르므로, 이렇게 해야 캐시된 결과도 `Connect()` 뒤에 세운다(m1).
  - Core `TailscaleDiagnosis.Diagnose`가 `connectingHint`(이 시도의 연결 중 안내)를 받는다. 이 PC의 원인이었고 지금 켜져 있고 상대가 온라인이면 `TailscaleHint.NowRunning`이다(m2).
  - 설정·기기 모달은 상태 창구의 예외(취소 제외)를 '상태를 읽지 못함'으로 보인다(m3). 캐시의 나이는 단조 시계로 잰다(n1).
  - Infrastructure `IRegistryReader.GetString`은 REG_EXPAND_SZ를 펼치지 않는다(이 프로세스의 환경 변수가 경로를 정하지 못한다). Tailscale `ImagePath`에 `%`가 있으면 버리고 Program Files를 쓴다(n3). [Tailscale 열기]의 찾기는 파일 버전을 읽지 않는다(n4).

## 6. App 계층

### 6.1 셸과 모달

- `MainWindow`(WPF-UI FluentWindow)는 TitleBar 아래에 `Sidebar(왼쪽) | LayoutHost`를 둔다. 메인 창은 시스템 바탕(Mica)을 쓰지 않고 단색 바탕이다. Mica를 켜면 클라이언트 영역 전체가 DWM 유리 영역이 되어 GDI로 그리는 원격 화면 뒤로 바탕이 비치기 때문이다(DESIGN-SYSTEM §6, M0 V1). 모달 창은 Mica를 쓴다.
- `ShellViewModel`은 사이드바 명령, 세션 컬렉션, 레이아웃 상태, 활성 세션을 관리한다.
- `IDialogService.ShowModalAsync<TViewModel>()`는 `ScrimWindow`(딤 레이어, 소유자=메인)를 띄우고 `ModalWindow`(S/M/L)를 `ShowDialog`로 연다. 닫히면 ScrimWindow를 닫고 활성 세션으로 포커스를 돌려준다. 모달 본문 View는 DataTemplate으로 ViewModel 타입에 연결한다.
- **모달 소유자**(LY-07): `ShowModalAsync`는 `DialogOwner`를 받는다(기본값 = 메인 창, 아니면 분리 창 Id). 모달은 그 창 가운데에 뜨고 딤도 그 창에만 씌운다. 겹쳐 여는 모달은 지금처럼 아래 모달이 소유한다. ViewModel은 창 타입을 모르므로 소유자는 Id로만 전한다.
  - 사이드바의 명령은 메인 창이 소유한다.
  - 분리 창의 ⋯(세션 작업)와 Ctrl+.는 그 분리 창이 소유한다.
  - 상태 화면의 [편집]은 그 세션이 있는 창이 소유한다.
  - 세션 작업에서 고른 동작(연결 편집·저장)은 세션 작업 모달과 같은 소유자를 쓴다.
  - `ShowDialog`는 스레드의 모든 창을 비활성으로 만들므로, 모달이 열려 있는 동안에는 다른 창(메인·분리)에도 입력할 수 없다. 딤은 소유자 창에만 씌운다.

### 6.2 레이아웃 (자체 경량 구현, ADR-0003)

- 모델: `LayoutState { Preset: Tabs|Columns2|Rows2|OnePlusTwo|Grid2x2, Panes: [PaneState { Id, SessionIds(순서), ActiveSessionId }], FloatingWindows: [FloatingWindowState { Id, Pane: PaneState, Bounds: ScreenRect? }], MainActivePaneId, ActivePaneId, Ratios }`
- `LayoutService`(순수 로직, 단위 테스트 대상): `ApplyPreset`, `MoveSession(sessionId, paneId, index)`, `CloseSession`, 세션 분배 규칙을 담당한다. 분리 창(LY-07) 연산도 맡는다(아래 '분리 창').
  - 프리셋의 패널 수 N으로 바꿀 때는 기존 패널 순서(와 Pane Id)를 유지하고, **세션 이동(= RDP 창 재부모화)을 최소로 한다**(2026-12-18 리뷰 수정 U4). 프리셋 변경으로 세션이 움직이는 것은 아래 경우뿐이다.
    - **패널 수가 같으면** 배치를 그대로 두고 모양(행·열)만 바꾼다. 비어 있던 패널도 그대로 비어 있다. 예: [A, C, B] [] → 상하 = [A, C, B] [].
    - **패널 수가 줄면** 없어지는 패널의 세션만 마지막으로 남는 패널 끝에 순서대로 합친다. 남는 패널의 세션은 움직이지 않고, 비어 있는 패널을 다시 채우지도 않는다. 활성 패널이 사라지면 그 세션을 받은 패널이 활성이 되고 활성 세션은 그대로다.
    - **패널 수가 늘면** 새(빈) 패널에만 세션을 하나씩 채운다. 세션이 가장 많은(2개 이상) 패널에서, 그 패널의 활성 세션이 아닌 마지막 세션을 가져온다(나누자마자 여러 세션이 보이게). 기존 패널의 활성 세션과 이미 비어 있던 패널은 그대로 둔다. 가져올 것이 없으면 빈 패널 안내를 보여 준다.
  - Tabs 프리셋은 패널 수가 줄어드는 경우다. 모든 세션을 패널 하나에 순서대로 합치고 활성 세션을 유지한다.
  - 단위 테스트: 위 규칙을 무작위(고정 시드) 이동·활성화·프리셋 순서에서 확인하는 불변식 테스트(`LayoutServiceInvariantTests`)와 리뷰 재현 사례(`LayoutServiceTests`).
  - 새 세션은 활성 패널 끝에 열린다(`AddSession(sessionId, paneId = null)`). 앱 안 페이지가 새 창으로 연 CRD 장치만 패널을 지정한다: 그 페이지가 있는 패널(메인 또는 분리 창)의 끝이다(2026-12-24 재리뷰 N2). 빈 패널을 클릭하면 그 패널이 활성이 된다. 세션을 닫으면 같은 패널의 다음(없으면 이전) 탭이 보이고, 활성 패널이 비면 세션이 있는 다른 패널이 활성이 된다.
  - 뷰모델 쪽은 `SessionWorkspace`(세션 컬렉션, `PaneViewModel` 동기화, 열기·닫기 순서)가 맡는다. View는 `LayoutChanged`를 따라간다.
- `LayoutHost`(View): 프리셋별로 Grid 행/열과 GridSplitter를 구성한다. **PaneView 인스턴스는 Pane Id 단위로 재사용한다.**
- `PaneView`: 탭 줄 + `SessionStack`(Grid). 패널에 속한 SessionView를 모두 자식으로 유지하고 활성 세션만 Visible, 나머지는 Collapsed로 둔다. 따라서 탭을 바꿀 때 재부모화가 일어나지 않는다.
- `SessionView`: WindowsFormsHost(Child = RdpHostPanel) + 상태 화면(WPF). **세션당 하나이며 세션이 끝날 때까지 재생성하지 않는다.** `SessionViewRegistry`가 소유한다.
  - 상태 화면(연결 중·끊김·오류)이 보이는 동안 WindowsFormsHost는 Hidden이다(크기를 유지해 연결할 때 패널 크기를 쓴다). 둘은 겹치지 않는다.
  - 연결은 SessionView가 트리에 들어가 배치된 뒤(`DispatcherPriority.ApplicationIdle`) 시작한다. 그래서 호스트 핸들은 WindowsFormsHost 안에서 한 번만 만들어진다(파킹 창에서 만들어졌다가 옮겨지지 않는다).
  - 크기·DPI가 바뀌면 물리 픽셀(`ActualWidth × DpiScaleX`)과 배율(%)로 `UpdateDisplay`를 부른다. Collapsed 탭은 패널(SessionStack) 크기를 쓴다.
  - 닫을 때: `CloseAsync` → SessionStack에서 뺌 → `WindowsFormsHost.Child = null` + WindowsFormsHost Dispose → 세션 `Dispose`(RdpHostPanel을 정리한다).
- 패널 이동은 SessionView를 다른 SessionStack으로 옮기는 것이다. 이때 WindowsFormsHost의 HWND가 재부모화(SetParent)된다. **M0 V4에서 세션 유지 여부를 반드시 검증한다.**
- (M7, §5A — RDP·브라우저 창(A)은 2a 구현, 앱 안(B)은 3단계) SessionView는 세션 종류로 호스트를 고른다.
  - RDP: 지금처럼 WindowsFormsHost다. WindowsFormsHost는 RDP 세션일 때만 만든다.
  - Google 원격 앱 안(B): `IWebSessionView.HostElement`(WPF WebView2)를 담는 자리다(`Session.WebHost`). 상태 화면이 보이면 Hidden이다. (3단계 구현) 접근성 이름 "원격 화면: {제목}"도 이 요소에 단다. 닫을 때는 세션이 이미 Dispose한 컨트롤을 Root에서 빼기만 한다.
  - Google 원격 브라우저 창(A): 호스트가 없고 상태 화면(자리표시)만 있다.
  - 어느 경우든 SessionView는 세션당 하나이고 패널·창 사이를 옮기기만 한다. `SessionViewModel`은 하나이며 `IRemoteSession`을 갖고, 종류별 화면(`SessionScreen.External` 추가)과 동작만 나눈다. `SessionWorkspace`는 `ResolvedConnection.Protocol`로 세션 팩터리(RDP · Google 원격)를 고른다.

#### 분리 창 (LY-07, 2026-12-19, [plans/LY-07.md](plans/LY-07.md))

- **모델**: 메인 패널(프리셋)과 별도로 `FloatingWindows`가 있다. 분리 창마다 패널이 하나(탭 그룹)이고, 위치·크기(`ScreenRect`, 물리 픽셀)를 가진다. 위치·크기는 처음 열 위치이며, 창을 옮기면 `SetFloatingBounds`로 갱신한다(변경 이벤트 없음, LY-06 복원용).
  - 불변식: 모든 세션은 정확히 한 패널(메인 또는 분리 창)에 있다. 빈 분리 창은 없다(마지막 세션이 떠나면 자동으로 닫힌다). `MainActivePaneId`는 항상 메인 패널이다.
- **활성 패널 두 개**
  - `MainActivePaneId`: 메인 창의 활성 패널이다. 새 세션이 열리는 곳이고, 메인 창 제목·프리셋 변경·빈 패널의 강조 테두리가 따른다.
  - `ActivePaneId`: 마지막으로 활성화된 패널이며 분리 창일 수 있다. 활성 세션(`ActiveSessionId`)이 여기서 나온다. 사이드바의 세션 작업·전체 화면(과 그 단축키 Ctrl+.·F11), 탭의 강조 밑줄이 따른다. 메인 패널이면 `MainActivePaneId`와 같다.
- **연산**
  - `DetachSession(세션, 위치)`: 세션을 새 분리 창으로 옮기고 그 창을 활성으로 한다. 원래 분리 창이 비면 닫는다.
  - `MoveSession`: 창 사이(메인 ↔ 분리, 분리 ↔ 분리)에도 쓴다. 대상 패널이 활성이 된다.
  - `CloseFloating(창)`: 그 창의 세션을 순서대로 메인 활성 패널 끝에 붙이고, 그 창에서 보이던 세션을 보여 준다. 메인 활성 패널이 활성이 된다. 사용자가 분리 창을 닫거나(✕, Alt+F4) '메인 창으로 합치기'를 누를 때 쓴다.
  - `CloseAllFloating`: 레이아웃 모달의 '분리된 창 n개 모두 합치기'다. 활성 세션이 분리 창에 있었으면 메인 창에서 그 세션을 보여 준다.
  - `ApplyPreset`은 메인 패널만 바꾼다. 분리 창과 그 세션은 그대로다.
  - 활성 패널의 마지막 세션이 떠나면(닫기·이동·분리) 세션이 남은 다른 패널을 활성으로 한다. 메인 활성 패널이 비면 세션이 있는 다른 메인 패널이 메인 활성 패널이 된다.
- **뷰**
  - `FloatingWindowManager`(Views)가 `LayoutChanged`를 따라 분리 창 하나마다 `FloatingSessionWindow`를 만들고 닫는다. 창의 본문은 그 패널의 `PaneView`이고, 세션 뷰는 메인 창과 같은 `SyncSessions`로 옮긴다.
  - `PaneView.SyncSessions`는 세션 뷰를 어디서든 가져온다. 그래서 메인 창과 분리 창의 동기화 순서는 상관없다. 옮기는 동안 HwndHost는 잠깐 WPF의 보관 창에 붙었다가 새 창으로 재부모화된다. 같은 창 안의 패널 이동과 같은 방식이다.
  - **닫히는 최상위 창 안에 세션 뷰를 남기지 않는다.** 창이 파괴되면 자식 HWND(RDP 창)도 파괴된다.
    - 레이아웃에서 사라진 창: 먼저 `PaneView.Clear()`로 세션 뷰를 빼고, 숨긴 뒤 닫는다.
    - 사용자가 닫은 창: `Closing`에서 `CloseFloating`을 먼저 실행한다. 세션 뷰는 창이 파괴되기 전에 메인 창으로 옮겨진다.
  - 분리 창은 단색 바탕이다(`WindowBackdropType=None` + `RV.Color.Background`, M0 V1). `ThemeService`가 테마를 바꿀 때 분리 창에도 메인 창과 같은 처리(바탕 없음, 다크 모드 창 테두리)를 한다.
  - 원격 화면 클릭(`WM_PARENTNOTIFY`)은 분리 창도 받아 그 패널을 활성으로 한다.
  - 배율이 다른 모니터: 분리 창을 옮기거나 세션이 배율이 다른 창으로 들어가면 `SessionView.OnDpiChanged`·`SizeChanged`가 그 창 기준 물리 픽셀과 배율로 `UpdateDisplay`를 부른다(기존 경로). 전체 화면은 `Screen.FromControl`로 그 창의 모니터를 쓴다.

### 6.3 포커스·키보드

- 탭 활성화, 모달 닫힘, 레이아웃 변경 뒤에는 활성 세션에 포커스를 준다(`SessionFocusRestorer`, 배치가 끝난 뒤 Background 우선순위로). 원격 화면이 없으면 상태 화면의 첫 버튼에 준다. 메인 창이 활성이 아니면 포커스를 주지 않는다(다른 앱의 포커스를 빼앗지 않는다). 대신 창이 다시 활성화될 때 준다(아래 '대기 표시', 재리뷰 수정 M1).
- ActiveX는 연결될 때 스스로 포커스를 가져가지 않는다(`GrabFocusOnConnect`=false, 2026-12-18 리뷰 수정). 숨은 탭이나 다른 패널의 세션이 연결을 마칠 때 사용자가 입력하던 곳의 포커스를 빼앗지 않기 위해서다. 그래서 **활성 세션**이 LoggingOn·Connected가 되면(자동 재연결 뒤 Connected 포함) App이 아래 규칙으로 `FocusSession()`을 부른다.
  - 구현(리뷰 수정 U1, 재리뷰 수정 M1·m1): `SessionViewModel.Ready`(LoggingOn·Connected로 바뀜. `RemoteWasShown` = 그 전에도 원격 화면이 보이던 중이었는지) → `SessionWorkspace`가 다음 순서로 본다. 활성 세션(활성 패널의 선택 탭)이 아니거나 닫는 중이면 무시한다.
    1. 모달이 열려 있으면(`IDialogService.IsModalOpen`) 두고, 모달이 닫힐 때 포커스를 돌려준다.
    2. 메인 창이 비활성이면(다른 앱이 앞에 있음) 포커스를 가져오지 않는다. 원격 화면이 방금 연결 중 화면을 대신했으면(`RemoteWasShown`=false) **'활성화되면 포커스' 대기 표시**로 세션 Id를 기록한다. 이미 보이던 원격 화면(로그온 화면 → 바탕 화면, 자동 재연결)이면 기록하지 않는다. 사용자가 떠날 때 두었던 포커스를 돌아올 때 Windows가 되돌려 주기 때문이다.
    3. 어느 세션이든 원격 화면에 키보드 포커스가 있으면(`IKeyboardFocusState.FocusedSessionId`) 그대로 둔다. 이 세션이면 이미 포커스가 있으니 다시 주지 않고, 다른 세션이면 사용자가 거기에 입력하는 중이다.
    4. 이미 보이던 원격 화면이고(`RemoteWasShown`) 셸 컨트롤에 포커스가 있으면(`IKeyboardFocusState.ShellHasFocus`, 예: Ctrl+Alt+←/→ 뒤의 사이드바 버튼) 그대로 둔다. 로그온 화면이 처음 나타날 때는 셸 포커스를 보지 않는다. 연결을 연 사이드바 버튼이 포커스를 그대로 가지고 있는 경우가 있고, 로그온 화면에는 입력이 필요하기 때문이다(QA-24 4단계).
    5. 나머지는 `FocusRequested`를 낸다. 뷰 쪽 `SessionFocusRestorer`가 배치가 끝난 뒤 `FocusSession()`을 부른다.
  - 대기 표시(M1): 메인 창이 `Activated`되면 활성화 처리가 끝난 뒤(Background 우선순위: Windows의 포커스 복원과 창을 활성화한 클릭 처리가 먼저다) `SessionWorkspace.OnMainWindowActivated()`가 본다. 그 세션이 아직 활성 세션이고 원격 화면을 보여 주며(`ShowsRemote`) 닫는 중이 아니고, 모달이 없고, 어느 세션에도 포커스가 없으면 `FocusRequested`를 낸다. 대기 표시는 한 번 쓰면 사라진다. 모달이 열려 있거나 창이 다시 비활성이 됐으면 다음 활성화까지 남긴다. 사용자가 포커스를 직접 옮기면 지운다(탭 전환·이동, 패널·탭 줄·원격 화면 클릭 = `ActivatePane`). 포커스 요청(`RequestFocus`)도 모두 지운다. 마지막 요청이 이기고, 창이 비활성이라 그 요청을 실행하지 못하면 `SessionFocusRestorer`가 그때의 활성 세션을 다시 대기 표시로 남긴다(`DeferFocusUntilActivated`).
  - `IKeyboardFocusState`(App `Services`)는 뷰 계층의 `KeyboardFocusState`가 구현한다. 메인 창 활성 여부, Win32 키보드 포커스가 들어 있는 세션 호스트(`HostControl.ContainsFocus`), 셸 포커스(활성 메인 창 안의 보이는 WPF 컨트롤 중 세션 뷰 밖에 있는 것에 키보드 포커스가 있음. 창 자체는 셈하지 않는다)를 알려 준다.
- 원격 화면 창(`HostControl`)의 접근성 이름은 App이 리소스 문자열로 정한다: "원격 화면: {탭 제목}". 탭 제목이 바뀌면 따라 바뀐다(`SessionViewModel.HostAccessibleName` → `SessionView`).
- **창이 여럿일 때**(LY-07): 위 규칙의 '메인 창'은 '그 세션이 있는 창'으로 읽는다.
  - `IKeyboardFocusState.IsWindowActive(sessionId)`: 그 세션을 보여 주는 창(메인 또는 분리)이 활성 창인지 알려 준다.
  - 포커스를 줄 세션은 '자기 창의 활성 세션'이다. 메인 창은 메인 활성 패널의 선택 탭, 분리 창은 그 패널의 선택 탭이다.
  - 그 세션에 포커스를 줄 때 그 세션을 활성 세션으로도 만든다. 키보드가 가는 세션과 사이드바가 다루는 세션이 같아야 하기 때문이다.
  - 분리 창이 활성화되면(활성화 처리가 끝난 뒤 Background) 그 창의 세션이 활성 세션이 되고, 대기 표시를 확인한다.
  - 메인 창이 활성화되면 활성 세션은 바꾸지 않는다. 사이드바를 눌러도 분리 창의 세션을 다룰 수 있어야 하기 때문이다. 단, Windows가 키보드 포커스를 메인 창의 세션으로 되돌렸으면 그 세션이 활성이다. 그다음 대기 표시를 확인한다.
  - 대기 표시는 세션 Id 하나다. 그 세션의 창이 활성화될 때까지 남는다.
  - 셸 포커스(`ShellHasFocus`)는 활성 상태인 메인 창이나 분리 창의 세션 밖 컨트롤(사이드바, 탭 줄, 분리 창의 타이틀바 버튼)이다.
  - 세션의 포커스 해제 핫키(Ctrl+Alt+←/→)는 메인 창에서는 사이드바 첫 버튼으로, 분리 창에서는 그 창의 세션 작업(⋯) 버튼으로 포커스를 옮긴다. 전체 화면 연결 바의 최소화는 그 세션의 창을 최소화한다.
- 세션이 포커스를 가지고 있으면 WPF InputBinding이 동작하지 않는다. 그래서 ActiveX 포커스 해제 핫키(`OnFocusReleased`)를 처리하고, 사이드바 클릭으로도 세션에서 빠져나올 수 있게 한다.
- 원격 화면 클릭은 ActiveX HWND로 바로 가서 WPF가 모른다. 메인 창이 `WM_PARENTNOTIFY`(마우스 버튼 누름)를 받아 커서 아래 패널을 활성 패널로 바꾼다.
- (M7 — 브라우저 창(A)은 2a 구현, 앱 안(B)은 3단계) Google 원격
  - 앱 안 세션(B)은 위 규칙을 그대로 따른다(`Ready` = LoggingOn·Connected). 포커스 해제 핫키는 `AcceleratorKeyPressed`로 잡는다. 포커스 상태는 WebView2 컨트롤러의 `GotFocus`·`LostFocus`로 안다. (3단계 구현) 둘 다 WPF 컨트롤이 올려 주는 WPF `PreviewKeyDown`·`GotFocus`·`LostFocus`로 받는다(리플렉션 없음). `FocusSession`은 WPF 포커스를 웹 호스트에 주고, 컨트롤이 그 포커스를 브라우저로 넘긴다.
  - 브라우저 창 세션(A)은 원격 화면이 없으므로 `Ready`를 내지 않고 포커스를 요청하지 않는다. 외부 창의 포커스를 빼앗지 않는다. 모달이 닫힌 뒤에는 자리표시 화면의 첫 버튼(2026-12-21부터 [앱 안에서 다시 열기], 전에는 [창으로 이동])에 포커스가 간다.
  - (2026-12-21 리뷰 반영 n8) 사용자가 있던 탭(활성 세션)이 같은 자리의 새 Google 원격 세션으로 바뀌면(`SessionWorkspace.Recreate`) 옛 뷰와 함께 포커스가 사라진다. 작업 공간이 그 새 세션을 기억했다가 상태 화면의 버튼 줄이 나오면(자리표시·끝남·오류) `FocusRequested`를 한 번 낸다(`SessionFocusRestorer` → 첫 버튼). 원격 화면이 나오면 `Ready` 규칙을 따른다. 사용자가 포커스를 옮기거나(패널 클릭, 다른 포커스 요청) 세션이 닫히거나, 모달이 열려 있거나(모달이 닫힐 때 돌려준다) 어느 세션의 원격 화면에 키보드 포커스가 있으면 요청하지 않는다. 셸 포커스는 보지 않는다(처음 나타나는 원격 화면의 `Ready` 규칙과 같다). RDP 세션의 같은 자리 교체는 그대로다.
  - (2026-12-24 재리뷰 N1·N2, GR.md §9.7) 위 n8의 기억을 **'사용자가 기다리는 세션'**(`SessionWorkspace._awaited`, 늘 Google 원격, 하나)으로 넓혔다. 같은 자리의 새 세션(n8), 페이지가 새 창으로 연 장치의 새 탭, 그 장치를 이미 보여 주는 다른 창의 탭이 여기에 든다.
    - 기다리는 세션의 `Ready`와 상태 화면은 **가려진 탭**(자기 패널의 선택 탭이 아닌 세션)의 포커스를 보지 않는다. 새 탭이 덮은 페이지가 포커스를 붙잡고 있으면 키가 보이지 않는 페이지로 가기 때문이다. 화면에 보이는 세션의 포커스는 지금처럼 존중한다.
    - `Ready` 때 그 창이 비활성이면 대기 표시와 함께 남는다. 그 창이 다시 활성이 되면, Windows가 어느 세션에 포커스를 되돌렸든 기다리던 세션이 보인 채 포커스를 받는다.
    - 기다리는 세션이 아니면 규칙은 그대로다. RDP 세션(일괄 연결 포함)은 가려진 탭의 포커스도 지금처럼 존중한다.
    - 뷰: 가려진 페이지의 `GotFocus`는 사용자의 클릭이 아니므로 패널을 활성으로 하지 않는다(`PaneView`). `FocusedSessionId`는 화면에 보이는 세션을 먼저 답한다(`SessionViewRegistry`).
    - 메인 창 활성화: 분리 창의 페이지가 고른 장치의 탭이 메인 창에 있으면 `SessionWorkspace.ActivationRequested`로 메인 창이 앞으로 나온다. 다시 열기(SS-02)와 일괄 연결은 메인 창을 끌어오지 않는다(그대로).

## 7. 스레딩·수명·오류

- UI 스레드에서는 모든 ActiveX와 WPF 작업을 한다. 백그라운드에서는 파일 쓰기(UI 스레드에서 스냅샷을 만든 뒤 비동기로 쓴다), 가져오기 파싱, 포트 확인, Tailscale 확인(M8 — 레지스트리·SCM·`tailscale status --json` 프로세스, COM 없음, §5B)을 한다.
- mRemoteNG 가져오기(M4): `Open`·`TryUnlock`·`BuildPlan`은 백그라운드(`Task.Run`)에서 한 번에 하나씩 부른다. `BuildPlan`은 암호 해독을 코어 수만큼 병렬로 하고 `IProgress<ImportProgress>`(해독한 수/전체, 약 1%마다)로 알리며, `CancellationToken`이 취소되면 `OperationCanceledException`으로 끝난다(카탈로그는 바뀌지 않는다). 커밋(`AddImported`)과 저장 시작은 UI 스레드에서 한다. 모달을 닫으면 토큰을 취소하고 세션을 Dispose한다(키 재료 삭제).
- **UI 스레드 컨텍스트는 앱에 하나다**(리뷰 반영 A3, 2026-12-20). 컴포지션 루트(`AppServices.Build`, UI 스레드)가 `DispatcherSynchronizationContext(dispatcher, DispatcherPriority.Normal)`을 하나 만들어 `Services/UiThreadContext`(WPF 형식 없음)로 등록한다. 타이머 작업을 UI 스레드로 넘기는 곳(일괄 연결의 `SessionWorkspace`, 브라우저 창 추적의 `GoogleRemoteSessionFactory` → 세션)과, 상태 변경 알림 밖으로 일을 미루는 곳(Tailscale 세션 안내 — 작업 공간이 `TailscaleSessionHints`에 넘긴다, M8 리뷰 반영 m1)은 모두 생성자에서 이것을 받고 `SynchronizationContext.Current`를 읽지 않는다. 시작 코드(OnStartup)의 현재 컨텍스트는 모든 대기 작업을 앞지르는 Send 우선순위다. 이 컨텍스트는 그 대신 일반 UI 작업과 같은 Normal(먼저 들어온 순서)이다. WPF 우선순위는 Send > Normal > DataBind > Render > Input이므로 Normal로 게시한 작업도 기다리는 렌더·입력보다는 여전히 먼저 돈다. 그래서 뒤에 들어온 Send 작업 다음, 먼저 기다리던 입력 앞이다(`UiThreadContextTests`, 재리뷰 반영으로 설명을 바로잡음 — 동작은 그대로). 디스패처가 없는 스레드에서 만들면 컨텍스트가 없고(Warning 한 번), 일괄 연결은 시작을 거부하고 브라우저 창은 추적하지 않는다.
- 일괄 연결(M4 D7, 6a): `SessionWorkspace`가 대기열을 가진다(셸 수명이라 연결 목록을 닫아도 계속 연다). 첫 연결은 바로, 이후는 `TimeProvider` 타이머로 1초마다 하나씩 연다. 타이머는 스레드 풀에서 울리고, 앱의 UI 스레드 컨텍스트(위, 작업 공간이 생성자에서 받는다)로 넘겨 거기서 연다(COM 규칙). 컨텍스트가 없으면 `OpenSequentially`는 예외를 던진다(M4 리뷰 m4). 차례가 오면 그때 설정을 해석하고(`Resolve`), 그사이 지워진 연결은 건너뛰고, 이미 열린 연결은 그 탭만 보여 준다(기다리지 않음). 사용자가 연결 목록의 [중지](`CancelBatch`)를 누르거나 앱 종료가 시작되면 남은 것을 버린다. 버린 뒤 늦게 도착한 타이머 호출은 무시한다(다음 일괄 연결의 간격이 줄지 않게).
- 앱 종료 순서:
  1. 종료 확인을 받는다. 닫는 중인 탭만 남아 있으면 묻지 않는다. 질문 창을 띄우지 못하면 로그를 남기고 '예'로 본다(사용자가 창을 닫으려 했다).
  2. 이때부터 새 세션을 열지 않는다(`SessionWorkspace.Open`은 무시하고 로그만 남긴다). 사이드바 명령과 그 단축키, 빈 상태의 최근 연결은 비활성이 된다(`IsShuttingDown`, 재리뷰 수정 m2).
  3. 모든 세션에 RequestClose/Disconnect를 보낸다.
  4. OnDisconnected를 기다린다(세션당 최대 5초). 그때까지 오지 않았는데 컨트롤이 아직 연결되어 있으면 `Disconnect()`를 호출하고 최대 2초 더 기다린다.
  5. RdpAxHost를 UI 스레드에서 Dispose한다.
  6. 창을 닫고 로그를 플러시한다. 확인을 받은 뒤에는 세션 정리에서 예외가 나도 로그를 남기고 창을 닫는다(재리뷰 수정 m2). 닫기에 실패한 세션이 여럿이면 실패를 모두 로그에 남긴다.
  - 분리 창(LY-07): 1의 세션 수는 모든 창의 세션을 센다. 세션이 모두 정리되면 빈 분리 창은 레이아웃에서 사라져 닫힌다. 메인 창은 남은 분리 창을 모두 닫은 뒤에 닫는다. 분리 창의 ✕·Alt+F4는 앱을 끝내지 않고 그 창의 세션을 메인 창으로 돌려보낸다.
  - Google 원격(M7, (A)는 2a 구현): 1의 세션 수에 든다.
    - 브라우저 창 세션(A)은 추적한 창에만 `WM_CLOSE`를 보내고 기다리지 않는다. 추적하지 못한 창은 건드리지 않는다.
    - 앱 안 세션(B)은 about:blank로 보낸 뒤 WebView2 컨트롤을 UI 스레드에서 Dispose한다. (3단계 구현) about:blank는 최대 1초 기다리고, Dispose는 컨트롤의 이벤트 처리기 밖(UI 스레드의 다음 차례)에서 한다. (리뷰 반영 M1·M2) 앱 안 브라우저의 숨은 시작 창은 Closing을 취소하지만, 메인 창이 닫혀 `Application.Shutdown`이 시작되면 WPF가 그 취소를 무시하고 마지막에 닫는다(그때는 세션이 모두 정리된 뒤다, 종료 코드 0 확인).
    - 외부 창 추적 타이머는 스레드 풀에서 울리면 UI 스레드로 넘긴다(일괄 연결과 같은 `UiThreadContext`).
- 클립보드 읽기(GR-04, 리뷰 반영 A4): Google 원격 링크 제안을 위한 읽기는 UI 스레드 디스패처의 Background 우선순위로 미뤄 모달이 뜬 뒤에 한다. 클립보드 소유자 창이 이 프로세스의 것이면(RDP 클립보드 리디렉션의 지연 렌더링, 앱 자신의 복사) 읽지 않는다. 읽으면 UI 스레드가 서버 응답을 기다리기 때문이다.
- 닫기 추적(2026-12-18 리뷰 수정 U2): `SessionWorkspace`는 진행 중인 닫기를 세션별로 기록한다(`Dictionary<Guid, Task>`, 탭 닫기·설정이 바뀐 세션 교체·종료 모두). 종료(`CloseAllAsync`)는 새로 시작한 닫기와 이미 진행 중인 닫기를 함께 기다리고, 세션이 하나도 남지 않을 때까지 반복한다. 그래서 탭을 닫자마자 앱을 종료해도 그 세션의 Dispose가 끝난 뒤에 창이 닫힌다. 같은 탭을 다시 닫으면 진행 중인 닫기를 돌려준다. 닫기 관련 명령(Ctrl+W, 사이드바 세션 작업, 탭의 닫기)은 동시에 실행할 수 있어서, 한 탭이 연결 끊김을 기다리는 동안에도 다른 탭을 닫을 수 있다.
- 전역 예외(Dispatcher/AppDomain/TaskScheduler)는 로그에 남기고 사용자에게 알린다(모달). 세션 하나의 오류로 앱이 종료되면 안 된다.

## 8. 빌드 설정 (M1에서 생성)

- `Directory.Build.props`:
  - LangVersion latest, Nullable enable, ImplicitUsings enable
  - TreatWarningsAsErrors true (NuGet 취약점 경고 NU1901–NU1904만 경고로 유지)
  - EnforceCodeStyleInBuild true, AnalysisLevel latest
  - SatelliteResourceLanguages `ko;en`, Version
- `Directory.Packages.props`: 패키지 버전을 중앙에서 관리한다(ManagePackageVersionsCentrally).
- 솔루션 파일은 `RemoteView.slnx`다.
- App csproj:
  - UseWPF와 UseWindowsForms를 둘 다 켠다.
  - 전역 using에서 `System.Windows.Forms`와 `System.Drawing`을 제거한다(WPF 타입과 이름이 충돌한다).
  - app.manifest에 PerMonitorV2와 Windows 10/11 supportedOS를 넣는다.
- Rdp csproj: `lib/interop/MSTSCLib.dll`을 HintPath로 참조한다(EmbedInteropTypes=false, 출력 폴더에 복사). `dotnet build`는 COMReference를 지원하지 않기 때문에(MSB4803) 미리 생성한 인터롭을 쓴다.
- PlatformTarget은 x64다(ARM64는 P2).
- (M7 3단계, 2026-12-20) App이 `Microsoft.Web.WebView2` 1.0.4402.50을 참조한다(앱 안 방식(B), 실험). 버전은 `Directory.Packages.props`에서 관리하고 사유는 PROGRESS에 적었다. WebView2 형식은 `RemoteView.App.GoogleRemote` 밖에서 쓰지 않는다. App csproj의 타깃 두 개가 x64가 아닌 로더와 API 문서 XML을 출력에서 뺀다(배포 크기 약 1.03MB). 이 버전의 .NET 5+용 Wpf 어셈블리는 Windows SDK 투영(`Microsoft.Windows.SDK.NET`·`WinRT.Runtime`)을 참조하지만, 그 참조는 우리가 쓰지 않는 `WebView2CompositionControl` 계열에만 있다.
