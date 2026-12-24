# RemoteView — 작업 지침

Windows 원격 데스크톱(RDP)과 Google 원격 데스크톱을 여는 연결 관리자. mRemoteNG를 대체하는 것이 목표다.
핵심 가치: **가볍고 예쁜 UI** · 탭/분할 레이아웃 · mstsc와 동등한 RDP 기능(클립보드 등 전부).

> 이 파일은 매 세션 자동으로 로드된다. 상세 내용은 아래 문서에 있으니 여기로 복사하지 말고 링크를 따라가 읽는다.
> **작업 전에 [docs/PROGRESS.md](docs/PROGRESS.md)의 "현재 상태"를 먼저 확인한다.**

## 문서 지도

| 내용 | 위치 |
| --- | --- |
| 요구사항·기능 ID·수용 기준·열린 질문 | [docs/PRD.md](docs/PRD.md) |
| 구조·모듈·데이터 모델·세션 상태 머신 | [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) |
| 디자인 시스템 (셸·사이드바·모달·토큰) | [docs/DESIGN-SYSTEM.md](docs/DESIGN-SYSTEM.md) |
| mstsc 기능 ↔ 모델 ↔ ActiveX ↔ .rdp ↔ mRemoteNG | [docs/RDP-FEATURE-MATRIX.md](docs/RDP-FEATURE-MATRIX.md) |
| RDP ActiveX 호스팅 규칙·함정 | [docs/rdp/RDP-HOSTING-GUIDE.md](docs/rdp/RDP-HOSTING-GUIDE.md) |
| ActiveX API 원문 (자동 생성, 멤버 이름의 근거) | [docs/rdp/mstscax-api.md](docs/rdp/mstscax-api.md) |
| 마일스톤·작업 순서 | [docs/ROADMAP.md](docs/ROADMAP.md) |
| 현재 상태·작업 로그·사용자 결정 | [docs/PROGRESS.md](docs/PROGRESS.md) |
| 테스트 전략·수동 QA | [docs/TESTING.md](docs/TESTING.md) |
| 기술 결정 (ADR) | [docs/adr/](docs/adr/) |

## 사용자 확정 사항 (변경은 사용자만 할 수 있다)

- 지원 프로토콜은 **RDP**와 **Google 원격 데스크톱(Chrome Remote Desktop)** 두 가지다(2026-12-19 사용자 결정으로 Google 원격 추가 → [ADR-0006](docs/adr/0006-google-remote-desktop.md), [plans/GR.md](docs/plans/GR.md)). 그 밖의 프로토콜은 없다.
  - Google 원격은 **항상 앱 안(탭·분할·분리 창)** 에서 연다(2026-12-21 사용자 결정).
    - 앱 안 웹 엔진(WebView2)이 Google 로그인 페이지를 보여 주고, 한 번 로그인하면 저장된다.
    - 바깥 브라우저 창은 세션 작업의 '브라우저로 열기'(비상용)로만 남긴다. 앱이 그쪽으로 유도하지 않는다.
    - 필요한 구성 요소(WebView2 런타임 등)가 없으면 다운로드 링크를 안내한다.
- 외부(집 두 곳 사이) 접속은 **VPN 형식**으로 한다. VPN으로 PC들을 묶고 지금의 RDP로 접속한다(2026-12-21 사용자 결정 → [ADR-0007](docs/adr/0007-vpn-external-access.md), [plans/VPN.md](docs/plans/VPN.md)). Parsec형 자체 스트리밍은 지금 범위가 아니다. VPN은 Tailscale을 쓰고(사용자 선택), Tailscale이 없으면 공식 다운로드 링크를 안내한다.
- 셸은 **왼쪽 사이드바(아이콘 버튼만)** 와 세션 영역으로 구성한다. 모든 제어 UI는 **모달 창**으로 연다 → [ADR-0005](docs/adr/0005-sidebar-and-modal-shell.md)
- 원격 화면은 **탭**으로도, **화면 분할**로도 볼 수 있고 언제든 서로 전환한다(분할 ↔ 탭으로 합치기).
- 기본 연결 정보는 사용자가 입력한다. 복사/붙여넣기 등 mstsc의 기능을 동등하게 제공한다.
- 개발 착수: 2026-12-18 사용자 지시. 범위와 순서는 [docs/ROADMAP.md](docs/ROADMAP.md)와 [docs/plans/](docs/plans/)를 따른다.

## 기술 스택 (ADR-0001~0005)

- .NET 10 (LTS), C# latest — `net10.0-windows` (Core만 `net10.0`), x64
- WPF + MVVM(CommunityToolkit.Mvvm) + Microsoft.Extensions.DependencyInjection, 로깅은 Serilog(파일)
- UI 스타일: WPF-UI (Fluent) + 자체 디자인 토큰. RDP 세션을 담는 창(메인 창, 분리 창)은 단색 배경을 쓴다. Mica를 켜면 원격 화면 영역이 투명해져 바탕이 비친다(2026-12-19 측정으로 확정, M0 V1). 모달은 Mica를 쓴다.
- 레이아웃: **자체 경량 분할/탭** (AvalonDock 미사용)
- RDP: Windows 내장 ActiveX(mstscax.dll)를 직접 호스팅한다. 자체 `AxHost` → `WindowsFormsHost` 구조이며, 서드파티 RDP 래퍼와 네이티브 후킹은 쓰지 않는다.
- Google 원격([ADR-0006](docs/adr/0006-google-remote-desktop.md)): 공개 웹 클라이언트(remotedesktop.google.com)만 쓴다. 세션은 WebView2(`Microsoft.Web.WebView2`)로 앱 안에서 연다. 비상용 '브라우저로 열기'만 사용자의 Edge·Chrome을 `--app=` 창으로 띄운다. WebView2 형식은 `RemoteView.App.GoogleRemote` 밖으로 노출하지 않는다.
- 외부 접속([ADR-0007](docs/adr/0007-vpn-external-access.md)): 사용자가 설치한 Tailscale을 쓰고, 자체 VPN은 만들지 않는다. 앱은 읽기 전용 `tailscale.exe status --json`과 Tailscale 앱 실행만 한다. 상태를 바꾸는 명령(up/down/login)·인증 키·로그인 정보는 다루지 않는다.
- 저장: JSON + DPAPI(CurrentUser) / 테스트: xUnit v3, FlaUI(UI 스모크·스냅샷)

## 솔루션 구조 (M1에서 생성)

```text
src/RemoteView.Core            순수 도메인·추상화 (UI·COM·Win32·파일 IO 금지)
src/RemoteView.Infrastructure  저장소, DPAPI, 가져오기/내보내기, 로깅 구성
src/RemoteView.Rdp             RDP ActiveX 호스팅 (MSTSCLib 타입은 이 프로젝트 밖으로 노출 금지)
src/RemoteView.App             WPF 셸·사이드바·모달·레이아웃·뷰/뷰모델·테마, Google 원격 세션(GoogleRemote/)
tests/RemoteView.*.Tests       프로젝트별 단위 테스트, tests/RemoteView.UiTests (FlaUI)
lib/interop/MSTSCLib.dll       scripts/rdp-typelib.ps1 -Mode Interop 으로 생성 (커밋)
```

의존 방향: App → Rdp/Infrastructure → Core. 역방향·순환 금지.

## 명령어

| 목적 | 명령 |
| --- | --- |
| 검증 (빌드 + 단위 테스트) | `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1` |
| 전체 검증 (+ 포맷 + UI 스모크·스냅샷) | `… scripts/verify.ps1 -Mode Full` |
| 특정 테스트 | `… scripts/verify.ps1 -Filter "FullyQualifiedName~Inheritance"` |
| 앱 실행 | `dotnet run --project src/RemoteView.App` |
| ActiveX API 덤프 재생성 | `… scripts/rdp-typelib.ps1 -Mode Dump` |
| 인터롭 어셈블리 생성 | `… scripts/rdp-typelib.ps1 -Mode Interop` |

빌드와 테스트는 verify.ps1을 거쳐 실행한다. 이 스크립트는 로그온 세션 단위 뮤텍스(`Local\RemoteView.Verify`)로 동시 검증을 직렬화하고 도구 출력을 영어로 고정한다. `-Filter`는 단위 테스트와 UI 테스트 모두에 적용된다. UI 테스트는 잠기지 않은 데스크톱이 필요하다(잠금 화면이면 즉시 실패를 알린다).

## 작업 흐름 (하네스)

- 기능 구현: `/rv-feature <M0..M8 | 기능ID>` — 계획→구현→테스트→리뷰→기록 순으로 진행한다. 인자 없이 실행하면 현재 상태와 다음 작업만 제안한다.
- 에이전트: `rv-architect`(계획·ADR) · `rv-core-dev`(Core/Infrastructure) · `rv-rdp-dev`(Rdp) · `rv-ui-dev`(App) · `rv-tester`(테스트·검증) · `rv-reviewer`(리뷰, 읽기 전용)
- 보조 스킬: `/rv-verify`(검증·진단), `/rv-rdp-setting`(RDP 옵션 추가 절차), `/rv-ui`(UI 구현 규칙)
- 코드를 수정하는 서브에이전트는 **포그라운드에서 순차로만** 실행한다. 빌드 충돌과 Stop 훅 오탐을 막기 위해서다. 병렬 실행은 읽기 전용 작업에만 쓴다.

## 완료 정의 (DoD)

1. `verify.ps1` 통과 (경고=오류)
2. 각 수용 기준에 자동 테스트 또는 docs/TESTING.md의 수동 QA 항목이 대응한다
3. rv-reviewer의 Blocker/Major 지적을 해결했다
4. PROGRESS.md 로그, ROADMAP 체크, (해당 시) RDP-FEATURE-MATRIX 상태를 갱신했다
5. 실 RDP 서버가 필요한 확인은 "사용자 확인 필요"로 보고한다. 검증하지 않은 것을 완료라고 하지 않는다

## 절대 규칙

1. **비밀 정보** — 암호를 평문으로 저장·로그·예외 메시지·테스트 데이터·커밋에 남기지 않는다. 저장은 `ICredentialProtector`(DPAPI)로만 한다. Google 계정 암호·2단계 인증 코드·CRD PIN은 앱이 받지도 저장하지도 않는다(Google 페이지에서만 입력). 로그에는 장치 링크 전체·URL 쿼리·클립보드 내용을 남기지 않는다.
2. **COM 스레드** — RDP ActiveX는 UI(STA) 스레드에서만 생성·호출·해제한다. `Task.Run`이나 백그라운드 스레드에서 COM을 호출하지 않는다.
3. **에어스페이스** — 세션(HWND) 위에 WPF 요소를 겹치지 않는다. 제어 UI는 모달 창(별도 Window)으로, 알림은 세션 밖 영역에 둔다. WPF-UI ContentDialog/Snackbar 같은 창 내부 오버레이는 쓰지 않는다.
4. **세션 보존** — 탭 전환·패널 이동·레이아웃 변경 때 RDP 컨트롤을 재생성하지 않는다(재생성하면 연결이 끊긴다). 세션 뷰는 숨기거나 다시 붙이기만 한다.
5. **연결 전 설정** — 연결 후에 바꿀 수 없는 속성은 `Connect()` 전에 모두 적용한다.
6. **API 근거** — ActiveX 멤버 이름·타입은 docs/rdp/mstscax-api.md에서 확인한 것만 쓴다. 추측하지 않는다.
7. **MVVM 경계** — ViewModel은 WPF 컨트롤·WinForms·MSTSCLib·WebView2 타입을 참조하지 않는다. View code-behind는 호스팅 브리지·포커스 처리처럼 불가피한 경우에만 쓴다.
8. **디자인** — 색·폰트·간격·모서리는 토큰 리소스만 사용한다(하드코딩 금지). UI 문자열은 리소스로 관리한다(한국어 기본). 모든 기능은 사이드바 → 모달 경로로 접근할 수 있어야 한다.
9. **가벼움** — 새 NuGet 패키지는 꼭 필요할 때만 추가하고, 이유를 PROGRESS.md(또는 ADR)에 적는다. 무거운 UI 프레임워크·도킹 라이브러리·RDP 래퍼는 추가하지 않는다. 웹 엔진은 시스템 WebView2 런타임만 쓴다(CEF·Electron처럼 브라우저를 묶어 넣지 않는다). FluentAssertions v8+(상용 라이선스)도 쓰지 않는다.
10. **문서 우선** — 요구사항이 바뀌면 PRD.md를, 구조가 바뀌면 ARCHITECTURE.md/ADR을 먼저 고친 뒤 코드를 고친다.
11. **스크립트** — `.ps1`은 UTF-8 **BOM**으로 저장한다(Windows PowerShell 5.1 호환). 콘솔 출력 메시지는 영어로 쓴다.

## 검증 훅

- `.claude/hooks/stop-verify.ps1`(Stop 훅): 마지막 검증 이후 src/·tests/·빌드 파일이 바뀌었으면 verify.ps1을 실행한다. 실패하면 종료를 막는다. 연속 3회까지 막고, 그 뒤에는 경고만 남긴다.
- 사용자가 명시적으로 "검증 없이 멈추라"고 한 경우에만 `.claude/state/skip-verify` 파일을 만든다. 이 파일은 한 번 쓰이면 사라진다.
- 코드를 고치는 서브에이전트를 백그라운드로 돌려야 할 때(예: SendMessage로 이어서 작업시키기)는 시작 전에 `.claude/state/agent-running` 표시 파일을 만들고, 완료 보고를 받으면 지운다. 표시가 있는 동안 Stop 훅은 검증을 미룬다(동시 빌드 충돌 방지). 6시간이 지난 표시는 무시된다.

## 언어

사용자 응답·문서·UI 문자열은 한국어로 쓴다. 코드 식별자·로그·스크립트 출력은 영어로 쓴다.
