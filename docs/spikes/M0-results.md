# M0 기술 검증 결과

- 작성: 2026-12-18 (MVP 2단계, rv-rdp-dev)
- 범위: [ROADMAP M0](../ROADMAP.md)의 검증 항목. 테스트용 RDP 서버가 없으므로 **이 PC에서 확인할 수 있는 것만** 확인했다. 연결은 존재하지 않는 호스트 `rv-smoke.invalid`(RFC 6761, 항상 이름 확인 실패)로만 했고, 이 PC(localhost, 127.x, PC 이름)로는 연결하지 않았다.
- 환경: Windows 11 Pro 10.0.26300, mstscax.dll **10.0.26100.10248**(바이너리 버전. 파일의 버전 문자열은 10.0.26100.8875, 컨트롤 `Version` 속성은 "10.0.26100"), .NET 10.0.11 x64, 한국어 OS
- 재현: `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1 -Mode Full`
  - `tests/RemoteView.Rdp.Tests/RdpSmokeTests.cs`(Category=UI, 실제 ActiveX 8개)
  - 관찰값은 `artifacts/logs/rdp-smoke.log`에 남는다
- 구현 반영 위치: [RDP-HOSTING-GUIDE](../rdp/RDP-HOSTING-GUIDE.md)의 "확인됨(2026-12-18)" 항목

## 1. ROADMAP 검증 항목

상태: ✔ 로컬 확인 · ◐ 일부 로컬 확인 · ⏳ 다음 단계에서 로컬 확인 예정 · 👤 사용자 QA 필요(실 서버)

| # | 검증 항목 | 상태 | 결과 / 남은 확인 |
| --- | --- | --- | --- |
| V1 | FluentWindow(Mica) 안 WindowsFormsHost에서 세션 렌더링 | ☑ | 3단계: FluentWindow(Mica) 셸·세션 영역 컨테이너. 4단계: FluentWindow 안 WindowsFormsHost(Child = RdpHostPanel)를 배치하고 연결 시도·오류 화면까지 확인(`SessionLayoutTests`, 스냅샷 `sessions-*`). **리뷰 수정 U7(2026-12-18): 메인 창의 Mica를 끄고 단색 바탕으로 바꿨다.** 2026-12-19 측정(§1.1): Mica면 검정 호스트 패널이 라이트·다크 모두 완전히 투명(호스트 영역 = 창 바탕 RGB 243/32), 바탕 없음이면 RGB(0, 0, 0)으로 불투명 → Mica 끔 확정. 연결된 원격 화면 렌더링은 사용자 QA(QA-28) **실서버(2026-12-19, 원격 Windows 10, 앱 종단 간 `RealServerTests`):** 원격 바탕화면이 단계마다 그려짐(색 3,700–4,800종, 단색·투명 아님) |
| V2 | 클립보드 텍스트·이미지·파일 양방향 | 👤 | `RedirectClipboard` 적용은 확인(설정 실패 없음). 실제 동작은 QA-01–03 |
| V3 | 탭 전환(Visibility) 중 세션 유지 | ◐ 👤 | 2026-12-18 로컬(`SessionLayoutTests`): 세션 2개를 탭 전환(Ctrl+Tab)·프리셋 5종 순환 동안 **"Rdp host handle created" 2회, "destroyed" 0회** — 호스트 핸들이 재생성되지 않음. 세션은 `rv-smoke.invalid`(연결 실패 상태)라 연결 유지는 QA-11 |
| V4 | 패널 간 이동(재부모화) 후 세션 유지 | ☑ | 2026-12-18 로컬: 세션 작업 모달로 다른 패널 이동, 탭을 빈 패널로 드래그(SessionView를 다른 SessionStack으로 옮김 = WindowsFormsHost HWND 재부모화) 뒤에도 핸들 생성 로그 2회·파괴 0회. 연결된 세션의 유지는 QA-11. **실서버(2026-12-19, 원격 Windows 10, 앱 종단 간 `RealServerTests`):** 로그인한 세션을 다른 패널로 이동·분리 창으로 분리·합치기·다시 분리·분리 창 닫기 → 매 단계 연결됨, 호스트 생성 1/파괴 0, 끊김·재연결 로그 없음. Rdp 계층(RdpRealServerTests)에서도 다른 최상위 창으로 SetParent 후 복귀까지 연결 유지 |
| V5 | 프리셋 변경 중 세션 유지 + 동적 해상도 갱신 | ☑ | 디바운스(300ms)와 UpdateSessionDisplaySettings → Reconnect(w,h) → SmartSizing 대체 순서를 가짜 컨트롤 단위 테스트로 확인. 로그인 전에는 세 API 모두 쓸 수 없음을 확인(E_UNEXPECTED / controlReconnectBlocked). 실제 해상도 변경은 QA-10·11. **실서버(2026-12-19, 원격 Windows 10, 앱 종단 간 `RealServerTests`):** 프리셋 Tabs→Columns2→Grid2x2→OnePlusTwo→Tabs 동안 연결 유지, 원격 해상도가 패널 크기를 따라감(1230×735 → 614×735 → 614×350 …), 창 크기 변경 1280×800→1040×680에 원격 990×615 |
| V6 | 모달·딤 레이어 후 세션 유지와 포커스 복귀 | ◐ 👤 | 3단계: 모달과 딤 레이어 흐름(`ShellSmokeTests`). 4단계(2026-12-18 로컬): 세션이 열린 채 레이아웃·세션 작업·연결 목록·설정 모달을 열고 닫아도 핸들 재생성 없음. 모달이 닫히면 `SessionFocusRestorer`가 활성 세션에 포커스를 준다 — 오류 화면이면 [다시 연결] 버튼에 포커스가 가는 것을 UI 테스트로 확인. 연결된 세션의 `FocusSession()` 복귀는 QA-11. **실서버(2026-12-19, 원격 Windows 10, 앱 종단 간 `RealServerTests`):** 연결된 세션으로 연결 목록·설정 모달을 열고 닫아도 연결 유지(포커스 복귀는 사용자 QA-24) |
| V7 | 한 번도 표시되지 않은 패널에서 연결 | ✔ | `CreateControl()`은 보이지 않는 컨트롤에서 아무것도 하지 않는다. `Handle`을 강제로 만들면 한 번도 표시되지 않은 폼 안의 패널, 부모가 없는 패널(파킹 창) 모두 ActiveX 생성·연결·이벤트가 정상(스모크 2개). **WPF(2026-12-18)**: 상태 화면이 보이는 동안 Hidden인 WindowsFormsHost 안에서 연결을 시작해도 ActiveX 생성·OnConnecting·OnDisconnected(260)가 정상이다(`SessionLayoutTests`, 세션 3개). 연결은 SessionView가 배치된 뒤(ApplicationIdle) 시작하므로 호스트 핸들은 파킹 창이 아니라 WindowsFormsHost 안에서 한 번만 만들어진다 |
| V8 | 전체 화면 진입/해제 후 원래 패널로 복귀 | 👤 | 구현 완료(이벤트로 IsFullScreen 갱신, 해제 시 포커스·해상도 1회 갱신). 연결 전 `FullScreen=true`는 무시됨을 확인. 리뷰 수정(2026-12-18): 진입 시 동적 해상도면 원격 해상도를 그 모니터의 물리 크기·배율로 맞춘다(`Screen.FromControl` + `DeviceDpi`, 이 PC에서 1920×1080·100%를 읽음). 실제 동작은 QA-08 |
| V9 | 포커스: 클릭 진입, Ctrl+Alt+←/→ 해제, 사이드바로 빠져나옴 | ◐ 👤 | **Windows 11 22H2부터 `AllowAxToContainerEvents` 기본값이 false라 OnFocusReleased가 오지 않는다**(Learn). 연결 전 true로 설정(쓰기 성공 확인). 핫키 기본값 VK_LEFT/VK_RIGHT(37/39) 확인. 실제 해제 동작은 사용자 QA |
| V10 | Ctrl+Alt+Del 전송 방식 | ◐ 👤 | `SendKeys`(스캔 코드, 키 하나씩) 구현. 연결 전 호출은 E_FAIL. 원격 전달 여부는 사용자 QA, 안 되면 Ctrl+Alt+End 안내로 바꾼다 |
| V11 | 배율이 다른 모니터로 옮길 때 표시와 해상도 | ◐ 👤 | `DesktopScaleFactor`/`DeviceScaleFactor` 키 존재와 읽기·쓰기(VT_UI4, 기본 0) 확인, 배율 계산 단위 테스트. 실제 반영은 QA-17 |
| V12 | 세션 3개 연결 상태에서 앱 종료 시 크래시 없음 | ◐ 👤 | 종료 흐름(RequestClose → WaitForEvents → OnConfirmClose(허용) → **컨트롤이 스스로 끊음** → OnDisconnected(1, LocalUser) → 정리. 2026-12-19 실서버에서 확인하고 수정: 예전에는 확인 직후 Disconnect를 불러 E_FAIL이 났고 이벤트 전에 해제했다. 시간 초과 시 컨트롤이 아직 연결되어 있으면 Disconnect 후 2초 더 기다린 뒤 정리 — 리뷰 수정 2026-12-18)을 단위 테스트로, 연결 중 종료를 스모크로 확인. 4단계(2026-12-18 로컬): 세션 2개(오류 상태)에서 창 닫기 → "활성 세션 2개를 닫고 종료할까요?" → 확인 → CloseAsync → 분리 → Dispose("destroyed" 로그가 세션 수만큼) → "RemoteView stopped (exit code 0)", 크래시 없음. 연결된 세션 3개는 QA-18. **실서버(2026-12-19, 원격 Windows 10, 앱 종단 간 `RealServerTests`):** 로그인한 세션 1개로 앱 종료 → 확인 → OnDisconnected 사유 1(LocalUser) → 정리 → 종료 코드 0 |
| V13 | 끊김 사유별 discReason과 GetErrorDescription 수집 | ◐ 👤 | **없는 호스트: discReason 260, 확장 0, Kind Network, 문구 있음**(스모크). 코드별 OS 문구는 §3. 잘못된 암호·네트워크 차단은 QA-12 |
| V14 | 세션당 메모리, 앱 유휴 메모리, 시작 시간 | ◐ | ActiveX 생성 첫 회 약 60ms·이후 약 13ms, **첫 `Connect()` 호출이 UI 스레드를 0.8–2초 막음**(이후 35–70ms). 메모리와 앱 시작 시간은 App이 생긴 뒤(4단계/M6, QA-19) |

### 1.1 V1 — Mica 위 WindowsFormsHost가 비쳐 보이는가 (리뷰 수정 U7, 2026-12-18, rv-ui-dev)

- 위험: Mica는 DWM 프레임을 클라이언트 영역 전체로 넓힌다. 유리 영역에서 DWM은 창 픽셀의 알파로 바탕과 섞는데, GDI는 알파를 0으로 쓴다. 그래서 WindowsFormsHost 안의 GDI 자식 창(호스트 패널·원격 화면)은 검정이 완전히 투명해지고 나머지 색은 바탕과 더해져 바랜다.
- 코드 근거: WPF-UI 4.3.0(SourceLink 커밋 `153baad`) `FluentWindow.SetWindowChrome`은 `WindowBackdropType`이 None이 아니면 `GlassFrameThickness = -1`(클라이언트 영역 전체가 유리), None이면 `0.00001`(WPF `WindowChrome`이 올림해 가장자리 1px만 유리)이다. Mica일 때 WPF-UI는 창 `Background`와 `CompositionTarget.BackgroundColor`도 투명으로 바꾼다. 또 `ApplicationThemeManager.Apply`·`SystemThemeWatcher`는 테마를 바꿀 때마다 메인 창과 그 소유 창에 넘겨받은 바탕(기본 Mica)을 다시 적용한다.
- 확인 방법(UI 테스트 `HostRenderingTests`): `REMOTEVIEW_TEST_HOST_PROBE=1`이면 세션이 연결하지 않고(Idle) 상태 화면 대신 호스트 패널(`RdpHostPanel.BackColor` = 검정, GDI)을 보여 준다. 접근성 이름 "원격 화면: rv-smoke.invalid"로 호스트를 찾고(실제 앱에서 찾는 것까지 확인), 그 영역을 화면 캡처해 채널 최댓값이 12 이하(검정)인지 본다. 라이트·다크 모두, 비교용으로 사이드바 빈 곳(창 바탕)도 잰다. 결과는 `artifacts/logs/host-probe-<테마>.txt`.
- 결정: 메인 창은 `WindowBackdropType=None` + 루트 Grid `RV.Color.Background`. 모달은 Mica를 유지한다(세션이 없다). `ThemeService`는 테마를 적용할 때마다 메인 창은 바탕 없음, 열린 모달은 각자의 Mica로 다시 맞춘다(시스템 테마 변경은 WPF-UI 처리가 끝난 뒤 Background 우선순위로). DESIGN-SYSTEM §2·§4.1·§6, PRD SH-04에 반영했다.
- 판정 기준(사용자 결정): Mica를 켠 상태에서 라이트·다크 **모두** 호스트 영역이 불투명(채널 최댓값 12 이하)이면 메인 창 Mica를 다시 켠다. 하나라도 비치면 끈 상태를 유지한다. 2026-12-18에는 두 번 모두 데스크톱이 잠겨(21시 20분경 – 22시 16분 이후, 22시 39분 – 23시 9분) 캡처가 단색 검정이라 재지 못했고, 위 코드 근거로 결정을 먼저 적용했다.
- 측정(2026-12-19 09시 12분 – 09시 15분, rv-ui-dev, 잠금 해제 상태): 1920×1080·100% 모니터(창은 보조 모니터), Windows 투명 효과 켬(Mica가 실제로 적용되는 조건). Mica 구성은 `MainWindow.xaml`의 `WindowBackdropType`과 `ThemeService.MainBackdrop`을 임시로 Mica로 바꿔 `verify.ps1 -Mode Full -Filter "FullyQualifiedName~HostRendering"`로 쟀다. 바탕 없음(현재 구성)은 이어서 실행한 `verify.ps1 -Mode Full`의 같은 테스트 값이다. 호스트 영역은 물리 픽셀 1215×719(가장자리 8px 제외)에서 1,089점, 창 바탕은 사이드바 빈 곳 32×40에서 1,280점을 쟀다.

  | 메인 창 바탕 | 테마 | 호스트 영역 평균 RGB (채널 최소–최대) | 창 바탕(사이드바) | 판정 |
  | --- | --- | --- | --- | --- |
  | Mica (임시) | 라이트 | (243, 243, 243) (243–243) | (243, 243, 243) | **비침** — 테스트 실패 |
  | Mica (임시) | 다크 | (32, 32, 32) (32–32) | (32, 32, 32) | **비침** — 테스트 실패 |
  | 없음 (현재) | 라이트 | (0, 0, 0) (0–0) | (243, 243, 243) | 불투명 — 통과 |
  | 없음 (현재) | 다크 | (0, 0, 0) (0–0) | (32, 32, 32) | 불투명 — 통과 |

  - Mica에서는 검정 호스트 패널(GDI)이 **완전히 투명**했다. 호스트 영역은 사이드바의 창 바탕과 같은 값이고, 그 자리 WPF 레이어의 색(세션 영역 #F9F9F9/#252525, 패널 #FFFFFF/#2B2B2B)이 아니다. 즉 WPF 내용이 아니라 DWM 바탕이 비쳤다(위 '위험'의 설명과 같다). 이 PC에서는 비친 바탕이 Mica의 기본 색(#F3F3F3/#202020)과 같았다.
  - 바탕 없음 값은 수정 뒤 마지막 Full(09시 34분)에서도 같았다(RGB(0, 0, 0), 채널 최댓값 0).
  - **결정: 메인 창 Mica는 끈 상태를 유지한다**(라이트·다크 모두 비침). 측정 뒤 두 파일을 원래대로 되돌렸다(SHA-256이 측정 전과 같음). 기록: `artifacts/logs/host-probe-<테마>.txt`·`artifacts/screenshots/host-probe-<테마>.png`(바탕 없음), `host-probe-mica-<테마>.*`(Mica).
- 남은 확인: 실제 원격 화면(mstscax가 GDI·DirectX 중 무엇으로 그리는지와 무관하게)이 반투명하지 않은지 — QA-28.

## 2. 추가로 확인한 것

| 항목 | 결과 |
| --- | --- |
| 인터롭 생성·참조 | `rdp-typelib.ps1 -Mode Interop` 성공. 참조는 mscorlib뿐(stdole 없음), net10.0-windows HintPath 참조로 경고 0. 스크립트 수정 불필요 |
| 이벤트 싱크 | `AxHost.ConnectionPointCookie` + `IMsTscAxEvents`를 구현한 **internal** `[ComVisible]` 클래스로 .NET 10에서 이벤트 수신. 이벤트는 UI 스레드로 온다 |
| CLSID 폴백 | MsRdpClient12NotSafeForScripting → `CLASS_E_CLASSNOTAVAILABLE`(0x80040111), **MsRdpClient11NotSafeForScripting으로 생성**. 미등록 CLSID는 `REGDB_E_CLASSNOTREG`(0x80040154). 실패는 핸들 생성 시점에 난다 |
| 같은 인스턴스 재연결 | DNS 실패 뒤 같은 ActiveX에 `Connect()`를 다시 호출하면 OnConnecting → OnDisconnected(260)가 다시 온다. 로그인했던 세션 뒤의 재사용은 실 서버 필요 |
| ActiveX 재생성 | 같은 RdpHostPanel 안에서 Dispose → 새로 만들기를 반복해도 정상(패널 핸들 유지, 호스트 핸들 생성 로그 1회) |
| `Connected` 속성 (리뷰 수정, 2026-12-18) | `Connect()` 직후 2(연결하는 중), DNS 실패(OnDisconnected 260) 뒤 0(연결 안 됨). 닫기 시간 초과 처리의 근거(RDP-HOSTING-GUIDE §2-5). 로그인한 연결의 1은 실 서버 필요 |
| 연결 중 종료 | `RequestClose()`는 연결 중에 `controlCloseWaitForEvents`를 돌려주지만 OnConfirmClose는 오지 않는다. 이어서 `Disconnect()`를 부르면 OnDisconnected(1, 확장 0) |
| 연결 전 대화상자 | P0 설정을 모두 바꾸고(드라이브 전체·포트·마이크·원격 오디오·관리 세션 등) 연결해도 연결 전 대화상자가 뜨지 않음. 모든 속성 설정 성공 |
| 2026년 4월 보안 대화상자 | ExtendedSettings `RedirectionWarningDialogVersion`(쓰기 전용) 설정 가능 → 이 PC에 업데이트가 적용되어 있다. `ShowRedirectionWarningDialog` 기본 False, Warn* 기본 True(새 대화상자에서는 무시됨) |
| ExtendedSettings 키 | DesktopScaleFactor·DeviceScaleFactor·ManualClipboardSyncEnabled·ZoomLevel(100)·DisableCredentialsDelegation·AudioPlaybackDevice·AudioCaptureDevice("default")는 읽기 가능. AllowAxToContainerEvents·RedirectionWarningDialogVersion·RedirectedAuthentication·RestrictedLogon·EnableHardwareMode는 쓰기 전용(읽으면 E_UNEXPECTED). 모르는 키는 E_UNEXPECTED |
| 컨트롤 기본값 | ColorDepth 16, AuthenticationLevel 0, EnableCredSspSupport False, RedirectPrinters/SmartCards False, MaxReconnectAttempts 5 등 mstsc와 다르다 → 모든 값을 명시적으로 설정(가이드 §3 표) |
| 크기 속성 | DesktopWidth는 199·1023을 그대로 받고 9000은 8192로 자른다. 너비 짝수·200–8192는 MS-RDPEDISP 규칙이라 매퍼가 맞춘다 |
| 연결 전 API | UpdateSessionDisplaySettings·SyncSessionDisplaySettings: E_UNEXPECTED, Reconnect(w,h): controlReconnectBlocked, SendKeys: E_FAIL, Disconnect: E_FAIL, RequestClose: controlCloseCanProceed, BandwidthDetection 읽기: 0x8345000A(쓰기는 성공) |
| 예외 매핑 | E_INVALIDARG → ArgumentException(MaxReconnectAttempts 500), E_NOTIMPL → NotImplementedException(RedirectDirectX 읽기). `COMException`만 잡으면 놓친다 |
| 게이트웨이 자동 감지 | 없는 게이트웨이(`rv-smoke-gateway.invalid`)와 '자동 감지'로 연결하면 사유 0x3000008, 문구 "원격 리소스에 연결하는 동안 문제가 발생했습니다. 네트워크 관리자에게 도움을 요청하세요." (M5에서 게이트웨이 사유 분류) |

## 3. GetErrorDescription 문구 (한국어 OS, 2026-12-18)

`GetErrorDescription(discReason, extended)`가 돌려준 문구다. 실제로 받은 사유는 260뿐이고, 나머지는 코드를 넣어 문구만 확인했다. 줄바꿈은 ' / '로 표시했다.

| discReason, 확장 | 분류 | 문구 |
| --- | --- | --- |
| 0, 0 / 99999, 0 | (일반) | 내부 오류가 발생했습니다. |
| 1, 0 · 2, 0 · 2, 11 · 2, 12 | 정상 종료 | (일반 문구와 같음 → Description을 비운다) |
| 1, 1 | LocalUser | 원격 데스크톱 서비스 세션이 끝났습니다. / 네트워크 관리자가 연결을 끊었을 수 있습니다. … |
| 1, 2 · 3, 2 | LocalUser · Server | 원격 데스크톱 서비스 세션이 끝났습니다. / 원격 컴퓨터에서 로그오프되었습니다. 네트워크 관리자나 다른 사용자가 세션을 끝냈을 수 있습니다. … |
| 3, 0 · 3, 10 · 3, 12 · 3, 768 | Server 등 | 원격 데스크톱 서비스 세션이 끝났습니다. 다음 중 하나가 원인일 수 있습니다. / 관리자가 세션을 끝냈습니다. / 연결하는 동안 오류가 발생했습니다. / 네트워크 문제가 발생했습니다. … |
| 3, 3 | Server | 원격 컴퓨터에서 수행된 작업이 없어서 원격 데스크톱 서비스 세션이 종료되었습니다. |
| 3, 4 | Server | 총 로그온 시간 제한에 도달하여 원격 세션이 종료되었습니다. … |
| 3, 5 | Server | 원격 컴퓨터에 다른 컴퓨터가 연결되어 있어 연결이 끊어졌습니다. |
| 3, 7 | Server | 이 컴퓨터에서 원격 컴퓨터에 연결할 수 없습니다. / 다시 연결해 보십시오. … |
| 3, 9 | Server(확장 9는 Authentication) | 사용자 계정에 원격 로그인 권한이 없기 때문에 연결이 거부되었습니다. |
| 3, 25 / 3, 26 | Server | 원격 데스크톱 서비스 세션이 끝났습니다. / 원격 컴퓨터를 종료하고 있습니다. (26: 원격 컴퓨터가 다시 시작됩니다.) |
| 3, 258 | Server | 이 컴퓨터에 대해 사용 가능한 원격 데스크톱 서버 클라이언트 액세스 라이선스가 없으므로 원격 세션 연결이 끊어졌습니다. … |
| **260, 0** (실측) | Network | 원격 데스크톱에서 "rv-smoke.invalid" 컴퓨터를 찾을 수 없습니다. 지정한 네트워크에 "rv-smoke.invalid" 컴퓨터가 속해 있지 않은 것 같습니다. 연결하려는 컴퓨터 이름 및 도메인을 확인하십시오. (520·776·1288·1540·2052도 같은 문구) |
| 264, 0 | Network | 이 컴퓨터에서 원격 컴퓨터에 연결할 수 없습니다. / 할당된 시간 안에 두 컴퓨터를 연결할 수 없습니다. … |
| 516, 0 | Network | 다음 이유 중 하나로 인해 원격 데스크톱을 원격 컴퓨터에 연결할 수 없습니다. / 1) 서버에 대한 원격 액세스를 사용할 수 없음 2) 원격 컴퓨터가 꺼져 있음 3) 네트워크에서 원격 컴퓨터를 사용할 수 없음 … |
| 772, 0 · 1028, 0 | Network | 이 컴퓨터에서 원격 컴퓨터에 연결할 수 없습니다. / 네트워크 오류 때문에 연결이 끊어졌습니다. … |
| 1032, 0 | Unknown | 지정한 컴퓨터 이름에 잘못된 문자가 들어 있습니다. 이름을 확인하고 다시 시도하십시오. |
| 1796, 0 | Network | 이 컴퓨터에서 원격 컴퓨터에 연결할 수 없습니다. / 다시 연결해 보십시오. … |
| 2055, 0 · 6151, 0 | Authentication | **(빈 문자열)** → App이 Kind로 문구를 만든다 |
| 2056, 0 | Server | 라이선스 프로토콜 오류 때문에 원격 컴퓨터가 세션을 끊었습니다. … |
| 2308, 0 | Network | 원격 데스크톱 서비스 세션이 끝났습니다. / 원격 컴퓨터에 대한 연결이 끊어졌습니다. 네트워크 연결 문제 때문일 수 있습니다. … |
| 2567, 0 | Authentication | 지정한 사용자 이름이 존재하지 않습니다. … |
| 2823, 0 | Authentication | 사용자 계정이 현재 사용하지 않도록 설정되어 있거나 사용할 수 없는 상태입니다. … |
| 3335, 0 | Authentication | 로그온 시도나 암호 변경 시도를 너무 많이 했기 때문에 보안을 위해 사용자 계정이 잠겼습니다. … |
| 3591, 0 | Authentication | 이 사용자 계정이 만료되었습니다. … |
| 3847, 0 | Authentication | 이 사용자 계정의 암호가 만료되었습니다. 로그온하려면 암호를 변경해야 합니다. … |
| 4615, 0 | Authentication | 처음 로그온하기 전에 암호를 변경해야 합니다. … |
| 6919, 0 | Authentication | 원격 컴퓨터에서 받은 인증 인증서가 만료되었거나 유효하지 않아 원격 데스크톱이 원격 컴퓨터에 연결할 수 없습니다. … |
| 8455, 0 | Authentication | 내부 오류가 발생했습니다. (일반 문구) |
| 0 또는 3, 4100 | Unknown · Server | 프로토콜 오류(코드: 0x1004) 때문에 원격 세션이 끊어집니다. … |

## 4. 사용자 QA로 넘기는 것 (실 서버 필요)

TESTING.md §5의 QA-01–19에 더해 아래를 확인한다.

1. 로그인 후 `Disconnect()` / 원격 로그오프 / 원격 연결 끊기 / 관리자 끊기의 실제 discReason·확장 사유 (분류표 검증)
2. 로그인했던 세션이 끊긴 뒤 같은 ActiveX로 `Reconnect()`가 되는지
3. 동적 해상도: 서버별 `UpdateSessionDisplaySettings` 성공 여부, 실패 시 `Reconnect(w,h)` 이벤트 순서, 1초 안 반영(QA-10)
4. Ctrl+Alt+←/→ 포커스 해제(AllowAxToContainerEvents=true), Ctrl+Alt+Del(SendKeys) 전달
5. 잘못된 암호(NLA 켬/끔)일 때 자격 증명 재요청 대화상자와 사유 코드, 저장 암호를 복호화하지 못했을 때 Windows 자격 증명 대화상자
6. 연결 유형별 PerformanceFlags 프리셋이 mstsc 경험 탭과 같은지(mstsc로 같은 유형을 고른 .rdp와 비교)
