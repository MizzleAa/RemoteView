# 진행 현황

## 현재 상태

- 단계 (2026-12-24)
  - **M1–M4, M7(Google 원격), M8(외부 접속)의 개발이 끝났다.** 남은 것은 실제 서버·Google 계정·두 집 PC가 있어야 하는 사용자 QA다(아래).
    - M7은 항상 앱 안에서 연다(2026-12-21 사용자 결정, GR.md §9). 2회차 재리뷰의 남은 Minor·Nit도 반영했다(GR.md §9.7).
    - M8은 수용 기준 20개가 모두 자동 테스트에 대응한다([plans/VPN.md](plans/VPN.md) §3).
  - 같은 날 UI 테스트가 찾은 결함을 고쳤다: 새 RDP 연결의 Tab 순서, 단어 중간에서 갈리던 폼 안내, 설정 '외부 접속'의 본문이 머리글과 겹치던 것(작업 로그 '2026-12-24 — UI 테스트가 찾은 결함 수정')
  - 코드는 GitHub에 있다: <https://github.com/MizzleAa/RemoteView>(**공개 저장소**). 회사 주소, 실제 서버 정보, 개발 PC의 상태, 화면 캡처는 넣지 않는다. `.mcp.json`과 `artifacts/`는 제외했다
  - 다음 작업 후보(사용자가 고른다)
    - SH-06 단일 인스턴스(M6): 두 개를 같이 띄우면 연결 목록을 서로 덮어쓴다('알려진 위험')
    - M5: mstsc의 나머지 기능(다중 모니터, 드라이브 선택, 게이트웨이, 관리 세션)
    - Google 원격 장치 목록의 남은 Minor 3건(GR.md §9.7 끝)
- 검증 (2026-12-24 16:38)
  - `verify.ps1 -Mode Full` 통과
    - 단위 테스트 3,346개: Core 1189, App 1292, Infrastructure 538, Rdp 303, UI 테스트의 입력 보호 장치 24
    - 포맷 검사
    - UI 테스트 63개: App 54, Rdp 9
  - 리뷰 승인(Blocker·Major 0, Minor 3·Nit 1을 남김)
  - 게시: `artifacts\publish\RemoteView.App.exe`(2026-12-24 16:58, 30개 파일, 11.1MB). M8과 12-24 변경이 들어 있다. 시작과 정상 종료를 확인했다.
  - 실서버 RDP 회귀 테스트는 2026-12-20 04:33이 마지막이다(통과). M8과 12-24 변경 뒤에는 돌리지 않았다. 사용자가 원격으로 일하는 중이라 같은 서버의 세션이 끊길 수 있다.
- 남은 사용자 QA (우선순위 순, [TESTING.md](TESTING.md) §5.4)
  1. Google 계정과 **이 PC가 아닌** PC의 CRD 호스트: QA-41, QA-44
  2. 평소 Edge·Chrome: QA-40
  3. 실제 mRemoteNG `confCons.xml`: QA-29(M4 종료 기준)
  4. 실 RDP 서버
     - M4: QA-29 5, QA-30 5, QA-32, QA-43 4
     - 기존: QA-01–08, QA-14, QA-23, QA-24
  5. 실제 파일 대화 상자·mstsc: QA-30, QA-31
  6. 실제 클립보드: QA-43
  7. 150%·배율이 다른 모니터: QA-17, QA-33, QA-41 5c
  8. 구성 요소가 없는 PC: QA-42

## 사용자 결정 기록

변경은 사용자만 할 수 있다.

| 날짜 | 결정 | 반영 위치 |
| --- | --- | --- |
| 2026-12-18 | Windows RDP 전용, 깔끔한 디자인 | PRD §1, ADR-0001 |
| 2026-12-18 | 화면 분할 + 탭으로 합치기 | PRD LY, ADR-0003 |
| 2026-12-18 | 기본 연결 정보는 사용자가 입력 | PRD CM-01 |
| 2026-12-18 | mstsc처럼 복사/붙여넣기 등 모든 기능 제공 | PRD RD, RDP-FEATURE-MATRIX |
| 2026-12-18 | 하네스 먼저 작성, 앱 코드는 아직 작성하지 않음 | CLAUDE.md |
| 2026-12-18 | 매우 가볍고 예쁘게. 사이드바에는 버튼만 두고 거기서만 제어. 제어 UI는 모두 모달 창 | PRD §2, DESIGN-SYSTEM, ADR-0005 |
| 2026-12-18 | 사이드바는 **왼쪽**(오른쪽 아님). 원격 화면은 탭으로도, 화면 분할로도 볼 수 있게 | PRD §2·SH-01, DESIGN-SYSTEM §2, ADR-0005 |
| 2026-12-18 | 하네스 수정을 마무리하고 **개발 착수** | ROADMAP, docs/plans/MVP.md |
| 2026-12-19 | "바로 진행" — M3 마무리 검증 후 M4 착수 | docs/plans/M4.md |
| 2026-12-19 | **탭을 바깥으로 빼서 별도 창으로 볼 수 있어야 한다**(LY-07 P2 → P0, M4보다 먼저) | PRD LY-07, ADR-0003, docs/plans/LY-07.md |
| 2026-12-19 | **Google 원격 데스크톱도 지원**("RDP만" 결정을 바꿈). 필요한 구성 요소가 없으면 다운로드 링크 안내. 계정 로그인은 웹에서 하고 소프트웨어가 이어받아 진행하거나, 소프트웨어 안 웹 엔진으로 진행. "하네스 추가하고 개발 수행" | CLAUDE.md, PRD GR, ADR-0006, plans/GR.md |
| 2026-12-21 | **M8 외부 접속(VPN) 개발 착수.** 사용자 말: "지금 개발 진행하는데, 다운로드 링크도 같이 안내한 것도 추가해야겠다". Tailscale이 없는 곳(설정 '외부 접속', 'Tailscale 기기' 모달, Tailscale 주소로 연결할 때의 상태 화면)에서는 공식 다운로드 링크를 안내한다. '외부 접속 준비' 안내에는 보안 수칙을 넣는다: 로그인 계정 2단계 인증, 강한 Windows 암호, 공식 사이트 설치·자동 업데이트, 안 쓰는 기기 지우기 | plans/VPN.md, PRD VP, DESIGN-SYSTEM |
| 2026-12-21 | **외부 접속은 VPN 형식으로 한다.** 사용자 말: "엄청 세부적인 건 아니고, 집이 2곳이라 VPN 형식으로 나가게 해서 접근해서 들어오게 하고 싶음". 두 집(과 외부)의 PC를 VPN으로 묶어 지금의 RDP로 접속한다. Parsec형 자체 스트리밍은 지금 범위가 아니다. VPN 제품은 오케스트레이터가 Tailscale 연동을 제안했고, 같은 날 사용자가 선택지에서 **'Tailscale 사용'** 을 골랐다(ADR-0007 승인). 두 집 PC는 모두 Windows Pro다 | CLAUDE.md, PRD VP, ADR-0007, plans/VPN.md |
| 2026-12-21 | **Google 원격은 항상 앱 안에서 연다.** 사용자 지적은 "SW 안에 있어야지, 바깥에서 따로 움직이면 안 된다"였고, 선택지 '항상 앱 안'을 골랐다. 연결마다 고르던 '실행 방식'(브라우저 창/앱 안)을 없앤다. 바깥 브라우저 창은 세션 작업의 '브라우저로 열기'(비상용)로만 남긴다. 로그인은 앱 안 Google 페이지에서 한 번 하면 저장된다 | CLAUDE.md, PRD GR, ADR-0006, plans/GR.md §2.3·§9 |
| 2026-12-21 | **앱 안(소프트웨어) 방식은 브라우저로 유도하지 않는다.** 앱 안에서 열었는데 브라우저로 열게 하면 의미가 없다(사용자). 앱 안 문제는 앱 안에서 다시 시도하는 것을 주 동작으로 하고, [브라우저로 열기]는 보조 선택지로만 둔다 | plans/GR.md §5.7, DESIGN-SYSTEM §2.6, spikes/GR-S0-results.md |

## 사용자 확인 대기

- (M4 기본값, 2026-12-19) '암호 포함 내보내기'(다른 PC로 옮기기용)는 M4에서 빼고 CM-13(P2) 후보로 둔다. 같은 PC는 DPAPI 백업으로 충분하고, 다른 PC에서는 confCons.xml을 다시 가져오면 된다. 필요하면 알려 달라.
- (M4) 실제 mRemoteNG `confCons.xml` 샘플로 가져오기 확인(QA-29). 더미 연결이면 충분하다.
- (M7 Google 원격, 2026-12-21 갱신) **실제 앱으로 QA-41**을 한다. Google 원격은 항상 앱 안에서 연다. S0-1(앱 안 로그인)은 2026-12-21에 개인 계정으로 통과했다. 남은 것은 S0-3(탭·분할·분리 이동 중 연결 유지)과 S0-4(키보드·IME·클립보드)다.
  - 필요한 것
    - 본인 Google 계정. 암호는 Google 페이지에만 입력한다.
    - **이 PC가 아닌** 다른 PC의 CRD 호스트와 PIN
    - 약 30분
  - 평소 기본 브라우저가 Chrome인지 Edge인지도 알려 달라.
  - 스파이크 도구(`%TEMP%\RemoteView.Spikes\gr-s0`)는 S0-5(브라우저 창 추적)를 자세히 기록하고 싶을 때만 쓴다.
- (M7) PRD §5 Q8·Q11. 답이 없으면 기본값으로 진행한다: Q8 "드라이브" = 필요한 구성 요소, Q11 원격 지원(일회용 코드)은 제외한다. Q9·Q10·Q12·Q13은 2026-12-21 '항상 앱 안' 결정으로 답이 정해졌다(PRD §5).
- (M8 외부 접속) PRD §5 Q15·Q17–Q19. 답이 없어 기본값으로 진행했다. Q14(Tailscale 사용)와 Q16(둘 다 Windows Pro)은 2026-12-21에 답을 받았다.
  - Q15 이미 쓰는 VPN: 없음
  - Q17 회사 PC: 제외
  - Q18 방향: 양쪽 + 밖의 노트북
  - Q19 절전: 끄기 안내만
- (M8) **두 집 PC로 확인**(VP-S0 스파이크와 QA-50–54를 함께, [plans/VPN.md](plans/VPN.md) §2)
  - 두 집 PC에 Tailscale을 설치하고 같은 계정으로 로그인한다. 설치는 사용자만 한다.
  - 지금 게시본으로 실제 RDP를 확인한다(이름·IP, 가능하면 휴대폰 핫스폿에서).
  - 읽기 전용 명령 두 묶음(S0-3 CLI 형식, S0-4 방화벽)을 실행한다.
  - 끊김 사유(꺼짐·절전·원격 데스크톱 꺼짐), 재부팅·무인 실행, [Tailscale 열기] 동작을 본다.
  - 약 45–60분. 기록에는 기기 이름·IP·계정을 적지 않는다.
  - 이 PC가 두 집 PC 중 하나라면 스파이크에서는 접속하는 쪽(A)으로만 쓴다. 이 PC로 접속하면 지금 쓰는 콘솔 세션이 끊긴다.
  - 접속받을 PC에서는 S0-4(방화벽)를 먼저 본다. 원격 데스크톱 설정과 방화벽 규칙 'Remote Desktop - User Mode (TCP-In/UDP-In)'은 따로 켜지고 꺼진다.

- PRD §5 열린 질문 1–7 (특히 Q1 테스트 서버, Q2 mRemoteNG 샘플, Q6 사이드바 구성)

## 알려진 위험

| 위험 | 영향 | 대응 |
| --- | --- | --- |
| WindowsFormsHost를 재부모화할 때 RDP 세션이 끊길 수 있다 | LY-03, LY-04 | M0 V4·V5로 일찍 검증한다. 연결 전 세션은 4단계 UI 테스트로 핸들 유지를 확인했다(2026-12-18). 연결된 세션은 QA-11. 실패하면 세션 뷰를 고정 위치에 두고 패널 영역 좌표만 바꾸는 방식을 검토한다 |
| 서버마다 동적 해상도 지원이 다르다 | SS-06 | Reconnect(w,h) → SmartSizing 순으로 대체한다 |
| mRemoteNG 암호 형식(AES-GCM 128-bit nonce) | CM-09 | GCM을 직접 구현하고 BouncyCastle로 교차 테스트한다. 사용자 샘플로 확인한다 |
| 앱을 두 개 띄우면(예: 폴더가 다른 두 빌드) 시작할 때 읽은 연결 목록과 설정을 각자 통째로 저장한다. 그래서 나중에 저장한 쪽이 다른 쪽의 변경을 덮어쓴다(연결 목록은 편집할 때, 설정은 테마·최근 연결이 바뀔 때) | 연결 목록, 설정 | 하나만 띄운다. 연결 목록은 설정 '백업'에서 되돌릴 수 있다. 근본 해결은 SH-06 단일 인스턴스(M6) |
| 테스트용 RDP 서버가 없을 수 있다 | 전체 검증 | 사용자에게 요청한다(Q1). 없으면 Hyper-V VM 구성을 안내한다 |
| Google이 WebView2 안의 계정 로그인을 막을 수 있다(정책이 바뀌거나 회사 계정인 경우) | GR-03(유일한 열기 방식) | 2026-12-21 개인 계정은 통과(S0-1). 막히면 앱 안 오류 화면의 [다시 연결]을 쓰고, 비상용으로 세션 작업의 '브라우저로 열기'를 쓴다. 사용자 에이전트를 바꾸는 우회는 하지 않는다(ADR-0006) |
| WebView2를 숨기거나 다른 창으로 옮기면 CRD 세션이 끊길 수 있다 | GR-03 분할·분리 | GR-S0 S0-3, UI `WebViewHostTests`, QA-41. 실패한 동작은 막는다(실험 기능) |
| WPF WebView2는 초기화를 마친 창이 닫히면 브라우저를 닫는다(옮긴 뒤에도), 페이지의 `window.close()`에는 그 창을 닫는다 | GR-03 분리 창에서 다시 만든 앱 안 세션, 메인 창(모든 세션) | **해결(2026-12-20 리뷰 반영 M1·M2)**: 모든 앱 안 브라우저를 앱 수명의 숨은 '시작 창'(가려진 채 한 번 보였다 숨김, Closing 취소, 앱 종료만 닫음)에서 시작한 뒤 탭으로 옮긴다. UI 테스트로 분리 창에서 다시 만든 세션·`window.close()` 확인. 남은 확인: 배율이 다른 모니터(QA-41·QA-17). 리플렉션으로 막지 않는다 |
| 평소 브라우저 프로필의 앱 모드 창을 정확히 추적하지 못할 수 있다 | GR-02 [창으로 이동]·창 닫기 | GR-S0 S0-5. 새 창이 하나로 정해지지 않으면 추적하지 않는다(엉뚱한 창을 닫지 않는다). 불안정하면 전용 프로필 방식을 묻는다(PRD Q10) |

## 추가한 패키지 기록

(M1부터 기록: 패키지, 버전, 사유) 버전은 모두 `Directory.Packages.props`에서 중앙 관리하고, 복원 소스는 `nuget.config`로 nuget.org만 쓴다.

| 날짜 | 패키지 | 버전 | 사용 프로젝트 | 사유 |
| --- | --- | --- | --- | --- |
| 2026-12-18 | System.Security.Cryptography.ProtectedData | 11.0.1 | Infrastructure | DPAPI(CurrentUser) 암호 보호 (ADR-0004) |
| 2026-12-18 | Serilog, Serilog.Sinks.File | 4.4.2, 8.0.0 | Infrastructure | 파일 로그, 7일 보관 (ST-03) |
| 2026-12-18 | Serilog.Extensions.Logging, Microsoft.Extensions.Logging.Abstractions | 11.0.1, 11.0.1 | Infrastructure, Rdp(Abstractions만) | `Logging.Create(paths) → ILoggerFactory` (공개 API 타입). Rdp는 `RdpSessionFactory(ICredentialProtector, ILoggerFactory)`로 로거를 받는다 |
| 2026-12-18 | xunit.v3.mtp-off, xunit.runner.visualstudio, Microsoft.NET.Test.Sdk | 4.0.4, 4.0.2, 18.13.0 | tests/* | xUnit v3. 기본 `xunit.v3` 4.x는 MTP v2를 켜서 verify.ps1의 VSTest 모드 `dotnet test`가 실패하므로 MTP 비활성 변형을 쓴다 (plans/MVP.md §3) |
| 2026-12-18 | WPF-UI, CommunityToolkit.Mvvm, Microsoft.Extensions.DependencyInjection | 4.3.0, 8.4.2, 11.0.1 | App (3단계부터 참조) | Fluent 컨트롤·Mica·테마/강조색(ADR-0001), MVVM 소스 생성기, DI(Generic Host 없이). 새 패키지 추가 없음(계획 목록 그대로) |
| 2026-12-18 | FlaUI.UIA3 | 5.0.0 | UiTests (3단계부터 참조) | UI 스모크·키보드 흐름·스냅샷(라이트/다크) |
| 2026-12-19 | BouncyCastle.Cryptography | 2.7.0 (MIT) | **Infrastructure.Tests 전용** (M4 3·4단계) | 앱이 직접 구현한 AES-GCM(128-bit nonce, `GcmCipher`)의 교차 검증과, mRemoteNG 픽스처를 앱 구현과 독립적으로 암호화하는 데만 쓴다(PBKDF2 `Pkcs5S2ParametersGenerator`·`GcmBlockCipher`·CBC/PKCS7). src는 참조하지 않는다(ADR-0004 'M4 확정 사항', `NoBouncyCastleInSrcAssembliesTests`가 어셈블리 참조와 src csproj를 검사) |
| 2026-12-20 | Microsoft.Web.WebView2 | 1.0.4402.50 (BSD 3-Clause 형식, 패키지 LICENSE.txt. 의존 패키지 없음) | App (M7 GR 3단계, 앱 안 '실험') | ADR-0006 D14: 앱 안 Google 원격 세션(B)의 WPF WebView2 컨트롤. 시스템 Evergreen WebView2 런타임을 쓰고 브라우저를 묶어 넣지 않는다. nuget.org 최신 안정판(로컬 캐시는 1.0.2592.51). 배포 크기 약 1.03MB(Core 704KB, Wpf 87KB, WinForms 39KB — 의존 매니페스트가 나열, x64 로더 195KB). App csproj 타깃 두 개가 arm64·x86 로더(335KB)와 API 문서 XML(865KB)을 출력에서 뺀다. 이 버전의 .NET 5+용 Wpf 어셈블리는 Windows SDK 투영(`Microsoft.Windows.SDK.NET`·`WinRT.Runtime`, 배포 안 함)을 참조하지만 그 참조는 쓰지 않는 `WebView2CompositionControl` 계열에만 있음을 메타데이터로 확인했다. WebView2 형식은 `RemoteView.App.GoogleRemote`의 `WebView*` 형식 밖에서 쓰지 않고, 시작·RDP·브라우저 창 경로는 이 어셈블리를 읽지 않는다(UI `WebViewHostTests`, `ArchitectureTests`). GR-S0가 B-3이면 뺀다(GR.md §2.3) |

## 작업 로그

### 2026-12-18 — 하네스 작성

- 생성한 것:
  - CLAUDE.md, README.md
  - docs: PRD, ARCHITECTURE, DESIGN-SYSTEM, RDP-FEATURE-MATRIX, ROADMAP, TESTING, rdp/RDP-HOSTING-GUIDE, rdp/mstscax-api.md, ADR 0001–0005
  - .claude: 에이전트 6개, 스킬 4개, settings.json(권한, Stop 훅), hooks/stop-verify.ps1
  - scripts: verify.ps1, rdp-typelib.ps1
  - 설정 파일: global.json, .editorconfig, .gitignore
- 근거 자료: 이 PC의 mstscax.dll(10.0.26100.8875) 타입 라이브러리에서 API 덤프를 생성했다 → docs/rdp/mstscax-api.md
- 외부 조사:
  - RoyalApps.Community.Rdp.WinForms 2.1.1: MIT지만 Devolutions.MsRdpEx가 필수 의존이라 채택하지 않고 참고만 한다.
  - Dirkster.AvalonDock 5.1.0: 가벼움 요구에 맞지 않아 채택하지 않는다.
  - WPF-UI 4.3.0: .NET 10을 지원해 채택한다.
- 하네스 자체 검증 (임시 폴더의 컴파일 오류 프로젝트로 Stop 훅을 파이프 테스트):

  | 시나리오 | 기대 | 결과 |
  | --- | --- | --- |
  | 소스·솔루션 없음 | 통과(출력 없음) | ✔ |
  | 빌드 오류 | `decision: block` + 오류 위치 요약 (1/3) | ✔ |
  | 계속 실패 (stop_hook_active) | 2/3로 누적 | ✔ |
  | 3회 초과 | 차단하지 않고 systemMessage 경고, 카운터 초기화 | ✔ |
  | 수정 후 | 통과, last-verified 기록 | ✔ |
  | 변경 없음 | 즉시 통과 (~0.6초) | ✔ |
  | skip-verify 파일 | 1회 통과 후 파일 삭제 | ✔ |

  - 스크립트 3개(verify, rdp-typelib, stop-verify): UTF-8 BOM, PS 5.1 파서 오류 0건, settings.json 파싱 OK
  - 미확인: Claude Code가 실제로 이 Stop 훅을 실행하는지(세션 밖 이벤트). 새 세션에서 `/hooks`로 확인한다.

### 2026-12-18 — MVP 2단계: RDP ActiveX 계층 (rv-rdp-dev)

- 인터롭: `rdp-typelib.ps1 -Mode Interop` → `lib/interop/MSTSCLib.dll`(참조는 mscorlib뿐, 스크립트 수정 없음)
- `src/RemoteView.Rdp`: `RdpSessionFactory`(공개), `IRdpSessionView`(공개), 내부 `RdpSession`(상태 머신), `RdpHostPanel`, `RdpAxHost` + `RdpEventSink`(ConnectionPointCookie), `RdpAxControl : IRdpControl`(COM 경계), `RdpSettingsMapper`/`RdpSettingsApplier`, `DisconnectClassifier`, `RdpDisplayMath`
- `tests/RemoteView.Rdp.Tests`: 단위 195개(매퍼·끊김 분류·해상도 계산·가짜 컨트롤 상태 머신·아키텍처), UI 스모크 8개(실제 ActiveX, `rv-smoke.invalid`)
- 로컬 M0 결과: [spikes/M0-results.md](spikes/M0-results.md). 핵심 — MsRdpClient12는 CLASS_E_CLASSNOTAVAILABLE이라 Client11로 생성, DNS 실패는 discReason 260/확장 0, 숨겨진 패널은 Handle 강제 생성으로 연결 가능, Win11 22H2+는 `AllowAxToContainerEvents`=true가 있어야 OnFocusReleased가 온다, 첫 `Connect()`가 UI 스레드를 0.8–2초 막는다
- 미검증(실 서버 필요): 로그인 후 동작 전부(동적 해상도, 전체 화면, 포커스 해제, Ctrl+Alt+Del, 자동 재연결, 실제 끊김 사유) → 사용자 QA
- verify.ps1 -Mode Full 통과

### 2026-12-18 — MVP 3단계: App 셸과 연결 관리 (rv-ui-dev)

- `src/RemoteView.App`(WinExe, net10.0-windows, WPF+WinForms, PerMonitorV2 매니페스트, 앱 아이콘)
  - 구성: `App.xaml.cs`(경로·로깅·DI·데이터 로드·테마·전역 예외 → 로그 + 오류 모달, 시작 실패는 시스템 메시지 상자), `AppServices`(Generic Host 없음, ValidateOnBuild)
  - 테마: WPF-UI ThemesDictionary/ControlsDictionary + RV 토큰(`Themes/Tokens.xaml`, `Tokens.Light/Dark.xaml`), `ThemeService`(시스템/라이트/다크, 즉시 반영·저장, 시스템 강조색의 Windows 변형 사용, 열린 모달까지 Mica 갱신), Windows '애니메이션 효과' 끔이면 모션 토큰 0
  - 셸: `MainWindow`(FluentWindow·Mica·타이틀바) = [왼쪽 사이드바 48 | 세션 영역 레이어(1px 구분선, 8px 모서리)], 빈 상태(첫 실행/연결 있음 두 가지, 최근 연결 5개)
  - 사이드바: 7개 버튼(`Sidebar.*`), 툴팁 "이름 (단축키)", 세션 없을 때 세션 작업·전체 화면 비활성, 열린 모달의 버튼에 3px 강조 막대, Ctrl+K/N/Q/L/./, F11
  - 모달 인프라: `IDialogService`/`DialogService`, `ModalWindow`(S/M/L, Esc·Enter, 변경 사항 확인, 120ms 등장), `ScrimWindow`(별도 레이어드 창, Win32 소유자=메인, DWM 프레임 경계), `IFocusRestorer` 훅
  - 모달: 연결 목록(검색·트리·상태 점 자리·드래그 이동/정렬·F2/Del·읽기 전용 안내), 연결 편집(기본·디스플레이·로컬 리소스·보안, 상속 토글과 출처, 저장된 암호는 복호화하지 않고 유지/교체/삭제), 빠른 연결, 설정(일반·단축키·정보), 확인/오류/안내, 이름 입력
  - `ISessionWorkspace` + 임시 구현 `PendingSessionWorkspace`(로그, 최근 연결 기록, "다음 단계" 안내)
  - 문자열: `Resources/Strings.resx` 179개, 빌드 시 강타입 생성(WPF 임시 프로젝트에서도 생성하는 타깃 추가)
  - 연결 파일을 읽지 못하면(`DataStoreException`) 읽기 전용: 저장·변경 명령 비활성, 시작 후 오류 모달. 설정 파일을 읽지 못하면 기본값으로 쓰고 덮어쓰지 않는다
- `tests/RemoteView.App.Tests` 80개: 편집 VM(검증·매핑·암호 보호·상속), 빠른 연결 파싱, 목록 검색·필터(1,000개 성능 포함)·이동 계산·삭제 확인, 사이드바 활성/비활성, 설정, 서비스, MVVM 경계 아키텍처 테스트
- `tests/RemoteView.UiTests`(FlaUI, `Category=UI`): 스모크(새 연결 → 목록 → 재실행 유지, 저장 파일·로그에 평문 없음), 변경 사항 확인, 키보드 전용 흐름, 스냅샷 12종 화면(라이트/다크)
- scripts: `make-icon.ps1`(XAML 아이콘 → .ico), `verify.ps1` Full의 UI 단계를 프로젝트별 순차 실행(`-m:1`)으로 변경(데스크톱 공유)
- 문서: DESIGN-SYSTEM(바탕·레이어 구성, 목록 명령 막대, 아이콘 이름, 모달 세부), MVP §4.5(App 내부 계약), ROADMAP M2, TESTING §3, M0 V1·V6
- 미검증: 150% 배율(이 PC는 100%), 실제 세션과의 포커스 복귀(4단계)

### 2026-12-18 — MVP 4단계: 세션과 레이아웃 (rv-ui-dev)

- 3단계 지적 수정
  - 스냅샷 사이드바 왼쪽 가장자리의 강조색 점: 앱이 아니라 Windows가 그리는 1px 반투명 창 테두리(뒤 창이 비침)였다 → 캡처에서 1px 테두리를 뺐다(`AppSession.Capture`).
  - 연결 편집 '기본'(직접 입력)이 100%에서 스크롤 없이 보이게: M 모달 720×560 → 720×640, 폴더·설명을 한 줄에 나란히. 스냅샷 테스트가 9개 필드가 화면에 보이는지 확인한다.
- `src/RemoteView.App/Sessions`(뷰모델 계층): `LayoutService`(순수: 프리셋 5종·분배·이동·교체), `SessionWorkspace`(`ISessionWorkspace` 구현: 세션 생성·탭 제목 번호·닫기 순서·저장 연결 변경 추적·빠른 연결 저장·종료), `SessionViewModel`(상태 화면·툴팁·정보), `PaneViewModel`
- `Views/Sessions`: `SessionView`(WindowsFormsHost + 상태 화면, 물리 픽셀 `UpdateDisplay`, 배치 뒤 연결 시작), `SessionViewRegistry`, `PaneView`(탭: 클릭·가운데 클릭 닫기·드래그 이동·삽입선, 빈 패널 점선 안내), `LayoutHost`(Grid + GridSplitter, 더블클릭 균등), `SessionFocusRestorer`
- 모달: 레이아웃(S, 타일 5개 + 숫자 키), 세션 작업(S, 정보 카드 + 동작 + 이동 칩 + 연결 저장). 셸: 제목 "RemoteView — 세션", Ctrl+Tab·Ctrl+Shift+Tab·Ctrl+W, 포커스 해제 → 사이드바, 최소화 요청, 종료 확인(SS-11), 클릭한 패널을 활성으로(원격 화면 클릭은 `WM_PARENTNOTIFY`)
- 컨트롤: `KeepAllText`(한국어를 단어 단위로만 줄바꿈 — WPF는 음절 사이에서 끊는다), `LayoutDiagram`
- `DialogService`는 `IFocusRestorer`를 필요할 때 꺼낸다(순환 의존 제거). `PendingSessionWorkspace`·`MainWindowFocusRestorer` 삭제
- 문자열 250개(+74, −3). 토큰: 탭(32 = 28 + 4)·패널·구분선·상태 화면·레이아웃 타일·정보 카드, 색 `RV.Color.Diagram`. 새 NuGet 패키지 없음
- 테스트: App.Tests 82 → 156(LayoutService, SessionWorkspace·SessionViewModel, 레이아웃·세션 작업 VM, Shell 종료 흐름·제목·탭 단축키, 아키텍처 테스트를 `Sessions`까지 확대). UiTests 4 → 5(`SessionLayoutTests`), 스냅샷 +10장(`sessions-*`, `layout-modal`, `session-actions` 라이트/다크)
- 핸들 재생성 검사(로그): 세션 2개로 프리셋 5종 순환·Ctrl+Tab·세션 작업으로 이동·빈 패널로 드래그·모달 4종 뒤 "Rdp host handle created" 2 / "destroyed" 0. 세 번째 세션을 가운데 클릭으로 닫은 뒤 3 / 1, 종료 후 3 / 3, "RemoteView stopped (exit code 0)"
- verify Full 통과(단위 593, UI 13)
- 미검증(실 서버 필요): 연결된 세션의 탭 전환·이동·모달 뒤 연결 유지(QA-11), 동적 해상도 실제 반영, 전체 화면 진입·복귀, Ctrl+Alt+←/→ 포커스 해제, 원격 화면 클릭으로 패널 활성화(`WM_PARENTNOTIFY` 처리 — 상태 화면 클릭은 UI 테스트로 확인), NLA 없이 원격 로그온 화면이 나오는 서버(연결 중에는 상태 화면이 호스트를 가린다), 150% 배율

### 2026-12-18 — MVP 리뷰 수정: Core·Rdp (rv-rdp-dev)

- 문서 먼저: plans/MVP.md §4.2·§4.3, ARCHITECTURE §5(상태 머신)·§6.3·§7, rdp/RDP-HOSTING-GUIDE §2-5·§3·§4·§5·§6·§7·§8, DESIGN-SYSTEM §2.3, RDP-FEATURE-MATRIX RD-B01–B04, TESTING QA-08·QA-11·QA-23, spikes/M0-results V8·V12
- R1 [Blocker] 로그온 단계: Core `SessionState.LoggingOn`(Connecting 다음). `OnConnected`가 Connecting에서 LoggingOn으로 바꾼다. 연결·끊기·Dispose 가드에 포함, Ctrl+Alt+Del 허용, 닫기는 확인 없이 바로 Disconnect, 동적 해상도·전체 화면은 Connected에서만(로그인 직후 따라잡기)
- R2 `GrabFocusOnConnect`=false: 숨은 탭·다른 패널의 세션이 연결될 때 포커스를 빼앗지 않는다. 활성 세션 포커스는 App이 준다(다음 단계)
- R3 이벤트: 상태와 후처리(닫기 마무리·재연결 예약·`CloseAsync` 완료)를 끝낸 뒤 이벤트를 낸다. 구독자마다 예외를 격리해 Error 로그로 남긴다. `FocusReleased`·`MinimizeRequested`는 ActiveX 콜백 뒤 Post. `Disconnect()`는 Disconnecting을 알리기 전에 호출한다
- R4 `CloseAsync` 시간 초과: 컨트롤이 아직 연결되어 있으면(`IMsTscAx.Connected` ≠ 0) Disconnect → 최대 2초(`CloseDisconnectGrace`) 더 기다린 뒤 해제. `Connected` 값 로컬 확인: `Connect()` 직후 2, DNS 실패 뒤 0
- R5 로그 속성 `{PasswordSource}` → `{CredentialSource}`: 로그 마스커가 이름 때문에 진단 값(Stored/None/DecryptionFailed)을 가리던 문제
- R6 전체 화면 진입: 동적 해상도면 원격 해상도를 그 모니터의 물리 크기·배율로 맞춘다(`Screen.FromControl` + `DeviceDpi`, 이 PC에서 1920×1080·100%를 읽음). 나오면 패널 크기로
- R7 `RdpHostPanel`의 하드코딩 영어 `AccessibleName` 제거. App이 `HostControl.AccessibleName`을 리소스 문자열로 설정한다(핸들 재생성 없음을 단위 테스트로 확인)
- 내부 계약: `IRdpControl.GetConnectionState()`·`GetMonitorDisplay()` 추가(가짜 컨트롤도 구현). 새 NuGet 패키지 없음. App 코드는 바꾸지 않았다(새 상태 값으로도 그대로 컴파일된다)
- 테스트: Rdp 단위 244 → 289(LoggingOn 15, 이벤트 견고성 11, 전체 화면 8, 닫기 시간 초과 5, 로그 속성 3, 포커스 매핑 2, 접근성 이름 1), Rdp 스모크 8 → 9(`ConnectionStateAndMonitor_ReadFromTheRealControl`, `rv-smoke.invalid`만)
- verify Fast 통과(단위 738: Core 155, App 201, Infrastructure 93, Rdp 289). Full은 Rdp만(`-Filter "FullyQualifiedName~RemoteView.Rdp"`): 포맷 통과, UI 스모크 9 통과. App UI 테스트는 App 수정 전이라 돌리지 않았다
- App 후속(rv-ui-dev): LoggingOn을 원격 화면·상태 점(Connecting 색)·상태 문구에 매핑, 활성 세션이 LoggingOn·Connected가 되면 `FocusSession()`, 세션 작업 모달의 연결 끊기·Ctrl+Alt+Del을 LoggingOn에서도 허용, `HostControl.AccessibleName` 설정
- 미검증(실 서버 필요): NLA 없는 연결의 로그온 화면 입력(QA-23), LoggingOn에서의 Ctrl+Alt+Del 전달·`RequestClose` 결과, 연결 직후 포커스(QA-24), 전체 화면 진입 해상도·배율(QA-08, 150%·다중 모니터), 로그인한 연결의 `Connected`=1과 시간 초과 Disconnect 흐름

### 2026-12-18 — MVP 리뷰 수정: App (rv-ui-dev)

- 문서 먼저: plans/MVP.md §4.5(App 계약 변경), ARCHITECTURE §6.2(프리셋 분배 규칙)·§6.3(포커스 정책·접근성 이름)·§7(종료 순서·닫기 추적), DESIGN-SYSTEM §2.1·§2.2(툴팁 토큰)·§2.3(로그온 중 포커스 조건·접근성 이름)·§3.1(모달 가운데 맞춤)·§4.3(툴팁·드래그 토큰), TESTING §3(`HostRenderingTests`)·QA-18·QA-23·QA-24·QA-28(신규), ROADMAP M3(QA-17–28)
- U1 [Blocker] LoggingOn: `SessionViewModel.Screen`=Remote(원격 로그온 화면을 보여 준다), `StateText`="로그온하는 중", `Focus()`는 `ShowsRemote`(LoggingOn·Connected·Reconnecting) 조건. 상태 점 LoggingOn = Connecting 색. 세션 작업의 연결 끊기·Ctrl+Alt+Del은 LoggingOn에서도, 전체 화면은 Connected에서만
  - 포커스 정책: `SessionViewModel.Ready`(LoggingOn·Connected가 됨) → `SessionWorkspace`가 활성 세션이고, 닫는 중이 아니고, 모달이 없고, 메인 창이 활성이고, 다른 세션에 입력 중이 아닐 때만 `FocusRequested`. 새 `Services.IKeyboardFocusState`(뷰 구현 `KeyboardFocusState`: 메인 창 활성, Win32 포커스가 든 세션 호스트)
  - 접근성 이름: `SessionView`가 `HostControl.AccessibleName` = "원격 화면: {탭 제목}"(리소스), 제목이 바뀌면 갱신. 실제 앱에서 UI Automation으로 이 이름의 호스트 패널을 찾는 것을 확인했다(`HostRenderingTests`의 앞 단계, 잠금 상태에서도 동작)
- U2 [Major] 종료·탭 닫기 경쟁: 진행 중인 닫기를 `Dictionary<Guid, Task>`로 추적(탭 닫기·설정 변경 세션 교체·종료 모두). `CloseAllAsync`는 `IsShuttingDown`을 켜고(이후 `Open`은 로그만 남기고 무시) 새 닫기와 진행 중인 닫기를 세션이 빌 때까지 기다린다. 닫는 중인 탭만 남으면 묻지 않고 기다린 뒤 종료. 같은 탭을 다시 닫으면 진행 중인 닫기를 돌려준다(기존 테스트를 이 계약으로 바꿨다: 완료된 Task 대신 같은 Task). `CloseTabCommand`·`OpenSessionActionsCommand`·`SessionViewModel.CloseCommand`는 `AllowConcurrentExecutions`
- U3 [Minor] S 모달 위치: `ModalWindow`가 첫 배치(Loaded)와 첫 렌더(ContentRendered) 뒤 소유자 창의 보이는 영역 가운데로 다시 맞춘다(물리 픽셀, 최소화된 소유자는 건너뜀). `ModalPlacementTests`: 수정 전 빠른 연결 (0, −19)px·레이아웃 (0, −20)px 벗어남 → 수정 후 통과(잠금 상태에서 UI Automation만으로 실행)
- U4 [Minor] 프리셋 변경 재부모화 최소화: 같은 패널 수 = 이동 없음, 줄면 없어지는 패널의 세션만 합침, 늘면 새 패널만 채움(가장 많은 패널의 비활성 마지막 세션, 기존 패널의 활성 세션은 그대로). 재현 사례 [A, C, B] [] → 상하 = [A, C, B] [] 테스트, 무작위(고정 시드 5개 × 400단계) 이동·활성화·프리셋 불변식 테스트
- U5 [Minor] 읽기 전용 안내: Core `DataStoreErrorKind.Inaccessible` 추가, `JsonConnectionStore.Load`가 IOException·UnauthorizedAccessException을 이 종류로 감싼다(파일 경로 포함, 파일은 건드리지 않음). `CatalogLoadFailure(Kind, Message, FilePath).UserMessage`가 손상·새 버전·접근 불가 문구를 고른다(`Error_CatalogLoadMessage` → `Error_CatalogLoadCorrupt`·`NewerVersion`·`Inaccessible`)
- U6 [Minor] 토큰: `RV.ToolTip.Delay`(400)·`RV.ToolTip.TabDelay`(600)·`RV.ToolTip.Offset`(8)·`RV.Size.DragAutoScrollZone`(24). XAML의 툴팁 지연·오프셋 숫자를 찾는 소스 테스트(`DesignTokenUsageTests`) 추가
- U7 [위험] Mica 위 WindowsFormsHost: 테스트 스위치 `REMOTEVIEW_TEST_HOST_PROBE=1`(세션이 연결하지 않고 Idle 호스트 패널을 보여 준다)과 UI 테스트 `HostRenderingTests`(호스트 영역이 패널의 검정인지, 라이트·다크)를 추가했다.
  - **화면 캡처 측정은 하지 못했다.** 작업 중(21시 20분경) 데스크톱이 잠겨 22시 16분까지 풀리지 않았고, 잠긴 동안에는 캡처가 단색 검정이다.
  - WPF-UI 4.3.0 소스(SourceLink 커밋 `153baad`)에서 Mica면 `GlassFrameThickness=-1`(클라이언트 영역 전체가 DWM 유리)임을 확인했다. GDI 자식 창은 알파 0으로 그려지므로 비침이 확실하다고 판단해 **메인 창의 Mica를 미리 껐다**: `WindowBackdropType=None` + 루트 Grid `RV.Color.Background`. 모달은 Mica를 유지하고, `ThemeService`가 테마를 적용할 때마다 메인 창은 바탕 없음, 열린 모달은 Mica로 다시 맞춘다. DESIGN-SYSTEM §2·§4.1·§6, ARCHITECTURE §6.1, PRD SH-04, M0-results V1에 반영했다.
  - 잠금 상태에서 UI Automation으로 확인한 것: 앱 시작과 모달(`ShellSmokeTests`·`ModalPlacementTests` 통과), 설정 모달을 연 채 테마 다크 → 라이트 → 다크 → 시스템 전환(예외 없음, 종료 코드 0, 임시 스크립트), 호스트 패널을 접근성 이름으로 찾음
  - 남은 것: 잠금 해제 후 `HostRenderingTests` 측정(Mica 상태는 `MainWindow.xaml`의 `WindowBackdropType`과 `ThemeService.MainBackdrop`을 임시로 Mica로 바꿔 같은 테스트로 잰다), 바뀐 바탕의 스냅샷 시각 검토
- 테스트: App 단위 201 → 255(LoggingOn·상태별 화면/문구/포커스 22, 포커스 정책 9, 닫기 경쟁 7, 레이아웃 3 + 불변식 5, 읽기 전용 5, 토큰·상태 점 소스 3), Infrastructure 93 → 94(잠긴 파일 = Inaccessible). UiTests +2(`HostRenderingTests` 라이트/다크). `FakeRdpSession`에 LoggingOn 단계(`BeginLoggingOn`, `BecomeConnected`가 Connecting에서 LoggingOn을 거침)
- 새 NuGet 패키지 없음. 문자열 +5(−1)
- verify: Fast 통과(단위 793: Core 155, App 255, Infrastructure 94, Rdp 289). Full은 빌드·단위·포맷까지 통과했고 UI 단계는 데스크톱 잠금으로 멈췄다(verify.ps1이 즉시 실패로 알린다). 잠금 상태에서 UI Automation만 쓰는 UI 테스트는 같은 뮤텍스를 잡고 직접 실행했다: `ModalPlacementTests` 통과(수정을 빼면 −19/−20px로 실패함을 재현), `ShellSmokeTests` 2개 통과. `HostRenderingTests`는 호스트를 찾는 단계까지 동작하고 캡처에서 멈췄다. 스냅샷은 다시 찍지 못했다
- 미검증: 잠금 해제 후 `verify.ps1 -Mode Full`(UI 테스트 전체, `HostRenderingTests` 측정, 스냅샷 — 특히 sessions-tabs·layout-modal·quick-connect 라이트/다크의 모달 위치와 단색 바탕 검토). 실 서버 필요: 원격 로그온 화면 입력과 포커스(QA-23·QA-24), 연결된 세션에서의 종료 경쟁(QA-18 4·4-1), 원격 화면의 실제 불투명성(QA-28)

### 2026-12-18 — MVP 재리뷰 수정 (rv-ui-dev, Rdp 한 건 포함)

- 문서 먼저: ARCHITECTURE §5(OnLoginComplete)·§6.3(포커스 규칙)·§7(종료), rdp/RDP-HOSTING-GUIDE §4, DESIGN-SYSTEM §2.3, plans/MVP.md §4.5, TESTING §3·QA-18(3-1)·QA-24(7·8단계)
- M1 [Major] 다른 앱에 갔다 오면 세션에 포커스가 없던 문제: 메인 창이 비활성일 때 원격 화면이 연결 중 화면을 막 대신하면(`SessionReadyEventArgs.RemoteWasShown`=false) '활성화되면 포커스' 대기 표시로 세션 Id를 남긴다. `SessionFocusRestorer`도 창이 비활성이라 포커스를 못 주면 남긴다(`DeferFocusUntilActivated`). 메인 창 `Activated` 뒤 Background 우선순위로 `SessionWorkspace.OnMainWindowActivated()`가 본다: 그 세션이 아직 활성이고 원격 화면을 보여 주며 닫는 중이 아니고, 모달이 없고, 어느 세션에도 포커스가 없으면 `FocusRequested`. 한 번 쓰면 지우고, 모달이 열려 있거나 창이 다시 비활성이면 남긴다. 탭 전환·이동(모든 `RequestFocus`)과 패널·탭 줄·원격 화면 클릭(`ActivatePane`)은 대기 표시를 지운다
- m1 포커스를 빼앗지 않기: 어느 세션이든 원격 화면에 포커스가 있으면 다시 주지 않는다(같은 세션 포함). 이미 보이던 원격 화면(로그온 → 바탕 화면, 자동 재연결)은 셸 컨트롤에 포커스가 있으면(`IKeyboardFocusState.ShellHasFocus`, Ctrl+Alt+←/→ 뒤의 사이드바 등) 가져오지 않는다. 로그온 화면이 처음 나타날 때는 셸 포커스를 보지 않는다(연결을 연 사이드바 버튼이 포커스를 가진 채 남는 경우가 있어서, QA-24 4단계). 이미 보이던 원격 화면이 창 비활성 중에 Ready가 되면 대기 표시를 남기지 않는다(Windows가 사용자의 포커스를 되돌린다). 기존 테스트 `ActiveSession_LogonScreenThenDesktop_GetsTheFocusEachTime` → `…_TakesTheFocusOnlyWhileNobodyHasIt`, `UserTypingIntoAnotherSession_KeepsTheFocus`의 "같은 세션이면 다시 포커스" 단언을 새 규칙으로 바꿨다
- m2 종료 흐름: `CloseAllAsync`는 닫기가 모두 즉시 끝나 세션이 0개면 경고 없이 끝난다. `Task.WhenAll`의 `Exception.InnerExceptions`를 모두 Error 로그로 남긴다(취소만 있으면 받은 예외 하나). `ShellViewModel.ConfirmExitAsync`는 예외를 내지 않는다: 세션 정리 실패는 로그 후 `true`, 질문 창을 띄우지 못하면 로그 후 '예'(사용자가 창을 닫으려 했다 — 세션은 안전한 순서로 닫는다). `MainWindow`도 예외를 로그로 남기고 창을 닫는다. `IsShuttingDown`(PropertyChanged 추가) 동안 사이드바 명령 7개와 `OpenRecentCommand`는 CanExecute=false, `FromSidebarAsync`·`OpenRecent`도 무시한다. `ShellViewModel`·`MainWindow` 생성자에 `ILogger<T>` 추가
- m3 테스트 스위치 `REMOTEVIEW_TEST_HOST_PROBE`: `#if DEBUG`에서만 환경 변수를 읽는다(Release는 `HostProbe => false`). 켜져 있으면 시작할 때 Warning 로그. 확인: Debug·Release 앱을 스위치를 켜고 임시 데이터 폴더로 실행 → Debug 로그에 경고 1줄, Release는 없음(둘 다 종료 코드 0). `dotnet build -c Release`(App) 경고 0
- m4 고대비: WPF-UI 4.3.0(153baad) 확인 결과 `WindowBackdrop.ApplyBackdrop`은 테마를 보지 않는다(고대비에서도 Mica를 건다). `WindowBackgroundManager.UpdateBackground`는 고대비에서 창과 소유 창에 None을 쓰지만 소유 창의 투명 배경은 그대로 두고, `FluentWindow.OnBackdropTypeChanged`(창을 만들 때도 실행)는 None + 불투명 배경(`RemoveBackdrop`)을 쓴다. 그래서 `ThemeService`는 고대비(앱 테마 HighContrast 또는 `SystemParameters.HighContrast`)이면 열린 모달에 Mica를 다시 걸지 않고 `RemoveBackdrop`(불투명)으로 맞춘다. 고대비에서 돌아오면 FluentWindow와 같은 순서(지원되면 `RemoveBackground` → `ApplyBackdrop`)로 Mica를 되살린다. 근거는 `ThemeService.ApplyWindowBackdrops` 주석
- R-Rdp: `OnLoginComplete`는 Connecting·LoggingOn·Reconnecting에서만 Connected로 바꾼다. Connected에서 오면 크기 재연결의 끝(그사이 크기만 맞춤), 그 밖의 상태(Idle·Disconnecting·Disconnected·Error)는 Information 로그만 남긴다(전에는 늦은 이벤트가 Error·Disconnected 세션을 Connected로 바꿀 수 있었다)
- U7(메인 창 Mica 측정): **못 했다.** 작업 내내(22시 39분 – 23시 9분 확인) 데스크톱이 잠겨 있었다(전경 창 LockApp). 메인 창은 지금처럼 Mica 없이 둔다. 잠금 해제 후 할 일은 spikes/M0-results.md §1.1
- 테스트: App 단위 255 → 268(M1 대기 표시 6, m1 셸 포커스 1, m2 종료 5, m3 소스 검사 1, 기존 4개 수정), Rdp 289 → 290(`LoginComplete_OutsideTheLogonSteps_KeepsTheStateAndIsOnlyLogged`). 새 NuGet 패키지 없음, 문자열 변경 없음
- verify: Fast 통과(단위 807: Core 155, App 268, Infrastructure 94, Rdp 290). Full은 빌드·단위·포맷까지 통과하고 UI 단계에서 잠금으로 멈췄다. 잠금 상태에서 UI Automation만 쓰는 UI 테스트를 같은 뮤텍스로 직접 실행: `ShellSmokeTests` 2개·`ModalPlacementTests` 1개 통과
- 미검증: 잠금 해제 후 `verify.ps1 -Mode Full`(UI 테스트 전체·스냅샷)과 U7 측정. 실 서버 필요: QA-24 7단계(다른 앱에 갔다 와서 바로 입력, Ctrl+W가 원격으로 감)·8단계(셸에 둔 포커스 유지), QA-18 3-1(종료 중 사이드바 비활성). 고대비 테마 전환 중 열린 모달의 모양은 화면으로 보지 못했다(잠금)

### 2026-12-18 — 세션 정리 견고화 (오케스트레이터)

- 재리뷰 중 발견: `SessionsChanged`·`LayoutChanged` 구독자 하나가 예외를 내면 `Remove`의 정리(레이아웃 → 뷰 → Dispose)가 중간에 끊겨 RDP 컨트롤이 해제되지 않을 수 있었다.
- 수정
  - 두 이벤트를 구독자별로 격리해 발생시킨다(`SessionWorkspace.Raise`, 실패는 Error 로그). Rdp 계층과 같은 방식이다.
  - `Remove`를 try/finally로 바꿔, 레이아웃·뷰 해제가 실패해도 구독 해제·Detach·Dispose·목록 제거가 항상 실행되게 했다. 실패는 닫기 Task로 전달된다.
  - `CloseAllAsync`는 즉시 끝난 닫기의 실패도 로그로 남긴다(추적되지 않아 사라지던 경로).
- 테스트
  - `SessionEventIsolationTests` 3개, `CloseAsync_ReleasingTheViewFails_StillDisposesTheRdpSession` 추가
  - `ConfirmExit_ClosingTheSessionsFails_LogsIt_AndStillExits`는 구독자 예외 대신 뷰 해제 실패로 시나리오를 바꿨다. 예전 방식은 격리 이후 종료 대기가 끝나지 않는다.
- 검증: `verify.ps1 -Mode Full`에서 빌드·단위 811(Core 155, App 272, Infrastructure 94, Rdp 290)·포맷 통과. UI 단계는 잠금 화면 때문에 멈췄다. `artifacts/publish`를 최신 코드로 다시 만들었다(23:34).
- 남은 일(잠금 해제 후): `verify.ps1 -Mode Full`(UI 테스트·스냅샷), U7 측정(spikes/M0-results.md §1.1)

### 2026-12-19 — M3 남은 검증: verify Full, U7 측정, 스냅샷 검토 (rv-ui-dev)

- 잠금 해제 상태(09시 11분 – 09시 36분)에서 UI 테스트를 4번 몰아서 실행했다: Mica 측정 2개, Full 3회. 테스트가 띄운 앱과 임시 데이터 폴더는 모두 정리됐다(남은 프로세스·폴더 없음). 세션은 `rv-smoke.invalid`에만 연결했다
- verify Full(수정 전, 09:15): 빌드·단위 811·포맷·UI 19(UiTests 10, Rdp 스모크 9) 통과. 리뷰 수정 이후 처음으로 UI 전체가 통과했다
- U7 측정(상세는 spikes/M0-results.md §1.1)
  - Mica(임시): 호스트 영역이 라이트 RGB(243, 243, 243), 다크 (32, 32, 32)로 사이드바의 창 바탕과 같았다. 검정 GDI 패널이 완전히 투명해져 바탕이 비쳤고 `HostRenderingTests`가 실패했다
  - 바탕 없음(현재): 라이트·다크 모두 RGB(0, 0, 0), 채널 최댓값 0으로 불투명했고 테스트가 통과했다
  - 판정: 메인 창 Mica는 끈 상태를 유지한다. `MainWindow.xaml`·`ThemeService.MainBackdrop`은 측정 뒤 원래대로 되돌렸다(SHA-256 같음)
- 스냅샷 검토(16개 화면 × 라이트/다크 + host-probe, DESIGN-SYSTEM §7)
  - 단색 바탕: 타이틀바·사이드바 #F3F3F3/#202020, 세션 영역 #F9F9F9/#252525와 1px 구분선·8px 모서리
  - 모달 위치: S(빠른 연결·레이아웃·세션 작업·확인), M(연결 편집), L(연결 목록·설정) 모두 메인 창 가운데(캡처 1278×798에서 가로 중심 639, 세로 중심 398–399)
  - 딤 레이어: 타이틀바·사이드바·탭 줄까지 고르게 덮는다(라이트 #F3F3F3 → #B6B6B6, 다크 #202020 → #131313). 편집 모달을 겹쳐 열면 아래의 목록 모달도 어두워진다
  - 탭 줄: 선택 탭은 Surface로 채우고 윗모서리가 둥글며 2px 밑줄이 있다(활성 패널은 강조색, 다른 패널은 구분선 색). 닫기 버튼, 오류 점의 `!`
  - 상태 화면: 오류 아이콘·요약·호스트·OS 설명(단어 단위 줄바꿈)·오류 코드·[다시 연결]·[닫기] 버튼. 분할 화면에서도 패널 가운데에 놓인다
- 고친 것: 다크 테마의 자리표시 글자
  - 문제: WPF-UI 다크 값(#BCBCBC–#C3C3C3, 약 70% 흰색)이 보조 텍스트(#ABABAB)보다 밝았다. 그래서 "예: 웹 서버 1", "컴퓨터 이름 또는 IP 주소", "저장된 암호 사용 중 …"이 입력한 값처럼 보였다. 라이트(#909090)는 보조 텍스트(#5F5F5F)보다 흐리다
  - 수정: `Tokens.Dark.xaml`에서 WPF-UI `TextControlPlaceholderForeground`를 WPF-UI `TextFillColorDisabled`(약 54% 흰색) 브러시로 덮었다. 결과는 #9A9A9A–#A4A4A4로, 입력 칸에서 4.8–5.7:1이며 보조 텍스트보다 흐리다. 라이트·고대비는 WPF-UI 값을 그대로 쓴다(라이트 #909090 유지 확인)
  - 첫 시도는 `<StaticResource x:Key="…" ResourceKey="RV.Color.TextDisabled"/>` 별칭이었다. 런타임에 교체하는 이 사전에서는 자리표시가 다른 브러시로 그려졌다(#1B1B1B, 바로 앞 항목 TextOnDanger의 색). 이 시도의 Full도 통과했으므로 색 문제는 스냅샷으로만 잡힌다. `RV.Color.Accent`와 같은 DynamicResource 색 참조로 바꿨다
  - 테스트: `PlaceholderTokenTests` 1개(다크에서 덮어쓰기, 라이트에는 없음, 토큰 파일에 StaticResource 별칭 없음). App 단위 272 → 273
- verify Full(수정 후, 09:34): 빌드·단위 812·포맷·UI 19 통과. 그 뒤 XAML 주석만 고쳤고 Fast 통과(09:35)
- 문서: spikes/M0-results.md V1·§1.1, DESIGN-SYSTEM §2·§4.1·§6, ROADMAP M0. 새 NuGet 패키지 없음, 문자열 변경 없음
- 미검증
  - 150% 배율(이 PC는 100% 모니터 두 대)
  - 실제 원격 화면의 불투명(QA-28, 실 서버 필요)
  - `artifacts/publish`는 2026-12-18 23:34 빌드라 다크 자리표시 수정이 들어 있지 않다

### 2026-12-19 — LY-07 분리 창 완료: 구현, UI 테스트 실패 원인, 실 서버 종단 간 테스트 (rv-ui-dev)

- 구현(계획 [plans/LY-07.md](plans/LY-07.md) D1–D11, 문서는 ADR-0003 '추가'·ARCHITECTURE §6.1–6.3·§7·DESIGN-SYSTEM §2.5·§3·§5·§6·TESTING QA-33)
  - 모델: `LayoutService.FloatingWindows`(창마다 패널 하나, 위치·크기 `ScreenRect` 물리 픽셀), `MainActivePaneId`와 `ActivePaneId`, `DetachSession`·`MoveSession`(창 사이)·`CloseFloating`·`CloseAllFloating`·`SetFloatingBounds`. 불변식: 세션은 정확히 한 패널에, 빈 분리 창은 없다
  - 뷰모델: `SessionWorkspace`(분리·합치기, 분리 창 활성화 = 활성 세션, 창별 포커스·대기 표시), `FloatingWindowViewModel`(제목, 합치기, ⋯, Ctrl+W·Ctrl+Tab·Ctrl+Shift+Tab·Ctrl+.·F11), 모달 소유자 `DialogOwner`
  - 뷰: `FloatingSessionWindow`(단색 FluentWindow, 타이틀바 32 = 아이콘·세션 이름 … 합치기·⋯·캡션 버튼, 본문 `PaneView`), `FloatingWindowManager`, `PaneView`(앱 창 밖에 놓으면 분리, 창끼리 드롭, 탭 하나뿐인 분리 창은 창을 옮김), `DialogService`(소유자 창 가운데·딤), `SessionFocusRestorer`·`KeyboardFocusState`(창별), `ThemeService`(분리 창도 바탕 없음·다크 테두리), `MainWindow`(종료 때 분리 창 정리)
  - 모달: 세션 작업 '새 창으로 분리'(분리 창의 유일한 탭이면 흐림, 이동 칩은 메인 창 패널), 레이아웃 '분리된 창 n개 모두 합치기'
  - 문자열 +8(262개), 토큰 `RV.Floating.*`·`RV.Size.TitleBarButton`. 새 NuGet 패키지 없음
  - 테스트: App 단위 273 → 338(`LayoutServiceFloatingTests` 23, `SessionWorkspaceFloatingTests` 21, `FloatingWindowTests` 16, 불변식 확장 외), UiTests `DetachedWindowTests`, `HostRenderingTests`에 분리 창 호스트, 스냅샷 +6장(`floating-window`·`floating-session-actions`·`layout-modal-floating` 라이트/다크)
- UI 테스트 실패 원인(`DetachedWindowTests` 4단계: 메인 창 밖으로 끈 'rv-smoke.invalid' 대신 'rv-smoke.invalid (2)'가 분리 창에 들어감)
  - 재현되지 않았다: 진단 테스트 1회와 원래 테스트 3회(수정 전), 수정 뒤 Full 1회와 단독 2회가 모두 통과했다. 진단 출력으로 본 사실: 분리 창을 닫아 복귀한 직후 메인 탭의 순서·UIA 이름·위치가 모델과 같았다('rv-smoke.invalid' x 2297, '(2)' x 2451). 누를 점의 UIA 요소는 끌 탭이었고, 앱 로그에서 분리된 세션도 그 탭의 세션이었다
  - 앱 코드: 끌 세션은 누른 탭 버튼의 DataContext로 정하고(`PreviewMouseLeftButtonDown`), 끌기도 그 탭에서만 시작한다. 선택된 탭이나 활성 세션은 쓰지 않는다. 그래서 앱 결함이 아니라고 판단했다
  - '(2)'가 분리되려면 누름이 78px 오른쪽 이웃 탭에 떨어져야 한다. FlaUI `Mouse.Down`은 포인터를 옮기고 100ms(`Wait.UntilInputIsProcessed` 기본값) 뒤에 따로 누른다. 실패한 실행(11:59–12:01)은 같은 단계까지 27초가 걸렸다(통과한 실행은 약 11초). 앱 창이 뜨는 오른쪽 모니터에는 사용자의 mRemoteNG 원격 세션이 있었다(드롭 지점 아래 창). 그래서 PC 앞에서 쓰던 마우스가 그 틈에 포인터를 민 것으로 본다. 실패한 실행의 로그는 테스트가 지워서 확증은 없다
  - 수정(테스트, 기대는 그대로): 정확한 지점에 누른다(`AppSession.LeftDownAt`·`ClickAt`. 포인터 이동과 누름을 SendInput 한 번으로 보내고, Windows는 그 사이에 다른 입력을 끼우지 않는다). 누르기 전에 그 점의 UIA 요소가 대상인지 확인한다(`AssertHitTarget`). 분리된 탭이 다르면 실패 메시지에 앱 로그의 열기·분리·합치기 줄을 붙인다. 단언 강화: 3단계 분리 창의 탭이 '(2)'인지, 창을 닫은 뒤 메인 탭 순서, 4단계 전 메인 창이 '(2)'를 보이는지(보이지 않는 탭을 끈다)
- SS-06 로그: `SessionWorkspace`가 원격 데스크톱 크기가 바뀔 때마다 Information 한 줄을 남긴다("Session {id}: remote desktop {W}x{H}"). 전에는 Rdp 계층의 Debug 줄뿐이라 파일 로그에 없었다. 연결이 끝나면 크기를 잊어 다음 연결의 크기도 남긴다(단위 테스트 1개, App 339)
- 실 서버 종단 간 테스트 `RealServerTests`(UiTests, `Category=Integration`, TESTING §4.3)
  - 내용: 임시 데이터 폴더, 연결 편집으로 저장 연결(직접 입력·암호 입력란·서버 인증 '연결'), 연결 목록에서 열기, '연결됨' 대기(최대 90초), 연결된 채로 프리셋 5단계 → 좌우에서 다른 패널로 이동 → 모달 2종 → 분리 → 합치기 → 다시 분리 → 분리 창 닫기 → 창 크기 줄이기(로그의 원격 해상도가 패널 크기를 따라감) → 종료(LocalUser, 종료 코드 0)
  - 단계마다: 탭 '연결됨', 로그에 끊김·재연결·Error 전이 없음, 호스트 핸들 created 1·destroyed 0, 원격 화면 캡처(`artifacts/integration/app-real-*.png`)가 단색·투명이 아님(색 12가지 이상, 최빈색 97% 이하)
  - 암호: 환경 변수 → 암호 입력란으로만 간다. 출력·메시지는 암호·호스트·사용자를 가린다. 로그 텍스트는 단언 값으로 넘기지 않는다. 끝에 데이터 폴더의 모든 파일(로그 전체 포함)에 암호가 없는지 단언한다
  - 실제 입력 없이 UI Automation만 쓴다(원격 화면으로 키·클릭이 가지 않는다). 캡처 때만 세션이 있는 창을 앞으로 가져온다
  - 확인: 변수 없이 Skip. `rv-smoke.invalid`와 더미 값으로 흐름만 실행 → 편집기 보안 섹션·목록 연결까지 통과하고 연결 단계에서 의도대로 실패(DNS 260, 0.2초)
  - 실행(오케스트레이터): `dotnet test tests/RemoteView.UiTests --no-build --filter "FullyQualifiedName~RealServer"`(환경 변수는 TESTING §4.1). 결과는 아직 없다
- 스냅샷 검토(DESIGN-SYSTEM §7): `floating-window`·`floating-session-actions`·`layout-modal-floating`·`host-probe-floating`(라이트/다크)을 열어 봤다
  - 분리 창 색은 토큰과 같다. 라이트는 타이틀바 #F3F3F3 · 구분선 #E5E5E5 · 탭 줄 #F9F9F9 · 세션 #FFFFFF · 밑줄 #0067C0, 다크는 #202020 · #3A3A3A · #252525 · #2B2B2B · #4CC2FF
  - 명령 버튼(합치기·⋯)은 40 × 32로 캡션 버튼과 한 줄로 이어진다. 세션 작업 모달은 분리 창 가운데에 뜨고(중심 오차 1px 이내) 분리 창만 어둡게 한다
  - 레이아웃 모달 '모두 합치기' 행은 세션 작업의 동작 행과 아이콘 크기·여백·구분선 간격이 같다. 분리 창 호스트는 라이트·다크 모두 RGB(0, 0, 0)으로 불투명하고 메인 창 패널과 크기가 같다(+32px 위치)
  - 고칠 곳이 없어 UI는 바꾸지 않았다
- verify: Full 통과 2회(빌드·단위 878·포맷·UI 20, 12:33과 최종 코드로 12:41). 실행이 끝난 뒤 남은 앱 프로세스는 없다
- 미검증: 150% 배율(이 PC는 100% 모니터 두 대), 연결된 세션의 분리·복귀(`RealServerTests` 실행 전), 세션 2개·10회 반복·다중 모니터·배율이 다른 모니터·분리 창 전체 화면(QA-33)

### 2026-12-19 — 실서버 검증 (오케스트레이터)

- 사용자가 테스트 RDP 서버를 제공했다(접속 정보는 기록하지 않는다). 이 PC가 아닌 것과 TCP 3389 도달을 먼저 확인했다.
- `RdpRealServerTests`(신규, Category=Integration): STA 폼에서 실제 로그인 → 원격 화면 캡처(색 3,000여 종) → `UpdateDisplay` 800×600→1024×720 일치 → 다른 최상위 창으로 SetParent 후 복귀까지 연결 유지(호스트 생성 1/파괴 0) → CloseAsync → Disconnected(LocalUser)
- `RealServerTests`(앱 종단 간, LY-07 마무리 에이전트가 작성): 1.0초 만에 연결 → 프리셋 5종·패널 이동·모달·분리/합치기/다시 분리/분리 창 닫기 매 단계 연결됨 → 창 크기 변경에 원격 해상도 990×615 → 종료 시 끊김 사유 1(LocalUser), 종료 코드 0
- 발견·수정: 종료 때 RequestClose(WaitForEvents) → OnConfirmClose 뒤 우리가 다시 Disconnect를 불러 E_FAIL이 났고, OnDisconnected 전에 해제했다. → rv-rdp-dev가 확인 뒤에는 컨트롤이 스스로 끊는 것을 기다리도록 고침(Rdp 단위 +13). 재실행에서 두 실서버 테스트 모두 통과
- 테스트 보조: `RealServerTests`가 끝날 때 앱 로그를 `artifacts/integration/`에 남긴다(진단용, 암호 없음 단언)
- 문서: RDP-FEATURE-MATRIX(실서버로 확인된 8행 ☑), spikes/M0-results(V1·V4·V5 ☑, V6·V12 실서버 결과)

### 2026-12-19 — M4 5단계: 자격 증명·폴더 기본값·백업 UI (rv-ui-dev)

- 구현([plans/M4.md](plans/M4.md) §4.8 '5단계 구현 확정', DESIGN-SYSTEM §3.1–3.3)
  - 자격 증명 선택(CM-07): `CredentialsSectionViewModel` + `Views/Modals/Editor/CredentialsSectionView`를 연결 편집 '기본'과 폴더 편집 '자격 증명'이 같이 쓴다. 콤보 4방식(상위 설정 사용/연결 시 묻기/직접 입력/프로필), 상속 요약과 출처("프로필 '운영 관리자' ← 운영"), 프로필 콤보 + 레이블 줄의 [새 프로필](프로필 편집 모달을 위에 열고 저장하면 고름) + 계정 미리 보기(암호는 보여 주지 않음), 없어진 프로필은 "프로필을 찾을 수 없음"(저장해도 참조 유지). 상속·프로필에서 직접 입력·묻기로 바꾸면 빈 사용자 이름·도메인만 채우고 암호는 옮기지 않는다. 연결 편집기는 물려받을 값을 `ResolveInherited`(펼치지 않은 그룹)로 구한다
  - 폴더 편집 모달(M, CM-08): `FolderEditorViewModel` — 기본(이름, 위치·포함 정보 카드) · 자격 증명 · 디스플레이 · 로컬 리소스 · 보안. 디스플레이·로컬 리소스·보안 화면은 연결 편집기에서 떼어 낸 공용 섹션 뷰다(AutomationId 접두어는 섹션 VM의 `AutomationPrefix`). 환경·게이트웨이 그룹은 그대로 남긴다. 연결 목록에서 폴더 [편집]으로 연다(F2는 이름 바꾸기)
  - 프로필 편집 모달(S): `CredentialProfileEditorViewModel` — 이름(필수, 대소문자·공백 무시 중복 오류)·사용자 이름·도메인·암호(보기 토글, 저장 시 보호, 저장된 암호는 유지/교체/지우기)
  - 설정: '자격 증명 프로필'(`ProfileListViewModel`: 이름·계정·사용 수, 새로 만들기·편집·삭제. 삭제 확인 "{n}개 연결이 '연결 시 묻기'로 바뀝니다…", 폴더도 따로 셈) · '백업'(`BackupListViewModel`: 섹션을 처음 열 때 백그라운드로 `ListBackups`·`TryInspect`, 시각(초)·내용·크기, 읽을 수 없는 백업은 경고 아이콘·복원 불가, 복원 확인 → 결과 안내)
  - `ICatalogService.RestoreBackupAsync`(진행 중 저장을 기다림 → 백그라운드 복원 → Load, 실패는 종류별 안내·무변경)와 `ReadOnlyChanged`(복원으로 읽기 전용이 풀리면 셸 '새 연결'·연결 목록 명령이 다시 켜짐). DI는 `JsonConnectionStore` 한 인스턴스를 `IConnectionStore`·`IConnectionBackupStore`로 등록
  - 손상 파일 안내: 시작 시 손상·새 버전이고 백업이 있으면 오류 창 대신 "…백업에서 복원할까요?" → 설정 '백업'(`ShellViewModel.ReportLoadFailureAsync`). 잠긴 파일·백업 없음은 예전 오류 창. 연결 목록 안내 막대에 [백업에서 복원…] 링크
  - 공용: `FormField.Accessory`(레이블 줄 오른쪽 링크 — [새 프로필]·[저장된 암호 지우기], 연결 편집 '기본'이 한 줄 짧아짐), ComboBox 검증 스타일과 항목 자동화 이름(`RV.ComboItem.*`), `RV.List`·`RV.ListRow`·`RV.Notice`·`RV.WrapCaption`, `KeepAllText.KeepLineBreaks`(확인·오류 모달 메시지가 단어 단위로만 줄바꿈하고 줄바꿈으로 문단을 나눔. 기본값은 예전 동작). SettingsView.xaml의 깨진 주석을 복구했다
  - 문자열 262 → 321개. 새 NuGet 패키지 없음, 사이드바 버튼 그대로
- 테스트
  - App 단위 339 → 435: `CredentialsSectionViewModelTests` 20(4방식 Load·Build, 저장된 암호 무복호화, 전환·채우기, 프로필 필수, 새 프로필), `FolderEditorViewModelTests` 13(`Load_OwnAndInheritedGroups`, `Save_ChangesOnlyTheFolderSettings`, `ChildConnections_ResolveTheNewDefaults` 외), `CredentialProfileEditorViewModelTests` 14 + `ProfileSessionTests` 2(`ProfileUpdate_MarksOpenSessionsWithNewSettings`), `ProfileListViewModelTests` 14, `BackupListViewModelTests` 15, `CatalogServiceRestoreTests` 5(`RestoreBackupAsync_ReloadsAndLeavesReadOnly`, 저장 대기), `ShellRestoreOfferTests` 7(`StartupLoadFailure_OffersRestore` 외), 연결 목록 폴더 편집·복원 링크 6. 기존 `ConnectionEditorViewModelTests`의 자격 증명 단언은 4방식 계약(`Credentials.Choice`)으로 바꿨다. 테스트 지원: 메모리 저장소가 백업 저장소도 겸함, `FakeDialogService.OnShowAsync`, `TestApp.UseRealModals`
  - UiTests 11 → 13: `ProfilesFoldersBackupsTests`(프로필 만들기 → jump-host에 프로필 지정(콤보) → 운영 폴더 자격 증명·보안 기본값 → db-01 편집기의 출처 "← 운영" → 저장 파일에 평문 없음 → 첫 백업 복원 / 손상 파일로 시작 → 복원 안내 → 백업 복원 → 읽기 전용 해제, `connections.unreadable-*.json` 원본 그대로). 스냅샷 +7화면 × 라이트/다크(`connection-editor-inherited`·`-profile`, `folder-editor`·`-credentials`, `profile-editor`, `settings-profiles`, `settings-backups`) + 라이트 2(`startup-restore-offer`, `settings-backups-readonly`). `TestData.Seed`에 프로필 2개와 이전 저장 2번(백업 2개). 새 직접 입력 선택은 `AppSession.SelectComboItem`(ShellSmoke·RealServer 테스트도 갱신)
  - UI Automation 주의: 컨트롤 템플릿 안의 TextBlock(FormField 힌트, InheritHeader 출처)과 Border의 AutomationId는 UI 테스트에서 찾을 수 없었다. 그래서 계정 미리 보기·안내 막대의 AutomationId는 템플릿 밖 텍스트에 둔다(기존 `Modal.ConnectionList.ReadOnly`도 텍스트로 옮김)
- 스냅샷 검토(DESIGN-SYSTEM §7): 연결 편집 '기본'은 직접 입력에서도 스크롤 없이 모두 보인다(필드 10개 화면 안 단언). 고친 것 — 프로필 행 아이콘(`PersonKey16`이 글꼴에 없어 빈칸 → `Person16`), 설정 섹션 안내가 음절 단위로 끊김(→ 안내를 제목 아래 전체 폭 + `KeepAllText`), 확인 창 메시지 "보존|합니다" 끊김(→ `KeepLineBreaks`), 폴더 편집 '자격 증명' 페이지의 레이블 중복(→ 콤보 레이블 '방식'), [저장된 암호 지우기]를 레이블 줄로. 라이트·다크 모두 토큰 색만 쓰고 대비 문제 없음
- verify: Full 통과(빌드·단위 1754(App 435, Core 689, Rdp 303, Infrastructure 327)·포맷·UI 22(UiTests 13, Rdp 스모크 9)). UI 테스트가 띄운 앱은 모두 닫혔다(남은 프로세스 0). 세션은 `rv-smoke.invalid`에만 연결했다
- 미검증: 150% 배율(이 PC는 100%), 새 화면의 실제 키보드 조작(UI 테스트는 UI Automation만 씀. 탭 순서·Enter/Del 바인딩은 구현), 실 서버에서 프로필 반영(QA-32), 사용자 데이터 크기의 백업 복원·잠긴 파일(QA-31)

### 2026-12-19 — M4 6a: 연결 목록 — 다중 선택·일괄 연결(중지)·모두/최근·복제·.rdp 내보내기 (rv-ui-dev)

- 시작 상태: 이전 실행(15:56–16:31, 중간에 끊김)이 6단계 코드를 상당 부분 만들어 두었다. 6a 부분(VM의 다중 선택, `SessionWorkspace.OpenSequentially`, 모두/최근, ⋯·행 메뉴, 복제, 내보내기, `IFileDialogService`·`FileDialogService`·`ScriptedFileDialogService`)과 **6b 부분**(가져오기 모달 `ImportViewModel`/`ImportView`, 설정 '가져오기/내보내기' `ImportExportViewModel`/View, 빈 상태·⋯·첫 실행의 가져오기 진입점, `ImportViewModelTests`·`ImportFlowTests`·UI `ImportExportTests`)이 있었고, 빌드·단위 테스트는 통과(App 535), UI는 확인되지 않은 상태였다. 이번에는 6a를 검토·완성했다. 6b 코드는 손대지 않았다(6a 변경에 맞춰 `ImportExportTests`의 폴더 내보내기 단언과 행 찾기 도우미만 고침). 6b에서 검토·마무리한다.
- 문서 먼저: plans/M4.md §4.8 '6단계 나눔'·'6a 구현 확정'(계약 보강)·§2 수용 기준 표, PRD CM-05·CM-10, DESIGN-SYSTEM §3.1(푸터 완료 상태)·§3.2 '연결 목록 상세', ARCHITECTURE §7(일괄 연결 대기열), TESTING §3·QA-30(신규)·QA-32
- 구현
  - 일괄 연결 취소(한 가지): `ISessionWorkspace.PendingBatchCount`·`CancelBatch()`·`BatchChanged`. 대기열은 작업 공간이 가져 목록을 닫아도 1초 간격으로 계속 연다. 일괄 연결 중에 연결 목록을 열면 안내 막대 "남은 연결 n개를 1초 간격으로 여는 중입니다" + [중지](`Modal.ConnectionList.BatchNotice`·`.StopBatch`). [중지]하면 남은 연결을 버리고 푸터에 "일괄 연결을 멈췄습니다 · 열지 않은 연결 n개". 경합: 타이머가 UI 스레드로 넘긴 차례는 그 타이머가 아직 현재 타이머일 때만 실행한다(토큰). 중지 직후 새 일괄 연결을 시작해도 간격이 줄지 않는다. 한 연결을 여는 중에 예외가 나도(앱 처리기가 알림) 나머지는 제 차례에 연다(전에는 대기열이 멈춰 안내가 계속 남을 수 있었다). 10개 초과 확인 문구에 [중지] 안내를 넣었다
  - 푸터 완료 상태: `ModalViewModel.IsFooterNoteSuccess` + ModalWindow 푸터의 체크 아이콘(`CheckmarkCircle16`, Status.Connected)·TextPrimary. .rdp 내보내기는 확인 모달 대신 "web-01.rdp로 내보냈습니다 · 암호는 넣지 않았습니다" / "연결 n개를 'dev' 폴더에 내보냈습니다 · …"(전에는 여러 개일 때만 정보 모달). 다음 선택에서 요약으로 돌아간다. 실패는 그대로 오류 모달
  - 읽기 전용: `OnReadOnlyChanged`가 내보내기·[중지]도 다시 알린다. 둘 다 연결 파일을 바꾸지 않아 연결처럼 켜 둔다. 바꾸는 명령(새 연결·새 폴더·편집·이름 바꾸기·삭제·복제·폴더 편집·가져오기)은 꺼진다
  - 행 메뉴 '연결'에 Enter 표시. 문자열 +7(`ConnectionList_BatchRunning`·`StopBatch`·`StopBatchToolTip`·`BatchStopped`, `Shortcut_Connect`, `Export_DoneOne`·`DoneMany`), −2(`Export_DoneTitle`·`DoneMessage`). 새 NuGet 패키지 없음, 사이드바 버튼 그대로
  - 스냅샷 검토로 고친 것: 트리의 모든 연결 이름 뒤에 " ·"가 붙었다(최근 보기용 폴더 경로 Run의 StringFormat이 null에도 적용됨 → `TargetNullValue=''`). 일괄 연결 안내 아이콘이 엉뚱한 글리프("Γ")로 그려졌다(`PlugConnected16` → `PlugConnected20`). ⋯ 메뉴가 버튼 왼쪽 끝에 맞춰 열려 모달 오른쪽 밖으로 130px 넘게 삐져나갔다(→ 버튼 아래 오른쪽 끝 맞춤. `PlacementMode.Left` + 버튼 크기만큼 오프셋. 메뉴 크기로 계산하는 `CustomPopupPlacementCallback`은 메뉴가 늦게 측정되어 30px 어긋났다)
- 검증 중 찾아 고친 LY-07 결함(분리 창, `DetachedWindowTests`가 Full 2·3회차와 단독 실행에서 4단계 실패)
  - 원인 1: 탭을 앱 창 밖에 놓았는데 드롭 지점 아래의 다른 앱(이 PC에서는 최대화된 VS Code)이 끌기를 받아 `DoDragDrop`이 Move를 돌려주면 분리하지 않았다(DESIGN-SYSTEM §2.2 "다른 앱 창 위에 놓으면 분리"와 다름). → Esc가 아니면 놓은 곳으로 판단한다: 앱 창 위면 아무 일 없음(탭 줄·빈 패널이 받았거나 세션 영역), 그 밖이면 분리(`PaneView`)
  - 원인 2: 메인 창이 주 모니터 오른쪽 끝 가까이라 새 창(패널 크기)이 대부분 옆 모니터에 걸쳤고, 작업 영역 맞춤이 창을 옆 모니터로 옮겨 드롭 지점을 덮지 않았다. → 드래그로 분리할 때는 놓은 점의 모니터 안으로 맞춘다(`NativeMethods.FitToWorkArea(rect, point)`)
  - 1회차 Full에서는 통과했다(그때 마우스가 있던 모니터·VS Code 배치가 달랐던 것으로 본다)
- 테스트
  - App 단위 535 → 547: `SessionWorkspaceBatchTests` +5(대기 수와 `BatchChanged`, 중지, 진행 중이 아닐 때 중지, UI 스레드로 넘어간 늦은 차례 무시, 여는 중 예외가 나도 나머지는 제 차례), `ConnectionListSelectionTests` +7(안내 막대와 [중지], 닫힌 목록은 듣지 않음, 실제 작업 공간으로 목록을 닫은 뒤에도 1초 간격·트리 순서, 다시 연 목록의 [중지], 실패한 재로드로 읽기 전용이 되면 CanExecute 재알림, 여러 행 내보내기(폴더 대화 상자·개수), 빈 폴더 내보내기 비활성). 기존 내보내기 테스트 4개는 푸터 상태로 단언을 바꿨다
  - UiTests 16 → 18: `BatchConnectTests` +1(연결 10개 폴더 → 다시 연 목록의 안내 → [중지] → 2.5초 동안 더 열리지 않음 → 다크로 폴더 다시 → 남은 것만, 호스트 생성 10), 새 `ConnectionListCommandTests`(행 메뉴 복제(실제 오른쪽 클릭) → Ctrl+D → 실제 마우스 클릭·Shift+클릭·Ctrl+클릭 → 선택 안 오른쪽 클릭은 선택 유지 → 행 메뉴 내보내기 → 파일·푸터). `SnapshotTests`에 `connection-list-menu`(라이트/다크, 오른쪽 클릭 → Esc). 새 스냅샷 `connection-list-batch-light|dark`, `connection-list-exported-light`. `AppSession.RightClick`·`Click(…, modifier)`·`IsMenuItemShown`
  - UI 테스트 도우미 수정: `ImportExportTests.TreeItem`이 트리를 처음에 한 번만 찾아서, 복제 직후 UI Automation이 트리를 한 번 놓치면 15초 동안 null이었다(1회차 `ConnectionListCommandTests` 실패). 시도마다 트리를 다시 찾는다. `BatchConnectTests`의 호스트 수 단언은 마지막 세션의 호스트가 만들어질 때까지 기다린다(열림 로그 직후에 세면 9)
  - 파일 대화 상자: UI 테스트는 `REMOTEVIEW_TEST_FILE_DIALOG`(Debug 전용 테스트 스위치) 답 파일을 쓴다. 공용 대화 상자는 Windows 버전·셸 확장·언어마다 구조가 달라 UI Automation 조작이 불안정하고 사용자의 파일 시스템 UI를 건드리기 때문이다. 실제 대화 상자는 QA-30(신규)
- 스냅샷 검토(DESIGN-SYSTEM §7, 라이트/다크): `connection-list-multi`(세 행: 옅은 채움 + 강조색 막대, 현재 행 1px 강조 테두리, 편집·이름 바꾸기 흐림, 푸터 "· 3개 선택됨", 기본 버튼 "3개 연결"), `connection-list-menu`(행 메뉴 "3개 연결 Enter" / 편집·이름 바꾸기·복제·폴더 편집 흐림 / 삭제 Del), `connection-list-recent`(최근순, "db-01 · 운영", 최상위는 경로 없음), `connection-list-more`, `connection-list-batch`(안내 막대: 강조색 플러그 아이콘·문구·[중지] 링크, 읽기 전용 막대와 같은 모양), `connection-list-exported`(초록 체크 + 본문색 한 줄). 색은 모두 토큰이고 다크에서도 대비 문제 없음. 탭 줄 위에 "탭 닫기 (Ctrl+W)" 툴팁이 찍힌 컷이 한 번 있었다(테스트 중 실제 포인터 위치, 앱 문제 아님)
- verify: 1회차 Full(17:5x) — 빌드·단위 1865·포맷 통과, UI 실패 2(위 테스트 도우미·호스트 수 경합). 2·3회차 — UI 실패 1(`DetachedWindowTests`, 위 LY-07 결함, 단독 실행에서도 재현). 원인 1을 고친 단독 실행에서는 분리 창이 열렸고 위치 단언(원인 2)에서 실패했다. 원인 2를 고친 뒤의 실행은 PC가 잠겨(LockApp, 18:19–18:45 계속) UI 단계 전에 멈췄다. 마지막 코드로 Fast 통과(빌드·단위 1866: App 547, Core 689, Rdp 303, Infrastructure 327). 포맷 검사는 LY-07 수정 뒤의 실행에서 통과. UI 테스트가 띄운 앱은 모두 닫혔다(남은 프로세스 0). 세션은 `rv-smoke.invalid`에만 연결했다
- 미검증: (잠금 해제 뒤) 마지막 코드의 Full — 특히 LY-07 두 번째 수정(놓은 점의 모니터)과 ⋯ 메뉴 오른쪽 끝 맞춤 스냅샷. 150% 배율. 실제 Windows 저장·폴더 대화 상자와 mstsc(QA-30). 실 서버 일괄 연결(QA-32 5단계)

### 2026-12-19 — Google 원격(GR) 하네스 (rv-architect)

- 같은 날 사용자 결정('Google 원격 데스크톱도 지원')에 따라 개발 전에 계획·결정·요구사항·설계 문서를 썼다. src·tests는 바꾸지 않았다.
- 만든 문서
  - [plans/GR.md](plans/GR.md): 범위, 결정 D1–D16, GR-S0 스파이크와 분기, 수용 기준 → 검증, 단계, 계약, 위험, 열린 질문
  - [adr/0006-google-remote-desktop.md](adr/0006-google-remote-desktop.md): 상태 '제안'
- 고친 문서
  - PRD: §1, §3.7 GR-01–09, ST-01, NFR-01, §5 Q8–Q13
  - ARCHITECTURE: §1, §2, §3(스키마 v3), §4(WebView2 폴더), §5A(신규), §6.2, §6.3, §7, §8
  - DESIGN-SYSTEM: §2.6, §3.2, '연결 편집 — Google 원격'·'구성 요소 상세'·'설정 Google 원격', §6
  - ROADMAP: M7(M4 다음에 진행)
  - TESTING: §3 테스트 스위치, §5.2, QA-40–44
  - ADR-0001·0003·0005, RDP-FEATURE-MATRIX, RDP-HOSTING-GUIDE: 한 줄씩
- 이 PC 사전 확인(읽기만)
  - WebView2 런타임 159.0.4402.55(HKLM WOW6432Node EdgeUpdate `pv`), Edge 159.0.4402.55, Chrome 159.0.8154.108(App Paths)
  - CRD 호스트는 서비스 `chromoting`으로 감지한다. Google 원격에도 '이 PC로는 연결하지 않는다' 규칙을 둔다(지금 쓰는 콘솔 세션이 끊길 수 있다).
  - 기본 https 처리기의 레지스트리 값이 `UserChoice`=Edge, `UserChoiceLatest`=Chrome으로 다르다. 그래서 감지는 `AssocQueryString`으로 한다.
  - NuGet 캐시의 `Microsoft.Web.WebView2` 1.0.2592.51: 관리 어셈블리 3개 약 0.66MB + x64 로더 0.16MB, BSD 3-Clause 형식 라이선스. 계획에 쓴 WebView2 멤버 이름은 모두 SDK XML 문서에 있다.
- 다음: M4 마무리 → GR-S0(사용자 참여) → 1단계(rv-core-dev)
- 오케스트레이터 몫(아키텍트가 고치지 않는 파일)
  - CLAUDE.md: 기술 스택(WebView2는 3단계를 할 때), 규칙 7·9
  - `.claude/skills/rv-feature`의 인자 범위(M7), `.claude/agents/rv-ui-dev.md`의 책임 범위(`App/GoogleRemote`)
  - README 소개 문장

### 2026-12-19 — M4 6b: 가져오기 모달과 설정 '가져오기/내보내기' (rv-ui-dev)

- 시작 상태: 이전 실행이 6b 코드를 만들어 두었다(가져오기 모달 `ImportViewModel`/`ImportView`, 설정 섹션 `ImportExportViewModel`/View, 첫 실행 빈 상태·빈 연결 목록·⋯의 진입점, `CatalogService.ImportAsync`, `ImportViewModelTests`·`ImportFlowTests`, UI `ImportExportTests`·스냅샷). Fast 통과(1866) 상태에서 plans/M4.md §4.8·DESIGN-SYSTEM과 대조해 검토하고 마무리했다.
- 검토 결과 그대로 둔 것: 단계 전이와 단계별 푸터 버튼, 파일 읽기·잠금 해제·`BuildPlan`·.rdp 읽기의 `Task.Run`과 UI 스레드 커밋, 진행률(`Progress<ImportProgress>`), 마스터 암호 재시도(시도마다 입력란을 비우고 다시 입력하면 오류가 사라짐), 오류 종류(Kind·Detail)별 문구와 로그(Kind·Detail만, 파일 이름 없음), D4 기본 위치, 전부 아니면 무변경 커밋(저장 실패면 추가한 노드를 지우고 미리 보기로), 닫을 때 정리(토큰 취소·입력란 비움·실행 중인 단계가 돌아온 뒤 세션 Dispose), 첫 실행 빈 상태와 빈 연결 목록의 'mRemoteNG에서 가져오기' 링크(파일을 먼저 고름)
- 고친 것
  - 이슈 문구: `OptionNotSupported`가 속성 이름("StartProgram", "loadbalanceinfo")을 그대로 보였다 → 편집기·기능 표의 이름(시작 프로그램, 로드 밸런스 정보, 제한된 관리 모드, Remote Credential Guard, 연결 전·후 외부 도구, 오디오 품질, 유휴 시간 제한). 값을 바꾼 .rdp 키(`keyboardhook` 3, `gatewayusagemethod` 3)는 "옵션을 뺌"이라고 틀리게 말했다 → 바뀐 값을 말한다("…'RemoteApp에서만'을 '전체 화면에서만'으로 바꿈"). 일부 상속 고정 문구는 편집기 용어('상위 설정')로, 고정 해상도 문구는 분명하게 고쳤다
  - 마스터 암호 안내가 "mRemoteNG의 옵션 → 보안에서 정한 암호"였다. 옵션 → 보안은 암호화 방식이고 마스터 암호는 연결 트리 루트의 'Password protect'로 정한다 → "mRemoteNG에서 연결 파일에 정한 암호(Password protect)"
  - 문제 목록 순서: 파일 전체(새 형식 경고) → 건너뜀 → 경고. 전에는 건너뜀이 먼저라 건너뜀이 많으면 새 형식 경고가 묻혔다
  - D4 보강: 최상위에 같은 이름이 있으면 "mRemoteNG 가져오기 (2)" …(`FreeFolderName`). 전에는 두 번 가져오면 같은 이름의 폴더가 둘 생겼다
  - 가져오는 중(추가 뒤 저장)에는 [취소]를 두지 않는다. 누르면 모달만 닫히고 가져오기는 그대로 저장되어 오해를 불렀다
  - 실패 → [다른 파일 선택] → 취소로 원본 선택에 돌아오면 첫 원본 카드에 포커스를 준다(사라진 버튼에 남던 것)
  - 테스트 스위치 `REMOTEVIEW_TEST_IMPORT_HOLD=<해제 파일>`(Debug 전용, 켜지면 시작 로그 Warning, `HeldMremoteNgImporter`가 실제 서비스를 감쌈): mRemoteNG 가져오기가 첫 진행률 보고(암호 0/n) 직후 해제 파일이 생기거나 취소될 때까지 멈춘다. 실제 파일은 몇 밀리초 만에 풀려서 진행 단계 스냅샷과 그 [취소]를 UI 테스트로 볼 방법이 없었다
  - 문자열 +12(`Import_FolderNumbered`, `Import_Issue_KeyboardHookRemoteApp`·`GatewayDefaultSettings`, `Import_Option_*` 9), 바꿈 4. 새 NuGet 패키지 없음, 사이드바 버튼 그대로
- 테스트
  - App 단위 547 → 569: `ImportViewModelTests` +17(옵션 이름 Theory 12, 바뀐 값 문구, 문제 목록 순서, `FreeFolderName`, 두 번째 가져오기의 폴더 이름과 완료 문구, 저장 중 [취소] 없음), `HeldMremoteNgImporterTests` 4(첫 보고에서 멈춤 → 취소면 OperationCanceledException, 해제 파일, 암호 없음, 나머지 통과), `TestSwitchTests` +1(Debug 전용·시작 경고). 기존 단언 1개(옵션 이름)는 새 문구로 바꿨다. 테스트 지원: 메모리 저장소 `SaveGate`·`SaveStarted`
  - UiTests: `ImportExportTests` +1 `MremoteNg_CancelWhileDecrypting_ChangesNothing`(진행 단계의 막대·"0 / 1"·[취소]만 → [취소] → 로그 "cancelled; nothing changed", 목록·`connections.json` 해시 그대로). `SnapshotTests`에 `import-failed`·`import-progress`(라이트/다크), 마지막 단계로 `import-done-dark`
- 문서: plans/M4.md §2·§4.8 '6b 구현 확정', DESIGN-SYSTEM §2.4·§3.2(가져오기 행, 설정 '가져오기/내보내기', '가져오기 상세'), TESTING §3·§5.2·QA-29(대화 상자·오류 문구·폴더 번호)·QA-30(6–7단계: mstsc가 저장한 파일 가져오기), ROADMAP M4
- verify: Fast 통과(빌드·단위 1888: App 569, Core 689, Rdp 303, Infrastructure 327), `dotnet format --verify-no-changes` 통과. **UI 테스트(Full)와 스냅샷 검토는 하지 못했다**: 이 작업 내내(18:5x–20:08, 15초 간격으로 확인) 데스크톱이 잠겨 있었다(전경 창 LockApp). 6a의 LY-07 수정 두 개(`DetachedWindowTests`)도 아직 Full로 확인되지 않았다
- 미검증: (잠금 해제 뒤) `verify.ps1 -Mode Full` — 특히 `DetachedWindowTests`(LY-07 수정), `BatchConnectTests`, `ConnectionListCommandTests`, `ImportExportTests`(새 취소 테스트 포함), 스냅샷 `settings-import`·`import-*`·`connection-list-more`의 DESIGN-SYSTEM §7 검토. 150% 배율. 실제 Windows 열기 대화 상자와 사용자 confCons.xml(QA-29), mstsc가 저장한 .rdp 가져오기(QA-30 6–7단계)

### 2026-12-19 — M7 GR 1단계: Core·Infrastructure (rv-core-dev)

- 범위: [plans/GR.md](plans/GR.md) §4 1단계, 계약 §5.1–5.4(이름 그대로). GR-S0 스파이크 전이라 기본 가정 L-1(장치 링크 `/access/session/<id>`)·A-1로 했다. App·Rdp는 고치지 않았고 그대로 컴파일된다
- 문서 먼저·함께: GR.md §5.1–5.4 '1단계 구현 확정'(로그인 거부 경로·허용 호스트는 '잠정(S0-1 확인 필요)'), ARCHITECTURE §1–§4·§5A, ROADMAP M7 1단계 체크
- Core
  - 모델: `ConnectionProtocol`·`GoogleRemoteLaunch`·`BrowserPreference`, `GoogleRemoteSettings`(ToString은 장치 id 끝 8자만), `ConnectionNode.Protocol/GoogleRemote`, `ResolvedConnection.Protocol/GoogleRemote`, `AppSettings.GoogleRemoteDefaultLaunch/GoogleRemoteBrowser`와 `Clone()`, `ConnectionDocument.CurrentSchemaVersion` = 3
  - `GoogleRemoteLink`(정규화·시작 주소·페이지 분류·ShortId — 링크 형식과 분류 규칙은 이 한 곳에만), `ComponentLinks`(공식 https 4개)
  - 검증(`ValidationFields.GoogleRemote`·`GoogleRemoteDeviceUrl`), 카탈로그(정규화, 종류 변경 거부, 복제, 가져오기, `Load` 복구 — 장치 링크가 아닌 값은 버려 장치 목록으로), 해석(`Protocol` 전달, `ResolveGoogleRemoteQuickConnect`), `RdpFileMapper.ToRdp`(Google 원격이면 `ArgumentException`)
  - 세션 계약: `IRemoteSession` 분리, `IRdpSession : IRemoteSession`(RDP 전용 멤버만 남음), `GoogleRemoteProblem`, `IGoogleRemoteSession`, `IGoogleRemoteSessionFactory`. `Abstractions/Components.cs`(`RemoteComponent`·`BrowserKind`·`ComponentStatus`·`IComponentProbe`)
- Infrastructure
  - `JsonConnectionStore` 2 → 3(번호만), `protocol`·`googleRemote` 직렬화. 알 수 없는 `protocol`·`launch`는 `InvalidFormat`, 4는 '새 버전'
  - `JsonAppSettingsStore`: 새 두 속성(`Clone()`으로 복사), 버전 1 유지
  - `AppPaths.WebViewDataDirectory`(`%LOCALAPPDATA%\RemoteView\WebView2` 또는 `<data>\WebView2`, 만들지 않음)
  - `Components/ComponentProbe`(+ internal 경계 `IRegistryReader`·`IFileProbe`·`IUrlAssociation`, 실제 구현 `WindowsComponentSources`). `AssocQueryStringW`를 `[LibraryImport]`로 불러 Infrastructure csproj에 `AllowUnsafeBlocks`를 켰다. 새 NuGet 패키지 없음
- 테스트(실제 레지스트리·네트워크·브라우저·Google 페이지를 쓰지 않음)
  - Core 689 → 883: `GoogleRemoteLinkTests`(정규화 15 + 거부 53 + 분류 40 외), `ConnectionCatalogGoogleRemoteTests` 16(`Add_GoogleRemote_NormalizesRdpFields`, `Update_ProtocolChange_Throws`, `Duplicate_GoogleRemote_KeepsItsSettings`, `Load_RepairsProtocolFields` 외), `ComponentLinksTests`, `SessionContractsTests`, `ConnectionValidatorTests`(`GoogleRemote_MissingSettingsOrBadLink_IsInvalid` 외), `InheritanceResolverTests`(Google 원격·빠른 연결), `RdpFileMapperTests.ToRdp_GoogleRemote_Throws`, `ModelTests`(기본값·열거 번호·`Clone`)
  - Infrastructure 327 → 406: `JsonConnectionStoreTests`(`Load_SchemaV2_MigratesToV3`, `Save_GoogleRemote_RoundTrips`, `Load_SchemaV4_IsUnsupported`, `Load_UnknownProtocol_IsInvalidFormat` 외), `ConnectionBackupStoreTests`(v2 백업 검사·복원), `ComponentProbeTests`(`WebView2_ReadsPvFromMachineThenUser`, `WebView2_EmptyOrZeroVersion_IsMissing`, `Browser_AppPathsThenKnownFolders`, `CrdHost_ServiceKey`, `DefaultBrowser_FromTheHttpsAssociation` 외), `AppPathsTests`(WebView2 폴더), `JsonAppSettingsStoreTests`(`GoogleRemoteDefaults_RoundTrip` 외)
  - 기존 단언은 새 계약으로 바꿨다(약화 없음): 스키마 2 → 3(`ModelTests`, `CredentialProfileCatalogTests`, 저장·백업·복원), '3은 새 버전' → 4, settings.json 속성 목록에 새 두 속성
- 이 PC 수동 확인(테스트 아님, 읽기만, 저장소 밖 임시 프로젝트): `ComponentProbe` = Edge 159.0.4402.55, Chrome 159.0.8154.108, WebView2 159.0.4402.55, CRD 호스트 설치(실행 파일 160.0.8195.14), 기본 브라우저 Chrome(`AssocQueryString(https)` = chrome.exe — `UserChoiceLatest`와 같다)
- verify: Fast 통과(빌드·단위 2161: App 569, Core 883, Rdp 303, Infrastructure 406), `dotnet format --verify-no-changes` 통과. UI 테스트는 돌리지 않았다(이번 단계는 UI 변경 없음, 데스크톱 잠김)
- App에 필요한 변경(2a·2b): `AppSettingsService.OnChanged`의 스냅샷이 `Theme`·`RecentConnectionIds`만 복사한다 → `Current.Clone()`으로 바꿔야 Google 원격 설정이 테마·최근 연결 변경 때 기본값으로 덮이지 않는다. 3단계 `WebViewPolicy`는 앱이 연 about:blank를 `Classify`(Outside) 전에 거른다
- 미확인(GR-S0): 장치 링크 형식(S0-2), 로그인 거부 경로와 로그인이 거치는 호스트(S0-1, 예: `accounts.youtube.com`·국가별 `accounts.google.<국가>`), 기본 브라우저 판정이 사용자 체감과 같은지(S0-5)

### 2026-12-19 — M4 8단계 리뷰 반영 (rv-ui-dev)

- 범위: rv-reviewer의 M4 리뷰(Blocker 0, Major 2, Minor 9, Nit 5). App과 App 테스트만 고쳤다(GR 코드·Core·Infrastructure는 그대로). 상세는 [plans/M4.md](plans/M4.md) §4.8 '리뷰 반영 8단계'
- 고친 것
  - M1 저장 중 닫기: `ModalViewModel.CanClose`(추가) — 가져오기는 '가져오는 중'에 false. `ModalWindow`의 닫기 명령이 이를 CanExecute로 써서 ✕가 흐려지고 Esc는 아무것도 하지 않으며, `OnClosing`이 Alt+F4도 거부한다. 전에는 저장 중에 닫으면 취소된 것처럼 보였지만 가져오기는 저장됐다
  - M2 LY-07 두 수정의 결정을 순수 함수로 뺐다: `ScreenRect.FitInto(작업 영역)`, `TabDragRules.IsCancel`·`ShouldDetach`. `NativeMethods`는 작업 영역만 Win32로 읽는다
  - m1 모달이 어느 단계로 열려도 그 단계의 첫 입력에 포커스(`ModalFocus.IsInitial`, `ImportView.Loaded`). m2 바쁜 단계에서는 [취소] 대신 진행 제목(확인 중은 "암호를 확인하는 중…", `Modal.Import.Checking`)에 포커스 — 습관적인 Enter로 취소되지 않는다. m3 계획을 만들면 미리 보기 전에 mRemoteNG 세션(키 재료)을 Dispose. m4 `SessionWorkspace`가 만들어질 때의 UI 컨텍스트를 고정하고, 컨텍스트 없이 만들어졌으면 `OpenSequentially`가 예외(타이머 스레드에서 RDP 호스트를 만들지 않음, 절대 규칙 2). m5 `HeldMremoteNgImporterTests`를 `#if DEBUG`로. m6 Dispose·취소 예외는 모달이 닫혔을 때만 '취소'(열려 있으면 실패 단계와 오류 로그). m7 `CatalogService.ImportAsync`가 추가(`Changed` 처리기 포함)·저장의 어떤 예외에도 추가한 노드를 되돌리고 알맞은 문구(새 `Error_ImportUnexpected`)로 안내, VM은 `ImportAsync` 예외를 실패 단계로. m8 끌기 중 두 번째 마우스 버튼으로 취소된 끌기는 분리하지 않는다. m9 `RV.List`가 `CanContentScroll`·`IsVirtualizing`을 명시(시스템 테마와 같은 값이라 다른 목록은 그대로 — Aero2 ListBox 스타일을 로컬에서 읽어 확인), 문제 목록은 `Recycling`
  - n2 가져오기 모달의 CTS를 실행 중인 단계가 끝난 뒤 Dispose. n3 `MremoteNgMapper.UnnamedName`이 데이터 값이라 규칙 8의 예외임을 M4.md에 적었다. n4 개수 카드 캡션 "이 계정으로 보호해 저장" → "이 계정으로 보호"(M 모달에서 잘렸다)
  - 보류(이유는 M4.md): n1 VM의 Infrastructure 상수 참조(허용된 의존 방향의 상수, 같은 방식이 다른 VM에도 있고 바꾸려면 Core·Infrastructure 변경), n5 UI `BatchConnectTests`의 2.5초 대기([중지] 뒤 '더 열리지 않음'을 보는 부정 확인이라 기다릴 사건이 없음, 논리는 단위 테스트가 수동 시계로 확인)
  - 문자열 +1(`Error_ImportUnexpected`), 바꿈 1. 새 NuGet 패키지 없음, 사이드바 버튼 그대로
- 테스트: App 569 → 609(+40). `ImportViewModelTests` +7(`CanClose_IsOffOnlyWhileTheImportIsSaved`, `CanClose_SaveFails_BackAtThePreviewItCanBeClosedAgain`, `Preview_TheSessionIsDisposedAlready_AndTheImportDoesNotNeedIt`, `Build_CancelOrDisposeWhileTheModalIsOpen_IsAFault_NotACancel` ×2, `Unlock_SessionDisposedWhileTheModalIsOpen_IsAFault_NotAHang`, `Import_TheServiceThrows_EndsInTheFailureStep_WhichCanBeClosed`)와 기존 미리 보기 테스트에 '세션 Dispose됨' 단언, `CatalogServiceImportTests` +4(저장의 예상 밖 예외, `Changed` 처리기 예외 ×2, 되돌리는 중에도 던지는 처리기), `SessionWorkspaceBatchTests` +2(`NewWorkspace_TakesTheContextItIsCreatedOn_ForEveryLaterTurn`, `OpenSequentially_WorkspaceMadeWithoutAUiContext_Throws_AndOpensNothing`, 기존 컨텍스트 테스트 2개는 주입 방식으로 바꿈), 새 `TabDragTests.cs`: `DetachPlacementTests` 11(오른쪽·아래·모서리·음수 좌표·위로 시작하는 모니터·작업 영역보다 큼·빈 영역, 모니터마다 경계 25점), `TabDragRulesTests` 16. 테스트 지원: `TestApp.UiContext`(기본 즉시 실행 컨텍스트)·`CreateWorkspaceOnThisThread`
- 문서: plans/M4.md(§2 테스트 이름, §4.3 n3, §4.8 '리뷰 반영 8단계'), DESIGN-SYSTEM(§2.2 두 번째 버튼 취소, §3.1 닫을 수 없는 동안, 가져오기 상세의 '가져오는 중'·포커스·닫기·전부 아니면 무변경·n4 문구·`.Checking`), TESTING §3(분리 창 결정은 단위 테스트가 배치와 관계없이 확인)
- verify: Fast 통과(빌드·단위 2201: App 609, Core 883, Rdp 303, Infrastructure 406), `dotnet format --verify-no-changes` 통과, `dotnet build RemoteView.slnx -c Release` 통과(경고 0, m5 확인). **Full(UI 테스트·스냅샷)은 하지 못했다**: 작업을 시작할 때와 끝낼 때(21:24) 모두 데스크톱이 잠겨 있었다(전경 창 LockApp)
- 미검증: (잠금 해제 뒤) `verify.ps1 -Mode Full` — `ImportExportTests`·`SnapshotTests`의 가져오기 화면(n4 캡션이 잘리지 않는지, 바쁜 단계 포커스), `BatchConnectTests`(m4: 실제 앱에서 UI 컨텍스트로 차례가 넘어가는지), `DetachedWindowTests`, 스냅샷 DESIGN-SYSTEM §7 검토. 모달 창 수준의 닫기 거부(✕ 흐림·Esc·Alt+F4)는 VM `CanClose` 단위 테스트와 코드 검토로만 확인했다(저장 단계를 붙잡는 UI 테스트 스위치는 없다)

### 2026-12-19 — M7 GR 2a: 세션 일반화·브라우저 창 세션·구성 요소 모달·빠른 연결 링크 (rv-ui-dev)

- 범위: [plans/GR.md](plans/GR.md) §4 2a, §5.5·§5.6·§5.8 일부. GR-S0 전 기본 가정(L-1·A-1). Core·Infrastructure·Rdp는 고치지 않았다. 새 NuGet 패키지 없음, 사이드바 버튼 그대로
- 문서: GR.md §5.5·§5.6·§5.8 '2a 구현 확정'(**계약 변경 1건**: `IExternalWindows.FindNew`가 `nint?` → 새 창 목록. '둘 이상이면 추적하지 않음'을 구분하려고), ARCHITECTURE §5A '2a 구현 확정'·로그 규칙·§6.2·§6.3·§7 표시, DESIGN-SYSTEM §2.6·§3.2(빠른 연결·세션 작업·구성 요소)·'구성 요소 상세' '2a 구현 확정', TESTING §3(스위치·`GoogleRemoteSessionTests`·스냅샷 3종), ROADMAP M7 2a 체크
- 세션 일반화
  - `SessionViewModel(IRemoteSession …)`: `Rdp`·`GoogleRemote`·`Protocol`·`IsGoogleRemote`·`IsExternal`(세션의 `Launch`), `SessionScreen.External`. Google 원격 상태 화면(문제별 제목·보조 문구·버튼과 강조 버튼, 오류 코드 없음, '창을 찾는 중' 경우 추가), 상태 문구, 주소 "Google 원격", 툴팁·정보 카드(종류·장치 `…ShortId`/장치 목록). (A)는 `Ready`를 내지 않고 포커스를 요청하지 않는다
  - `ISessionActions` + `OpenInBrowser`·`ShowComponentsAsync`, `SessionAction` + `BringToFront`·`OpenInBrowser`
  - `SessionWorkspace`: 생성자에 `IGoogleRemoteSessionFactory`(UI 컨텍스트 고정 구조 유지), 종류로 팩터리 선택, SS-02 다시 열기 = 탭 + 추적 창 앞으로, 설정 비교는 Google 원격이면 `Protocol`·`GoogleRemote`만(폴더의 RDP 변경으로 다시 연결을 요구하지 않음), `OpenInBrowser`(이번만, 같은 자리, 장치 유지, 저장 연결이면 `HasNewSettings`), `ConnectionToSave`, Ctrl+Alt+Del·전체 화면·원격 크기 로그·`CanToggleFullScreen`은 RDP만. 분리 창의 F11도 RDP만
  - `SessionView`: RDP일 때만 코드에서 WindowsFormsHost를 만든다. (A)는 호스트 없이 상태 화면이 자리표시. 버튼 [창으로 이동] [구성 요소 확인] [다시 연결|다시 열기] [브라우저로 열기] [편집|연결 편집] [닫기], 첫 포커스는 [닫기]를 뺀 첫 버튼
  - 세션 작업: Google 원격 정보 카드(종류·장치·상태·연결 시간), '다시 열기'·'창 닫기'(추적 중일 때만)·'창으로 이동'(A)·'브라우저로 열기'(B), Ctrl+Alt+Del·전체 화면 행 숨김
- 브라우저 창 세션(A) `App/GoogleRemote/`: `IExternalWindows` + `ExternalWindows`(EnumWindows·IsWindow·ShowWindow·SetForegroundWindow·PostMessage를 `Interop/NativeMethods`에 추가, 보이고 소유자 없고 도구 창이 아닌 그 실행 파일 이름의 창, 찾은 창의 프로세스 id 확인), `ExternalBrowserSession`(GR.md §5.6 규칙, 인수는 `--app=` + `StartUrl` 하나, 500ms·10초 찾기, 정확히 하나만 추적, 2초 생존 확인, 추적한 창만 WM_CLOSE, 타이머는 UI 컨텍스트로 넘기고 늦은 차례는 토큰으로 무시), `GoogleRemoteSessionFactory`(앱 안 연결도 브라우저 창으로 열고 Info 로그). App 전용 `Sessions/IBrowserWindowSession`(브라우저·찾는 중), `Services/BrowserSelection`(D16 순수 함수), `Services/GoogleRemoteFeatures.IsInAppAvailable`(false, 한 곳)
- 구성 요소 모달: `ComponentsViewModel`(`Modal.Components`, 행 = 상태·버전·용도·공식 페이지 링크, 필요/선택 판단, 푸터 요약, [다시 확인]은 백그라운드 재감지, WebView2 행은 앱 안 방식 전까지 숨김) + `ComponentsView`. 모달 틀에 '닫지 않는 보조 동작' `ModalViewModel.SecondaryCommand`를 더했다(기본 null = 지금처럼 닫기). 2a 진입점은 세션 오류 화면의 [구성 요소 확인]
- `ISystemLauncher.OpenUrl(Uri)`: 절대 https만, `UseShellExecute`, 로그는 호스트만. 빠른 연결: CRD 장치 링크면 Google 원격(설정 기본 실행 방식, 이름 "Google 원격 · {ShortId}", 사용자 이름 없음), `://`가 있는 그 밖의 주소는 "Google 원격 장치 링크가 아닙니다.", 레이블 "주소"·자리표시 "호스트[:포트] 또는 Google 원격 장치 링크"
- 1단계 인계 반영: `AppSettingsService` 저장 스냅샷 = `Current.Clone()`(테마·최근 연결이 바뀌어도 Google 원격 설정 유지). 외부 브라우저 인수는 `"--app=" + StartUrl` 하나(`ArgumentList`, `UseShellExecute=false`)
- DI: `IComponentProbe` → `ComponentProbe` 싱글턴, `IExternalWindows` → `ExternalWindows`, `IGoogleRemoteSessionFactory` → `GoogleRemoteSessionFactory`, `ComponentsViewModel`
- 테스트 스위치(Debug 전용, 시작 로그 Warning): `REMOTEVIEW_TEST_BROWSER=fake|fake-nowindow|missing`(`TestExternalWindows` — 프로세스를 띄우지 않음, `TestComponentProbe` — fake는 가짜 경로 Edge만), `REMOTEVIEW_TEST_COMPONENTS=missing:<이름>,…`
- 테스트: App 609 → 729(+120). 새 파일 `ExternalBrowserSessionTests`(메서드 23개: 인수·D16·브라우저 없음·실행 실패·찾기·10초 포기·둘 이상·다른 브라우저 창·닫힘 감지·추적 창만 닫기·다시 열기·UI 컨텍스트·늦은 차례·Dispose), `SessionViewModelGoogleRemoteTests`·`SessionActionsGoogleRemoteTests`(문제별 화면·버튼, 상태 문구, 툴팁, 포커스), `SessionWorkspaceGoogleRemoteTests`(팩터리 선택, 다시 열기, 종료, RDP 전용 동작, 설정 비교, 브라우저로 열기, 연결 저장, 구성 요소 모달의 소유 창, Ready), `ComponentsViewModelTests`, `SystemLauncherTests`, `GoogleRemoteLoggingTests`(로그에 장치 id 전체·`/access/session`·쿼리·조각 없음, 팩터리 로그), `XamlSymbolTests`(XAML의 아이콘 이름이 WPF-UI에 있는지 — 잘못된 이름은 화면을 열 때에야 터진다), `AppServicesCompositionTests`(컨테이너 검증). 기존 파일: `QuickConnectViewModelTests`(+CRD 링크·호스트는 RDP·그 밖의 https 오류), `ArchitectureTests`(WebView2 금지 어셈블리, VM이 `App.GoogleRemote` 형식을 모름, 브라우저 창 세션에 UI 프레임워크 없음), `AppSettingsServiceTests.Changes_KeepTheGoogleRemoteSettings`, `TestSwitchTests`(새 스위치 Debug 전용·Warning). `TestSupport`: `FakeGoogleRemoteSession`(+팩터리), `FakeComponentProbe`, `InMemoryAppSettingsStore`가 모든 설정 보관. UiTests 새 파일 `GoogleRemoteSessionTests`(3개, 라이트·다크 스냅샷 `session-google-external`·`session-google-error`·`components-modal`) — 각 테스트는 스위치 Warning 로그를 확인한 뒤에만 Google 원격 동작을 한다
- verify: Fast 통과(빌드·단위 2321: App 729, Core 883, Rdp 303, Infrastructure 406), `dotnet format --verify-no-changes` 통과, Release 빌드 통과(경고 0). **Full(UI 테스트·스냅샷)은 하지 못했다**: 작업을 시작할 때와 끝낼 때(22:16) 모두 데스크톱이 잠겨 있었다(전경 창 LockApp)
- 미검증: (잠금 해제 뒤) `verify.ps1 -Mode Full` — `GoogleRemoteSessionTests` 3개와 기존 UI 테스트(RDP 상태 화면 버튼 배치를 바꿨으므로 `SessionLayoutTests`·`SnapshotTests`·`HostRenderingTests` 회귀 확인), 새 스냅샷 6장 DESIGN-SYSTEM §7 검토. 실제 Edge·Chrome 창 추적·[창으로 이동]·WM_CLOSE·'나가기 확인' 창은 QA-40(사용자). 2b 전까지 Google 원격 세션의 '연결 편집·저장'은 RDP 편집기로 열린다(편집기의 Google 원격 지원은 2b)

### 2026-12-19 — M7 GR 2b: 편집기·목록·빈 상태·설정 'Google 원격'·클립보드 제안 (rv-ui-dev)

- 범위: [plans/GR.md](plans/GR.md) §4 2b, §5.8. GR-S0 전 기본 가정 그대로. Core·Infrastructure·Rdp는 고치지 않았다. 새 NuGet 패키지 없음, 사이드바 버튼 그대로
- 문서: GR.md §5.8 '2b 구현 확정', DESIGN-SYSTEM §3.2 표(연결 편집·빠른 연결·세션 작업·설정·구성 요소)와 '연결 편집 — Google 원격'·'구성 요소 상세'·'설정 Google 원격'·'연결 목록·빈 상태의 Google 원격' '2b 구현 확정', ARCHITECTURE §5A '2b단계 구현 확정'(클립보드 서비스·테스트 스위치·플래그), TESTING §3(스위치·`GoogleRemoteEditorTests`·스냅샷 5종), ROADMAP M7 2b 체크
- 연결 편집기: 본문 맨 위 종류 선택 막대(RDP · Google 원격, 새 연결에서만 — 고르는 자리가 움직이지 않게 탐색 위에 둠). Google 원격이면 섹션 '기본' 하나(탐색 숨김, 폼 전체 폭): 이름 · 장치 링크(틀리면 입력 아래 "Google 원격 장치 링크가 아닙니다.", 레이블 줄에 [클립보드의 링크 사용]) · 실행 방식(앱 안은 플래그가 켜질 때만, 설명 Caption) · 구성 요소 안내 막대([구성 요소 확인] → 구성 요소 모달, 닫히면 다시 감지) · 폴더·설명 · "Google 암호와 PIN은 이 앱에 저장하지 않습니다." 편집·세션 저장은 종류를 바꿀 수 없고 Google 원격이면 읽기 전용 종류 줄을 보인다(RDP 편집·저장 화면은 그대로). `BuildNode`·`InitializeEdit`·`InitializeFromConnection`이 Google 원격을 다룬다 → 2a의 세션 '연결 편집·저장'이 코드 변경 없이 Google 원격 편집기로 열리고, 저장은 `ConnectionToSave`의 장치 링크를 채운다
- 연결 목록: Google 원격 행(`Globe16` — `GlobeDesktop16`은 WPF-UI에 없음, 주소 줄 "Google 원격 · 브라우저 창|앱 안"), `.rdp` 내보내기는 RDP만(`ExportTargets`), 완료 문구에 "· Google 원격 n개 제외", Google 원격만 고르면 흐림. 검색·최근·복제·일괄 연결은 그대로 동작(테스트로 확인). 빈 상태 최근 연결: Google 원격 행(아이콘, 주소 "Google 원격")
- 설정 'Google 원격'(백업과 단축키 사이): 새 연결의 실행 방식·브라우저(자동·Edge·Chrome, 없는 브라우저는 흐림 + "(없음)")를 고르면 바로 저장(`IAppSettingsService.SetGoogleRemoteDefaultLaunch`·`SetGoogleRemoteBrowser`), [구성 요소 점검…], '앱 안 Google 로그인' 행은 플래그가 꺼져 있으면 숨김(명령은 3단계까지 꺼짐). 하위 뷰 모델 `GoogleRemoteSettingsViewModel` + `GoogleRemoteSettingsView`
- 빠른 연결: [Google 원격 장치 목록](이름 "Google 원격", 링크 없이, 설정 기본 실행 방식), 열 때 클립보드에 장치 링크가 있으면 [클립보드의 링크 사용](주소에 넣기만)
- 클립보드: `Services/IClipboardText`(`TryGetText`·`TrySetText`) + 뷰 구현 `Views/ClipboardText`(예외는 삼키고 종류만 로그). 정규화한 장치 링크만 남기고 나머지 텍스트는 바로 버린다(로그 없음). 구성 요소 페이지를 열지 못한 오류 모달에 [주소 복사](2a 후속 3, `MessageViewModel.ErrorWithCopy`, 모달을 닫지 않고 푸터 완료 상태)
- 앱 안 표시는 `GoogleRemoteFeatures` 한 곳(`IsInAppAvailable`, 새 `IsInAppExperimental`·`LaunchName`·`Effective`). 앱 안이 없으면 화면은 '브라우저 창'으로 보이고 저장된 '앱 안'은 사용자가 바꾸지 않으면 그대로 남는다. 테스트용 internal 생성자가 `isInAppAvailable`을 받는다(편집기·목록·설정)
- 테스트 스위치 1건(Debug 전용, 시작 로그 Warning): `REMOTEVIEW_TEST_CLIPBOARD=<텍스트>` → 앱 자기 클립보드(`TestClipboardText`, 시스템 클립보드를 읽거나 쓰지 않음). `SnapshotTests`도 링크가 아닌 값으로 켠다(사용자 클립보드에 따라 스냅샷이 달라지지 않게)
- 문자열 +40(편집기·설정·목록·빠른 연결·메시지). `ValidationMessages`에 장치 링크 오류 매핑
- 테스트: App 729 → 778(+49). 새 파일 `ConnectionEditorGoogleRemoteTests`(13: 계획의 5개 — `New_GoogleRemote_ShowsOnlyTheBasicSection`, `Save_GoogleRemote_BuildsTheNode`, `Edit_ShowsTheProtocolReadOnly`, `BadLink_ShowsAnErrorUnderTheField`, `ClipboardLink_IsOfferedOnlyWhenItIsACrdLink`(6가지) — 와 같은 링크면 제안 없음, 세션 저장 Google 원격·RDP, 구성 요소 안내, 앱 안 플래그·저장값 유지, 종류 전환, 세션의 편집·저장 경로), `SettingsGoogleRemoteTests`(6, `DefaultLaunch_AppliesToNewConnectionsAndQuickConnect` 등)·`GoogleRemoteFeaturesTests`. 기존 파일: `ConnectionListViewModelTests`(+`GoogleRemoteRow_ShowsKindAndLaunch`, `ExportRdp_SkipsGoogleRemote_AndSaysHowMany`, `Batch_OpensGoogleRemoteThroughTheWorkspace`), `QuickConnectViewModelTests`(+`DeviceList_OpensWithoutALink`, `ClipboardLink_IsOffered`, 링크가 아닌 클립보드 6가지), `ShellViewModelTests`(+최근 연결의 Google 원격), `ComponentsViewModelTests`(`OpenDownload_Fails_ShowsTheAddressToCopy`를 [주소 복사]까지 강화, 다른 메시지는 그대로), `AppSettingsServiceTests`(+바로 저장), `TestSwitchTests`(+클립보드 스위치), `AppServicesCompositionTests`(+클립보드), `GoogleRemoteLoggingTests`(**클립보드에 둔 비밀 텍스트·장치 링크 id·쿼리·조각이 로그에 없음**을 더함), `ImportExportViewModelTests.Settings_ListTheSectionBetweenProfilesAndBackups`(설정 탐색에 'Google 원격'이 생긴 새 계약으로 바꿈). `TestSupport`: `FakeClipboardText`, `CreateEditor/CreateList/CreateSettings(inApp)`. UiTests 새 파일 `GoogleRemoteEditorTests`(2개: 목록·편집기·새 연결·설정 흐름 라이트·다크, 빠른 연결 장치 목록·클립보드 링크)
- verify: Fast 통과(빌드·단위 2370: App 778, Core 883, Rdp 303, Infrastructure 406), `dotnet format --verify-no-changes` 통과, `dotnet build RemoteView.slnx -c Release` 통과(경고 0). **Full(UI 테스트·스냅샷)은 하지 못했다**: 작업을 시작할 때와 끝낼 때(23:00) 모두 데스크톱이 잠겨 있었다(전경 창 LockApp)
  - 대신 잠긴 상태에서도 되는 확인을 저장소 밖 스크립트로 했다: Debug 앱을 임시 데이터 폴더 + `REMOTEVIEW_TEST_BROWSER=fake|missing` + `REMOTEVIEW_TEST_CLIPBOARD`로 띄우고 **UI Automation 패턴만**(입력·캡처 없음)으로 새 연결(RDP → Google 원격, 틀린 링크 오류, 클립보드 링크, 저장) → 목록 행 → 편집(읽기 전용 종류, 같은 링크면 제안 없음) → 연결(가짜 브라우저 창) → 설정 'Google 원격'(Chrome "(없음)" 흐림, Edge 저장, 구성 요소 모달) → 빈 상태 최근 연결 → 빠른 연결 장치 목록까지 44항목 통과, 처리되지 않은 예외·오류 모달 없음, 앱 정상 종료. 같은 방법으로 **RDP 새 연결 + '직접 입력'(종류 막대 포함)과 Google 원격 새 연결(구성 요소 안내 표시)의 '기본' 섹션이 스크롤 없이 들어감**(ScrollPattern `VerticallyScrollable` = false)을 확인했다. 픽셀(색·정렬)은 보지 못했다
- 미검증: (잠금 해제 뒤) `verify.ps1 -Mode Full` — `GoogleRemoteEditorTests` 2개(라이트·다크), 2a의 `GoogleRemoteSessionTests`, 기존 UI 테스트 회귀(편집기 새 연결에 종류 막대, 빠른 연결 링크 줄이 바뀜: `KeyboardFlowTests`·`ShellSmokeTests`·`SnapshotTests`), 스냅샷 DESIGN-SYSTEM §7 검토(2b 5종 + 2a 3종 + 바뀐 `connection-editor-new`·`quick-connect`). 특히 종류 선택 막대의 정렬·밑줄, 단일 라디오('브라우저 창'만)의 모양, 다크 모드의 구성 요소 안내 막대·흐린 Chrome 라디오, 150% 배율. 사용자 QA: 실제 클립보드(브라우저 주소 창에서 복사한 CRD 링크)로 편집기·빠른 연결의 제안(QA-43)

### 2026-12-19 — 리뷰 반영: Core·Infrastructure 몫 3건 (rv-core-dev)

- 범위: M4 재리뷰 Minor 1건, GR 리뷰 m2·n3. App·Rdp는 고치지 않았다(그대로 컴파일된다). App 쪽 지적과 아래 'App에 필요한 변경'은 다음 작업(rv-ui-dev)이다. 새 NuGet 패키지 없음
- 문서 먼저: GR.md §5.1·§5.2 '리뷰 반영', ARCHITECTURE §3(스키마 3 — 버린 링크 보고, 링크 형식을 넓히면 스키마 버전 올림)·§4('쓰기 완료 뒤에는 던지지 않는다')·§5A 로그 규칙, M4.md §4.5 '재리뷰 반영'
- (M4 재리뷰 Minor) 저장이 끝났는데 실패로 보고되던 경로: `JsonConnectionStore.Save`·`Restore`가 파일을 바꾼 **뒤** 오래된 백업을 정리하다 `Directory.GetFiles`가 던지면 실패로 보고됐다. App은 그때 가져온 노드를 되돌리지만 파일에는 이미 들어 있었다(다시 시작하면 나타나고, 다시 가져오면 중복). 이제 정리는 최선 노력이다. 목록 읽기·백업 삭제의 `IOException`·`UnauthorizedAccessException`은 Warning 로그(경로·예외 형식만, 예외 객체 없음)로 남기고 다음 저장 때 다시 정리한다. 생성자에 선택 인수 `ILogger<JsonConnectionStore>? logger = null`을 더했다. `IConnectionStore.Save`·`IConnectionBackupStore.Restore` 문서에 '예외 = 새 내용이 자리에 들어가지 못함' 계약을 적었다. 다른 쓰기(`JsonAppSettingsStore.Save`, `RdpFileService.Export`)는 `AtomicFile.Write`가 마지막 단계라 쓰기 뒤에 던질 단계가 없음을 확인했다(`JsonAppSettingsStore.Save`에 원칙 주석)
- (GR m2) `ConnectionCatalog.Load()` → `CatalogLoadResult`(`DroppedDeviceLinkIds` 트리 순서·`DroppedDeviceLinkCount`). 정규화되지 않아 버린 장치 링크의 연결을 알린다. 빈 링크, RDP 노드의 `googleRemote`, 다른 복구는 넣지 않는다. 빈 id·중복 id는 새 id로 보고한다. 메모리 불변식('정규화한 값 또는 null')은 그대로다. 정규화를 `BuildIndex` 뒤로 옮겼다(결과 같음, 바뀌지 않은 노드는 인스턴스 유지). 규칙: 장치 링크 형식을 넓히면 스키마 버전을 올린다(GR.md §5.2)
- (GR n3) `GoogleRemoteLink.TryNormalizeDeviceUrl`: 양 끝의 서식 문자(유니코드 Cf, 보조 평면 포함 — `Rune`으로 판별)를 공백·따옴표·꺾쇠와 함께 반복해 걷는다. 안쪽(쿼리·조각 포함)의 공백·제어·서식 문자는 거부한다(쿼리·조각 안의 서식 문자는 전에는 통과했다). 결과는 지금처럼 접두어 + id
- 테스트(실제 링크·계정 없음, 더미 id)
  - Core 883 → 937(+54): `GoogleRemoteLinkTests` — `TryNormalize_FormatCharactersAtTheEnds_AreRemoved`·`TryNormalize_FormatCharactersInside_AreRejected`(각각 Cf 19종: U+200B–U+200F, U+2060, U+FEFF, U+00AD, U+061C, U+202A–U+202E, U+2066–U+2069, U+E0001 × 배치 7·13가지), `TryNormalize_OnlyInvisibleCharacters_IsFalse`(5), `TryNormalize_FormatCharacters_CountTowardsTheLengthLimit`, `ShortIdAndStartUrl_FollowTheSameRule`. `ConnectionCatalogGoogleRemoteTests` — `Load_ReportsTheConnectionsWhoseDeviceLinkWasDropped`(트리 순서, '새 빌드의 넓힌 모양' 포함, 결과 문자열에 링크 없음), `Load_NothingDropped_ReportsNone`, `Load_DroppedLinkOfANodeWithANewId_ReportsTheNewId`, `Load_DroppedLink_IsGoneAfterTheNextSave_AndTheNextLoadReportsNothing`, `Add_LinkCopiedWithInvisibleCharactersAtTheEnds_IsStoredNormalized`. `ConnectionValidatorTests` +4(안쪽 ZWSP·RLO, ZWSP뿐 → Invalid, 양 끝 → 유효)
  - Infrastructure 406 → 409(+3): `JsonConnectionStoreTests.Save_BackupFolderCannotBeListed_SavesAndOnlyWarns`·`ConnectionBackupStoreTests.Restore_BackupFolderCannotBeListed_RestoresAndOnlyWarns`(테스트 임시 폴더의 `backups`에 현재 사용자 '폴더 목록 보기' 거부 ACE → 실제 `UnauthorizedAccessException`, 저장·복원은 성공, 새 내용·백업 확인, Warning 1건), `Save_LockedOldBackup_SavesWarnsAndDeletesItOnTheNextSave`(가장 오래된 백업을 `FileShare.None`으로 잠금). `ListLogger<T>`를 `TestSupport.cs`로 옮겨 수준·예외도 모은다(`Entries`), `DenyDirectoryListing` 추가
- verify: Fast 통과(빌드·단위 2427: App 778, Core 937, Rdp 303, Infrastructure 409), `dotnet format --verify-no-changes` 통과. UI 테스트는 돌리지 않았다(UI 변경 없음)
- App에 필요한 변경(다음 작업): ① `AppServices`가 `new JsonConnectionStore(paths.ConnectionsFile, time, sp.GetService<ILogger<JsonConnectionStore>>())`로 로거를 넘겨야 정리 실패 Warning이 파일 로그에 남는다(지금은 NullLogger). ② `CatalogService.Load`가 `Catalog.Load()`의 `DroppedDeviceLinkCount > 0`이면 Warning(개수·id만, 링크 없음). 링크 형식이 바뀐 것은 없으므로 App 테스트·문구는 그대로다

### 2026-12-20 — 리뷰 반영: App 몫 (GR 1·2a 리뷰, GR 2b 리뷰, M4 재리뷰 남은 Minor) (rv-ui-dev)

- 범위: App·tests만. Core·Infrastructure·Rdp는 고치지 않았다(Core·Infra 몫은 전날 반영). 새 NuGet 패키지 없음, 사이드바 버튼 그대로
- 문서 먼저: GR.md §5.5·§5.6·§5.8 '리뷰 반영'과 §6 위험 표('엉뚱한 창'), ARCHITECTURE §5A('리뷰 반영' 계약 3건, (A) 창 추적, 로그 규칙)·§7(UI 스레드 컨텍스트 하나, 클립보드 읽기), DESIGN-SYSTEM §2.6(브라우저 없음 [다시 열기], 겹친 찾기, 일괄 연결)·§3.2(빠른 연결·편집기·구성 요소·설정·가져오기 포커스), TESTING §3(UI 테스트 '리뷰 반영')·QA-40(9·10단계)·QA-43(4·5단계)
- (A1, GR Major) 창 찾기가 겹치면 다른 세션의 창을 추적·닫던 문제: 앱에 하나인 찾기 등록부 `GoogleRemote/BrowserWindowSearches`(같은 브라우저의 찾기 기간이 겹치면 모두 추적하지 않음 — 같은 세션의 이전 찾기·그만둔 찾기 포함, 진행 중인 찾기는 그 자리에서 찾은 창을 닫지 않고 놓음, 다른 세션이 추적 중인 창은 후보 아님). 찾기는 하나를 찾은 뒤에도 10초 내내 계속하고 새 창이 더 보이면 추적을 푼다. `IExternalWindows`에 `Track`·`Forget`(계약 변경), `IsAlive`·`Activate`·`RequestClose`는 추적 중인 창만(fail-closed), `_owners`는 추적을 확정한 창만(n1)
- (A2, m1) `SystemLauncher.OpenUrl` 실패 로그에 예외를 넘기지 않는다(형식 이름·`NativeErrorCode`/`HResult`·호스트만)
- (A3) UI 컨텍스트 규칙 하나: `AppServices.CreateUiContext`가 UI 스레드에서 `DispatcherSynchronizationContext(dispatcher, Normal)` 하나를 `Services/UiThreadContext`로 등록, `SessionWorkspace`·`GoogleRemoteSessionFactory`가 생성자에서 받는다(`SynchronizationContext.Current`를 읽지 않음). 없으면 만들 때 Warning 한 번
- (A4, 2b Major) 클립보드: `IClipboardText.TryGetTextAsync`(계약 변경). `GetClipboardOwner()`가 이 프로세스면 읽지 않음(Debug "owned by this process"), 읽기는 디스패처 Background 우선순위(모달이 뜬 뒤). 판단은 `ClipboardText.IsOwnedByThisProcess` + internal `ISystemClipboard`
- (A5) `JsonConnectionStore`에 `ILogger<JsonConnectionStore>`, `CatalogService.Load`가 버린 장치 링크를 Warning(개수·연결 id만)
- (A6) `ModalCloseRules.OnClosing`(순수, 닫기/머무름/버릴지 묻기 — 묻는 중이면 다시 묻지 않음), 가져오기 모달이 비활성일 때 단계가 바뀌면 논리 포커스만 옮기고 다음 `Activated`에서 그 단계에 포커스, BusyTitle·CheckingText `IsTabStop=False`, 끌기 취소 래치를 `TabDragCancelLatch`로 빼서 동어반복 테스트를 진짜 래치 테스트로 바꿈
- (A7) UI 테스트 기본 클립보드 센티널(`AppSession.Launch`, `WaitForOwnClipboard`), [클립보드의 링크 사용] 뒤 포커스를 입력 칸으로(편집기·빠른 연결), 스냅샷 테스트가 RDP 새 연결 '직접 입력'의 필드 9개가 화면 안임을 단언(**정정 2026-12-20**: 이 단언은 `IsOffscreen`으로 보았는데 WPF는 그것을 IsVisible로만 계산해 스크롤 밖 필드도 통과했다 — 효력이 없었다. rv-tester가 ScrollPattern·사각형 비교로 바꿨다, 아래 2026-12-20 rv-tester 항목), 소스 규칙 `MvvmSourceTests`(`ViewModels\`·`Sessions\`에 `System.Windows.Clipboard`·`using System.Windows;` 없음)
- (B) n2 일괄 연결 차례는 브라우저 창을 앞으로 가져오지 않음, n4 스킴 없는 링크 안내(새 문자열 1), n5 구성 요소 메모 간격(`RV.LinkNote.Margin`, 링크→메모 7px → 11px), n6 [다시 확인] 로그 한 줄을 UI 테스트가 기다림(`Thread.Sleep` 없앰, `ComponentsViewModel`에 로거), n7 QA-40 관리자 권한 항목, n8 브라우저 없음 화면에 [다시 열기](보조), 2b n1 설정 'Google 원격' 섹션 머리를 스크롤 밖으로, 2b n2 설정 없는 Google 원격 저장, 2b n5·n6 테스트 강화, 2b n7 `Controls/ChoiceGroup`(Group 피어로 묶음 이름 전달), 2b n8 빠른 연결 링크면 `Globe16`
- 처음 돈 UI 테스트(2a·2b): 시작 때 데스크톱이 풀려 있어 바뀌기 전 코드로 `-Mode Full`을 먼저 돌렸다 — UI 27개 중 6개 실패, 모두 테스트 쪽 원인이었다. ① 세션을 모두 닫은 뒤 저장 연결이 없으면 빈 상태는 첫 실행 모양(`EmptyState.FirstRunTitle`)인데 `EmptyState.Title`을 기다림(Google 세션 3개). ② 쓰고 나서 접힌 제안 버튼을 `FindIn(...).IsOffscreen`으로 기다림 — 접힌 요소는 UIA 트리에서 빠진다(편집기 2개). ③ `DetachedWindowTests`: 첫 드롭 지점의 최대화된 VS Code가 드롭을 받고 앞으로 나와 메인 창을 덮어 두 번째 드롭이 VS Code에 떨어짐 → 두 번째 끌기 전에 메인 창을 앞으로, `FloatingWindows()`는 읽는 중 닫힌 창(COMException)을 뺀다. 앱 코드 회귀는 없었다
- 테스트: App 778 → 846(+68). 새 파일 `BrowserWindowSearchesTests.cs`(등록부 8, `ExternalWindowsTests` 1, `GoogleRemoteSessionFactoryTests` 2), `UiThreadContextTests.cs`(Normal 우선순위·디스패처 없음 Warning 한 번·컨테이너의 컨텍스트 하나), `ClipboardTextTests.cs`(소유자 판단·읽기 실패·쓰기 실패·Background 순서, `ModalCloseRulesTests`, `ChoiceGroupTests`). 기존 파일: `ExternalBrowserSessionTests`(겹친 찾기 2가지 순서·먼저 찾은 창 놓기·기간 안 두 번째 창·기간 뒤 새 창·찾는 중 다시 열기·다른 탭이 추적 중인 창·다른 브라우저, 가짜 창은 fail-closed), `SessionWorkspaceBatchTests`(받은 UI 컨텍스트만 씀·컨텍스트 없으면 거부 — 생성 스레드 컨텍스트 테스트를 새 규칙으로 바꿈), `SessionWorkspaceGoogleRemoteTests`(n2), `SystemLauncherTests`(A2), `CatalogServiceTests`(A5 2), `QuickConnectViewModelTests`(늦은 클립보드 읽기, n4), `ConnectionEditorGoogleRemoteTests`(늦은 읽기, 2b n2), `SessionViewModelGoogleRemoteTests`(n8), `SettingsGoogleRemoteTests`(n5), `ComponentsViewModelTests`(n6·[다시 확인] 로그), `TabDragTests`(래치), `SourceTreeTests`(`MvvmSourceTests`), `AppServicesCompositionTests`(등록부·컨텍스트 싱글턴). UI: `AppSession`(기본 클립보드 센티널·`WaitForOwnClipboard`·`FloatingWindows` 견고화), `SnapshotTests`(스위치 대기·'직접 입력' 9필드), `GoogleRemoteSessionTests`(첫 실행 빈 상태·n6·n8, 스냅샷 `quick-connect-google` 라이트·다크 추가), `GoogleRemoteEditorTests`(접힌 제안·포커스), `DetachedWindowTests`(두 번째 끌기 전 메인 창을 앞으로)
- verify: `-Mode Full` 통과(빌드·단위 2495: App 846, Core 937, Rdp 303, Infrastructure 409 · 포맷 · UI 36: Rdp 9, App 27 — 2a·2b UI 테스트 처음 통과), `dotnet build RemoteView.slnx -c Release` 통과(경고 0). 시작(23:2x)과 끝(00:3x) 모두 데스크톱이 풀려 있었다. 마지막 Full 한 번은 빌드 단계에서 `obj\Debug\…\refint\RemoteView.App.dll`이 다른 프로세스에 매핑되어 있어(Release 빌드 뒤 Debug 재컴파일 중, VS Code C# 서버가 솔루션을 연 상태) 실패했고, 다시 돌려 통과했다(코드 문제 아님)
- 스냅샷 검토(DESIGN-SYSTEM §7): 2a `session-google-external`·`session-google-error`(브라우저 없음: [구성 요소 확인] 강조 · [다시 열기] · [닫기])·`components-modal`(용도→링크→메모 간격 11px·11px, 같은 x), 2b `empty-state-google`·`connection-list-google`·`connection-editor-google`(-new: 제안을 쓴 뒤 링크 칸에 포커스 밑줄)·`settings-google`(머리가 프로필 명령 막대와 같은 자리), 새 `quick-connect-google`(`Globe16`·Google 안내), `connection-editor-new`·`quick-connect` — 라이트·다크 모두 잘림·겹침·대비 문제 없음. 남은 것: `connection-list-google`에 ⋯ 버튼의 키보드 포커스 툴팁 "더 보기"가 찍힌다(⋯ 메뉴를 Esc로 닫은 뒤 포커스가 버튼에 남음 — 2b 테스트의 캡처 순서 문제, 다음 손질 때 포커스를 트리로 옮기고 찍는다). 150% 배율은 보지 못했다
- 미검증(사용자 확인 필요): QA-43 4단계 — RDP 클립보드 리디렉션의 원격 복사가 정말 이 프로세스 소유로 보이는지(실 RDP 서버 필요, 가정: mstscax가 앱 프로세스 안에서 클립보드를 가진다), QA-40 9·10단계(실제 브라우저·CRD: 겹친 찾기의 미추적, 관리자 권한 실행)

### 2026-12-20 — M7 GR 3단계: 앱 안 세션(WebView2), 실험 기능 (rv-ui-dev)

- 범위: [plans/GR.md](plans/GR.md) §4 3단계, §5.7. GR-S0 전에 '앱 안 (실험)'(B-2 형태, §2.3 '변경 (2026-12-19 밤)')으로 넣었다. 기본 실행 방식은 그대로 브라우저 창이고, 켜고 끄는 곳은 `GoogleRemoteFeatures.IsInAppAvailable`·`IsInAppExperimental` 한 곳(둘 다 true). Core·Infrastructure·Rdp는 고치지 않았다. 사이드바 버튼 그대로
- 문서 먼저(같은 작업 안에서): GR.md §5.7 '3단계 구현 확정', ARCHITECTURE §5A '3단계 구현 확정'·로그 규칙·§6.2·§6.3·§7·§8, DESIGN-SYSTEM §2.6 '3단계 구현 확정'·§3.2(연결 편집·구성 요소·설정·연결 목록), TESTING §3(스위치 3개·`WebViewHostTests`·스냅샷)·QA-41(실험 기능 기준으로 다시 씀, S0-1·3·4를 앱으로), PRD GR-03 '실험(S0 전)', ROADMAP M7 3단계, spikes/GR-S0-results §4
- 패키지: `Microsoft.Web.WebView2` 1.0.4402.50(위 표). App csproj 타깃 2개가 arm64·x86 로더와 API 문서 XML을 출력에서 뺀다(배포 약 1.03MB). 이 버전의 .NET 5+용 Wpf 어셈블리가 Windows SDK 투영을 참조하는 것을 발견해 메타데이터로 확인했다 — `WebView2CompositionControl` 계열에만 있고 HwndHost형 `WebView2`·`WebView2Base`에는 없다
- 새 파일 `App/GoogleRemote/`
  - `IWebSessionView`(계약 그대로), `IWebViewControl`(+ 경계 인수 형식, 계약 추가), `WebViewPolicy`(순수: 탐색 분류 — 앱이 연 about:blank를 `Classify` 전에 거름 —, CRD 출처의 클립보드 읽기만 허용, 새 창은 https만 기본 브라우저, Ctrl+Alt+←/→, 설정, 실패 판단)
  - `WebViewSession : IGoogleRemoteSession, IWebSessionView, IInAppSession`(WebView2 형식 없음): 런타임 없음 → WebViewRuntimeMissing, 브라우저 시작은 세션에 한 번(시작 중 [다시 연결]은 같은 시작을 기다림, 실패하면 다음 열기가 다시 시작), 설정 뒤 탐색, SignIn → LoggingOn · 거부 → SignInBlocked · 밖 → 취소 + UnsupportedPage · 허용 → Connected, `SourceChanged` 장치 링크, 실패(`OperationCanceled` 제외) → NavigationFailed + 종류, 브라우저·렌더러 실패 → WebViewFailed(브라우저면 새 세션 필요), 권한·새 창·키(Post)·포커스, [연결 끊기] about:blank → Disconnected(2초 대비), 닫기 about:blank(최대 1초) → 컨트롤 Dispose(UI 스레드의 다음 차례)
  - `WebViewControl` + `WebViewElement : WebView2`(핸들 생성·파괴 로그, `RV.Color.Surface`를 따라가는 `DefaultBackgroundColor`, 시작한 창의 `Closed` → `Lost`), `WebViewEnvironmentProvider`(공유 환경 지연 생성, `RuntimeVersion()`, `IInAppSignIn.ClearAsync` — 계약 변경: `TryClearSignIn(): bool` → `Task<InAppSignInClearResult>`, 잠금 파일·`.delete-pending`·시작 때 지우기) + `WebViewRuntime`(NoInlining), `WebViewTestControl`(Debug 전용 시뮬레이션)
- App 전용 계약 `Sessions/IInAppSession`(`PageFailure`, `NeedsNewSession`) + `WebPageFailure`. `Services/IInAppSignIn`. `ISessionWorkspace.HasInAppSessions`(계약 추가)
- 팩터리: 앱 안이면 `WebViewSession`(컨트롤은 인라인되지 않는 메서드에서 생성), 런타임이 없으면 세션이 Error(WebViewRuntimeMissing) — 화면 [구성 요소 확인]·[브라우저로 열기]
- SessionView: 웹 호스트 자리(`Session.WebHost`, Hidden ↔ 상태 화면, 접근성 이름 "원격 화면: {제목}"), `RemoteHasFocus`는 `IWebSessionView.HasFocus`. PaneView: 세션 영역의 `GotFocus`가 웹 호스트에서 오면 그 패널을 활성(WM_PARENTNOTIFY가 없어도)
- 작업 공간: `NeedsNewSession`인 앱 안 세션의 [다시 연결]은 같은 탭 자리에 새 세션(저장 연결이면 저장된 설정). VM: 페이지 실패 종류의 한국어 보조 문구 8가지, '(실험)' 표시(`GoogleRemoteFeatures.KindText` — 목록 행·탭 툴팁·정보 카드), 편집기 앱 안 설명(실험)
- 설정 '로그인 정보 지우기': 앱 안 세션(닫는 중 포함)이 열려 있으면 흐림 + "앱 안 세션을 모두 닫은 뒤 지울 수 있습니다.", 확인(Danger [지우기]) → 결과를 설정 푸터 완료 상태로, 모달을 닫으면 작업 공간 구독 해제
- 테스트 스위치(Debug 전용, 시작 Warning): `REMOTEVIEW_TEST_GOOGLE_START=about:blank|signin-blocked|navigation-failed`, `REMOTEVIEW_TEST_ASSEMBLY_LOG=1`(가벼움 확인 방법: 어셈블리 로드를 이름으로 로그에 남기고 UI 테스트가 센다), `REMOTEVIEW_TEST_DEVTOOLS=1`
- 스냅샷 검토 중 고친 것: 구성 요소 모달 푸터 요약 "브라우저 창: Microsoft Edge로 엽…" 잘림(2a부터, Edge가 있을 때) → "브라우저 창: Edge로 엽니다"·"…Chrome으로 엽니다"
- 새로 안 사실: WPF WebView2는 초기화를 마친 창이 닫히면 브라우저를 닫는다(옮긴 뒤에도, 어셈블리에서 확인). 분리 창에서 처음 시작한 세션만 해당 → `Lost` → WebViewFailed + 새 세션. 위험 표·QA-41·DESIGN-SYSTEM §2.6에 적었다
- 문자열 +16 −2(`SessionInfo_GoogleBrowser`·`GoogleInApp` → `SessionInfo_GoogleKind`), 바꿈 2(구성 요소 요약)
- 테스트: App 846 → 953(+107). 새 파일 `WebViewPolicyTests`(10개, 사례 46 — WebView2 오류·실패 종류 매핑 포함), `WebViewSessionTests`(가짜 컨트롤 `FakeWebViewControl`, 32개: 설정·상태 전이·차단·밖 페이지·실패·장치 링크·다시 연결 순서·끊기·닫기 순서·권한·새 창·키·포커스·프로세스 실패·컨트롤 잃음·테스트 시작 페이지·늦은 about:blank·로그·시작 공유·UI 컨텍스트 없음), `WebViewEnvironmentProviderTests`(7). 기존 파일: `SettingsGoogleRemoteTests`(+`ClearSignIn_DisabledWhileAnInAppSessionIsOpen` 외 3, 1개를 새 계약으로), `GoogleRemoteFeaturesTests.ThisBuild_HasExperimentalInAppSessions`(`ThisBuild_HasNoInAppSessionsYet`을 새 계약으로), `SessionWorkspaceGoogleRemoteTests`(+2), `SessionViewModelGoogleRemoteTests`(+페이지 실패 8, '(실험)'), `GoogleRemoteSessionFactoryTests`(+1), `ArchitectureTests`(+`WebView2Types_StayInsideTheGoogleRemoteNamespace`, A 세션 계열 판단을 바깥 형식 기준으로), `InAppTestSwitchTests`(2), `AppServicesCompositionTests`(환경 제공자·`IInAppSignIn`), `ConnectionListViewModelTests`·`ConnectionEditorGoogleRemoteTests`·`ComponentsViewModelTests`(새 문구). UI: 새 `WebViewHostTests` 3개(라이트·다크 = 6), `GoogleRemoteSessionTests`·`GoogleRemoteEditorTests`를 새 계약으로(WebView2 행, '앱 안 (실험)', 로그인 정보 지우기 켜짐)
- verify: `-Mode Full` 통과(빌드·단위 2602: App 953, Core 937, Rdp 303, Infrastructure 409 · 포맷 · UI 42: Rdp 9, App 33 — 새 `WebViewHostTests` 6 포함), `dotnet build RemoteView.slnx -c Release` 통과(경고 0). 시작부터 끝(00:4x–01:3x)까지 데스크톱이 풀려 있었다. 앱이 띄운 WebView2 프로세스는 앱과 함께 끝났고 테스트 데이터 폴더도 지워졌다(남은 프로세스·폴더 없음 확인)
- 스냅샷 검토(DESIGN-SYSTEM §7, 라이트·다크): `session-google-signin-blocked`([브라우저로 열기] 강조 · [연결 편집] · [닫기], 오류 코드 줄 없음), `session-google-inapp-error`([구성 요소 확인] 강조 · [브라우저로 열기] · [닫기]), `components-modal-webview2`(WebView2 행 ✖ + [다운로드 페이지], 요약 잘림을 고침), `settings-google-signin-busy`(버튼 40% + 이유 Caption), `settings-google-signin`(푸터 완료 상태 체크 아이콘), `session-google-inapp-floating`(분리 창의 웹 호스트). 잘림·겹침·대비 문제 없음(요약 잘림은 고쳤다). about:blank는 Windows 색 구성에 따라 #121212로 그려진다(테마 표면색은 페이지가 그리기 전의 바탕). 150% 배율은 보지 못했다
- 미검증(사용자 확인 필요): 실제 Google 로그인·CRD 세션 전부 — QA-41(S0-1 로그인 허용 여부와 거쳐 가는 호스트, S0-3 숨김 5분·패널·분리 창 이동 중 유지, S0-4 IME·클립보드 양방향·단축키·포커스), 실제 '로그인 정보 지우기' 뒤 다시 로그인, 배율이 다른 모니터. 알려진 제약: 분리 창에서 처음 시작한 앱 안 세션(위)

### 2026-12-20 — M4 7단계·M7 GR 4단계: 수용 기준 ↔ 테스트 매핑, 효력 없는 단언 고침, 수동 QA 정리 (rv-tester)

- 범위: [plans/M4.md](plans/M4.md) §3의 7단계, [plans/GR.md](plans/GR.md) §4의 4단계. src는 App XAML 한 줄만 바꿨다(테스트 훅: 연결 편집 '기본' 섹션 ScrollViewer에 AutomationId `Modal.ConnectionEditor.BasicScroll`). 새 NuGet 패키지 없음. rv-reviewer가 3단계 코드를 읽는 동안 다른 src는 건드리지 않았다
- 매핑: M4.md §2·GR.md §3 표를 **실제 테스트 이름**(`클래스.메서드`)으로 고치고 PRD 수용 기준을 절 단위로 나눴다. 이름 목록은 테스트 소스에서 뽑아 표의 모든 이름이 있는지와 클래스가 맞는지를 스크립트로 대조했다(저장소 밖)
  - M4: 기준 34개 모두 자동 테스트, 그중 28개는 수동 QA(QA-29–32)도 있음, 빈칸 0
  - GR: 기준 26개 모두 자동 테스트, 그중 24개는 수동 QA(QA-40–44)도 있음, 빈칸 0. GR-09(P2)는 범위 밖
  - 예정 이름과 달랐던 것(M4): `RdpFileServiceTests.Import_ReadsUtf16Utf8AndAnsi` → `…_UnicodeCases`·`…_AnsiCase`, `StartupLoadFailure_OffersRestore` → `ShellRestoreOfferTests.StartupLoadFailure_OffersRestore_AndOpensTheBackups`, `CredentialsSectionTests` → `CredentialsSectionViewModelTests`, `SavedProfiles_ContainNoPlaintext` → `…_ThroughEditsBackupsAndRestore`, `FolderEditorTests` → `FolderEditorViewModelTests`(`Save_ChangesOnlyTheFolderSettings`, `ChildConnections_ResolveTheNewDefaults`), `import-done` → `import-done-light|dark`. 계약이 바뀌어 이름이 바뀐 것: `Load_SchemaV1_MigratesToV2`·`Load_SchemaV3_IsUnsupported` → `Load_SchemaV1_MigratesToV3`·`Load_SchemaV4_IsUnsupported`(GR D3), `NewWorkspace_TakesTheContextItIsCreatedOn_ForEveryLaterTurn`·`OpenSequentially_WorkspaceMadeWithoutAUiContext_Throws_AndOpensNothing` → `Workspace_UsesTheGivenUiContext_NotTheCreatingThreadsOne`·`OpenSequentially_WorkspaceGivenNoUiContext_Throws_AndOpensNothing`(GR 리뷰 A3)
  - 예정 이름과 달랐던 것(GR): `SaveConnection_PrefillsTheCapturedLink` → `SessionWorkspaceGoogleRemoteTests.SaveConnection_PrefillsTheDeviceTheSessionShows`. `Navigation_OutsideTheAllowList_IsCancelled`는 `WebViewPolicyTests`가 아니라 `WebViewSessionTests`에 있다(정책 쪽은 `Navigation_ClassifiesTheTopLevelPage` 등)
- 빠진 테스트: GR-01 "이동·삭제가 RDP와 같다"에 대응하는 테스트가 없었다 → App `ConnectionListViewModelTests.GoogleRemoteRow_MovesAndIsDeletedLikeAnRdpRow`(폴더로 끌어 놓으면 종류·장치 링크를 유지하고 그 자리로 저장, 같은 확인 뒤 삭제하면 목록·저장 파일·'최근' 보기에서 빠짐)
- 효력 없는 단언 고침(재리뷰 지적): `SnapshotTests`(web-01 편집, RDP 새 연결 '직접 입력')와 `GoogleRemoteEditorTests`(집 PC 편집)의 "스크롤 없이 보임"을 `IsOffscreen == false`로 보고 있었다. WPF의 `IsOffscreen`은 `IsVisible`만 따르므로(기본 `IsOffscreenBehavior`) ScrollViewer 밖으로 밀린 필드도 `false`다. **위 2026-12-20 App 리뷰 반영의 (A7) "필드 9개가 화면 안임을 단언"은 그래서 효력이 없었다**(그 줄에 정정 표시)
  - 새 도우미 `AppSession.AssertFitsWithoutScrolling`: 필드마다 배치가 끝나(사각형이 생겨) 있을 때까지 기다린 뒤 한 번 — ScrollViewer의 ScrollPattern `VerticallyScrollable == false`, ScrollViewer가 모달 안, 필드 사각형이 모두 ScrollViewer 안(1px 반올림 허용)
  - 세 곳을 이것으로 바꿨고, `GoogleRemoteEditorTests`에 가장 긴 Google 원격 폼(새 연결 + '앱 안 (실험)' + WebView2 없음의 구성 요소 안내, 스위치 `REMOTEVIEW_TEST_COMPONENTS=missing:WebView2Runtime` 추가)도 더했다. 새 스냅샷 `connection-editor-new-direct-light|dark`('직접 입력'을 고른 RDP 새 연결 — 잘림 없음, 암호 행 아래 여유 약 30px)
  - 효력 확인(저장소 밖 스크립트, UI Automation 패턴만, 임시 데이터 폴더, 앱 정상 종료·폴더 삭제): 새 AutomationId로 찾은 ScrollViewer가 컨트롤 요소이고 ScrollPattern 값이 살아 있다(이 PC 100%: 높이 433px, `VerticalViewSize` 100%). 참고로 '로컬 리소스'에서 '상위 설정 사용'을 끈 폼도 스크롤 없이 들어가지만 마지막 행 아래 여유가 3px뿐이다(이 섹션은 "스크롤 없이" 조건이 없다)
- 수동 QA 정리(TESTING §5): QA-17 4단계(M4·M7 화면의 150% 확인, 서버 불필요), QA-29 준비(QA 데이터 폴더를 먼저 만들기, 포터블 mRemoteNG), QA-32 5단계의 "(6단계 이후)" 삭제, QA-40 11단계(GR-S0 S0-5: 브라우저 켜짐·꺼짐 각 5회, 기준 10/10)와 S0-2·S0-5 기록 방법, QA-41(로그 명령, 6단계에서 설정 바꾸기·사이드바를 마우스로 — 웹 화면에 포커스가 있으면 단축키가 페이지로 간다, S0-1·3·4 통과 기준과 GR-S0-results §3 기록), QA-44(PIN·암호를 명령줄에 넣지 않기), 새 §5.4 '사용자만 할 수 있는 확인'(우선순위 8줄: Google 계정·다른 PC의 CRD 호스트, 실제 mRemoteNG 파일, 실 RDP 서버, 실제 대화 상자·mstsc, 실제 클립보드, 150% 배율, 구성 요소가 없는 PC). §2에 `IsOffscreen` 규칙, §3 스냅샷 목록과 `GoogleRemoteEditorTests` 흐름
- verify: `-Mode Full` 통과(빌드·단위 2603: Core 937, App 954, Rdp 303, Infrastructure 409 · 포맷 · UI 42: Rdp 9, App 33). 시작부터 끝까지 데스크톱이 풀려 있었다. 남은 앱·WebView2 프로세스 없음, 이번 실행의 테스트 데이터 폴더 없음(`%TEMP%\RemoteView.UiTests`에 2026-12-19의 폴더 3개가 전부터 남아 있다)
- 발견한 src 결함: 동작 결함은 없다. Nit(코드와 WebView2 문서 근거, 실행 확인 안 함): Debug 전용 `REMOTEVIEW_TEST_DEVTOOLS=1`은 `AreDevToolsEnabled`만 켜고 브라우저 단축키(F12·Ctrl+Shift+I)와 기본 상황 메뉴('검사')는 끈 채라 DevTools를 열 방법이 없다(`OpenDevToolsWindow` 호출도 없음) — rv-ui-dev
- 남은 것: 사용자 수동 QA(TESTING §5.4), ROADMAP M4 '7단계·8단계' 줄과 M7 4단계 표시(오케스트레이터)

### 2026-12-20 — 리뷰 반영: GR 3단계(앱 안 WebView2) 리뷰·직전 재리뷰 (rv-ui-dev)

- 범위: GR 3단계 리뷰(Blocker 1·Major 4·Minor 10·Nit 8)와 직전 재리뷰의 남은 Major 1·Minor 2. 세부와 이름은 [plans/GR.md](plans/GR.md) §5.6 '재리뷰 반영'·§5.7 '리뷰 반영'. Core·Infrastructure·Rdp는 고치지 않았다. 새 NuGet 패키지 없음. 커밋하지 않음
- 근거: 리뷰어가 본 `Microsoft.Web.WebView2` 1.0.4402.50의 WPF 컨트롤 IL을 NuGet 캐시에서 다시 디컴파일해 확인했다(저장소 밖, `WebView2.OnPreviewKeyDown`·`WebView2Base.Init`·`Uninitialize`·`CoreWebView2_WindowCloseRequested`). WPF-UI 4.3.0의 FluentWindow·TitleBar에 창 수준 키 처리기가 없음도 확인했다
- (B1) `WebViewElement`가 `OnPreviewKeyDown`·`OnPreviewKeyUp`을 base 없이 재정의 — 페이지의 가속 키가 버블링 KeyDown으로 다시 올라가 창의 KeyBinding(Ctrl+W가 앱 안 탭을 닫음 등)을 실행하던 것을 막았다. UI 테스트(Ctrl+W·Ctrl+Tab·Ctrl+K → 변화 없음, Ctrl+Alt+← → 사이드바)는 수정을 되돌리면 실패함을 확인했다
- (M1·M2) **(A)안 채택**: 앱 수명의 숨은 시작 창 `GoogleRemote/WebViewStartWindow`에서 브라우저를 시작한 뒤 `WebViewFrame`(세션 뷰가 담는 고정 컨테이너, `Session.WebHost`)으로 옮긴다. 시작 창 Closing 취소, 앱 종료는 무시하고 닫음(종료 코드 0). 실험(저장소 밖 임시 WPF 앱, about:blank만): 한 번도 보이지 않은 창(`EnsureHandle`·`Visibility=Hidden`)은 HwndHost가 만들어지지 않아 15초 안에 초기화되지 않음 → DWM 가림 + 활성화 없는 `Show()` 직후 `Hide()`로 해결(초기화 약 0.4초, 옮긴 뒤 핸들 유지·렌더링·포커스·크기·배율 100% 정상, UIA에 안 보임, `window.close()`는 시작 창 Closing만). '알려진 제약'(분리 창에서 처음 시작한 세션) 문서를 고쳤다(DESIGN-SYSTEM §2.6, TESTING QA-41, GR.md §5.7, ARCHITECTURE §5A, spikes/GR-S0-results §4, 이 문서 위험 표)
- (M3) 새 창은 사용자 동작일 때만, 세션마다 2초에 1개(`WebViewPolicy.ExternalOpen`, 버린 것은 개수만 로그). (M4) 컨트롤 해제를 하나씩 try/catch, WPF 컨트롤 Dispose·`ControlDisposed()`는 finally(`WebViewControl.Teardown`)
- (재리뷰 Major) 창 찾기 기간을 반열린 구간으로 — 끝 시각의 틱은 후보를 받지 않는다(리뷰어 재현 테스트 추가, 찾기 틱 20 → 19). (재리뷰 Minor) 경합된 (A) 탭은 그 브라우저의 찾기가 모두 끝날 때까지 [다시 열기]를 숨기고 경합 전용 안내(DESIGN-SYSTEM §2.6을 먼저 고침, `IBrowserWindowSession.IsWindowSearchContested`·`BrowserWindowSearches.BusyUntil` 계약 추가). A3 설명(Send/Normal 우선순위)을 코드 주석·GR.md·ARCHITECTURE §7에서 바로잡음(동작 그대로)
- Minor: m1 연결된 웹 클라이언트에서 사용자가 누른 밖 링크는 기본 브라우저로 열고 세션 유지, 상태 화면으로 포커스 이동(허용 목록 좁히기는 S0-1 뒤 Core 몫으로 보류 — 문서에 적음) · m2 [연결 끊기] 2초 뒤 페이지가 그대로면 되돌림 · m3 시작 중 Dispose는 시작 뒤로 미룸 · m4 지우는 중에는 새 환경을 만들지 않음 · m5 앱 표식 `remoteview.owner`·접합점/링크·이름·보호 폴더 검사, `NotDeleted` 결과와 설정 푸터 문구, WebView2 재정의 환경 변수 이름만 Warning · m6 탐색 판단 실패 시 취소 · m7 외부 스킴 실행 모두 거부 · m8 테스트(아래) · RID 게시의 로더 중복 제거(`WebView2NeverCopyLoaderDllToOutputDirectory`, 게시 루트 로더 유지 — win-x64 게시와 RID 없는 새 출력 폴더로 확인)
- Nit: n1 앱 about:blank 요청 정리 · n2 닫는 중 `Lost`는 바로 정리·`HasFocus` false · n4 `ArchitectureTests.UsedTypes`가 인터페이스·이벤트·제네릭 인수·요소 형식까지 · n5 삭제 문구 바로잡음 · n6 QA-41 숨김 10분 넘게 · n7 런타임 없음 화면 [다시 연결](버튼 넷이 상태 화면 440을 넘어 양 끝이 잘리던 것을 스냅샷에서 발견 → 440은 문구에만, 버튼 줄은 한 줄, DESIGN-SYSTEM §2.3) · n8 웹 메시지·호스트 개체 끔 · 테스터 Nit Debug F12 DevTools. n3은 QA-41 관찰 뒤로 미룸
- 문자열 +2(`Session_Google_ExternalContestedDetail`, `Settings_GoogleSignInNotDeleted`). Debug 스위치 값 +1(`REMOTEVIEW_TEST_GOOGLE_START=window-close`)
- 테스트: 단위 2603 → 2635(App 954 → 986). `WebViewPolicyTests`(ExternalOpen, Teardown, 탐색 판단 fail-closed, NoInlining 리플렉션), `WebViewSessionTests`(새 창 빈도·사용자 동작, 밖 링크, 같은 NavigationId 리디렉트 — 가짜 컨트롤 `Redirect`, 끊기 시간 초과, 앞선 요청 잊기, 닫는 중 Lost), `WebViewEnvironmentProviderTests`(남의 폴더·접합점·Inspect·IsDeletablePlace·환경 변수·삭제 중 새 환경), `ExternalBrowserSessionTests`(리뷰어 재현, 경합 대기), `BrowserWindowSearchesTests.BusyUntil…`, `SessionViewModelGoogleRemoteTests`(경합, 런타임 없음 [다시 연결]), `SessionActionsGoogleRemoteTests.BrowserWindow_Contested_HoldsBackReopen`, `SettingsGoogleRemoteTests`(`NotDeleted`), `ArchitectureTests`(제네릭). UI 42 → 46: `WebViewHostTests` +2(분리 창에서 다시 만든 세션 유지, `window.close()`) 외 B1·n7·표식 단계, `GoogleRemoteSessionTests` +2(경합 자리표시, 라이트·다크)
- verify: `-Mode Full` 통과(빌드·단위 2634: Core 937, App 985, Infrastructure 409, Rdp 303 · 포맷 · UI 46: Rdp 9, App 37), 그 뒤 단위 테스트 1개(세션 작업의 경합)를 더해 Fast 2635 통과·`dotnet format --verify-no-changes` 통과(src는 그대로), `dotnet build RemoteView.slnx -c Release --no-incremental` 통과(경고 0). 데스크톱은 내내 풀려 있었다. 남은 앱·WebView2 프로세스 없음, 이번 실행의 테스트 데이터 폴더 없음
- 스냅샷 검토(DESIGN-SYSTEM §7, 라이트·다크): 새 `session-google-contested`([닫기]만, 경합 문구 단어 단위 줄바꿈), 바뀐 `session-google-inapp-error`(버튼 넷 한 줄 — 처음 찍었을 때 양 끝이 잘려 고침), 영향 확인 `session-google-signin-blocked`·`sessions-tabs`·`sessions-grid2x2`(문구 440 줄바꿈 그대로). 잘림·겹침·대비 문제 없음. 150% 배율은 보지 못했다
- 미검증(사용자 확인 필요): 실제 CRD 세션에서의 키(QA-41 3)·분리 창에서 다시 만든 세션 유지(5a)·beforeunload '머무르기'(5b)·밖 링크, m3(시작 중 탭 닫기)·m7(외부 스킴)·m1 포커스 이동은 자동 테스트 없이 코드 검토만, 배율이 다른 모니터 사이 이동(이 PC는 두 모니터 모두 100%)

### 2026-12-20 — 재리뷰 2회차 반영: GR 3단계 Minor 4·Nit 4 (rv-ui-dev)

- 범위: GR 3단계 2회차 재리뷰(승인, Blocker·Major 없음)의 Minor 4·Nit 4. 세부는 [plans/GR.md](plans/GR.md) §5.7의 '재리뷰 2회차' 표시. Core·Infrastructure·Rdp는 고치지 않았다. 새 NuGet 패키지·UI 문자열·XAML 변경 없음. 커밋하지 않음
- (m5, 데이터 안전) 이전 빌드 인정 규칙(표식 없이 `EBWebView`만 있으면 앱 폴더)을 없앴다 — 모든 WebView2 사용자 데이터 폴더의 모양이라 `REMOTEVIEW_DATA_DIR`·포터블 `data`가 다른 앱의 폴더를 가리키면 [로그인 정보 지우기]가 그 프로필을 지우고, 앱 안 세션을 열면 표식이 붙어 영구히 '앱 것'이 됐다. 이제 표식이 없으면 빈 폴더(`Empty`)만 빼고 `NotOurs`. 표식은 앱이 방금 만든 폴더나 빈 폴더에만 쓴다. 내용이 있는데 표식 없는 폴더·링크는 **그대로 쓰되 지우기만 거부**(`NotDeleted` → 기존 설정 푸터 안내, Warning 한 줄·경로 없음). 지울 때 표식을 마지막에 지운다: `Directory.Delete(재귀)`는 실패해도 계속 지워 표식까지 지우므로, 인정 규칙만 없애면 도중에 실패한 폴더가 다음 시작에 영구히 `NotOurs`가 됐다(기존 테스트 `ClearAsync_AFileInUse_DeletesItAtTheNextStart`가 표식 유지·판정 `Ours`까지 본다)
- (m2) [연결 끊기]/[취소] 2초 뒤 페이지가 그대로면 끊기 전이 Connected·LoggingOn일 때만 되돌리고, Connecting이었으면 Disconnected로 끝낸다(진행 화면이 호스트를 숨겨 보이지 않는 '나가시겠습니까?' → 2초 → Connecting이 반복되던 고리). 요청은 그 열기 동안 남아 페이지가 나중에 떠나면 앱의 about:blank로 간다
- (m3, DPI) `WebViewStartWindow.Hold(컨트롤, 대상 창)`: 브라우저를 시작할 때마다 숨은 시작 창을 세션 프레임이 있는 창(없으면 지금의 메인 창) 자리로 물리 픽셀(`GetWindowRect` → `SetWindowPos`)로 옮긴 뒤 초기화한다(최소화된 창이면 그대로). 로그 "start window is over the {MainWindow|FloatingSessionWindow} ({n} %; start window {n} %)" — QA에서 숨은 창의 배율이 따라가는지 본다. 이 PC(두 모니터 100%)에서는 배율 변화를 확인할 수 없다
- (m4, 확인 수단)
  - m7: Debug 스위치 값 `REMOTEVIEW_TEST_GOOGLE_START=external-scheme` — 첫 about:blank 뒤 그 페이지에 iframe을 만들어 지어낸 `mailto:` 주소로 보낸다(최상위 탐색은 세션이 먼저 막으므로 iframe). UI `AFrameAsksToOpenAnotherApp_ItIsRefused`: 거부 로그 정확히 1줄(스킴만), 세션 유지
  - m3: 새 Debug 스위치 `REMOTEVIEW_TEST_WEBVIEW_HOLD=<해제 파일>` — WebView2가 브라우저를 만든 직후(컨트롤은 아직 '시작 중') 해제 파일까지 시작을 멈춘다(`WebViewControl`의 `#if DEBUG`, 시작 Warning, `InAppTestSwitchTests`가 Debug 전용·Warning 확인). UI `ClosedWhileItsBrowserStarts_LeavesNoBrowser_AndTheSignInCanBeCleared`: 멈춘 동안 탭 닫기 → "still starting" → 해제 전 Dispose 0 → 해제 뒤 Dispose 1·브라우저 프로세스 종료 → [로그인 정보 지우기] 켜짐·지움. WebView2 자체의 생성은 멈출 수 없어 그 직후를 멈춘다(미루기 경로는 같고, 미루기를 없애면 실패한다)
  - m1: QA-41 4a(입력 중 앱 안 브라우저 프로세스 종료 → 상태 화면 첫 버튼에 포커스, 키보드만으로 [다시 연결]), 순서는 단위 테스트(아래 Nit)
- Nit: DWM 가림이 실패하면 한 번 보였다 숨기는 동안 화면 밖(-32000, 1×1) · 앱 종료 때 시작 창 Closing은 Debug "closes with the app"만, "asked to close; it stays open"(Information)은 메인 창이 살아 있을 때만 · `FinishClose`·`Dispose`를 try/finally로(예상 밖 예외에도 닫기가 끝나 앱 종료가 멈추지 않음, 예외는 그대로) · 브라우저 프로세스 종료·`Lost` 때 오류 상태를 먼저 올리고 그 뒤 `HasFocus` = false(m1 포커스 이동이 빠지던 순서)
- 테스트: 단위 2635 → 2642(App 986 → 993). `WebViewEnvironmentProviderTests` +2(`AnotherAppsProfileWhereTheDataFolderPoints_IsNeverMarkedNorDeleted` — `AppPaths.Resolve`의 `REMOTEVIEW_DATA_DIR` 위치에 `EBWebView`만 → NotOurs·표식 없음·NotDeleted, `TheAppMarks_OnlyAFolderItMade_OrAnEmptyOne`), 기존 3개를 새 규칙으로(`FillFolder`에 표식, `Inspect`의 `EBWebView`만 → NotOurs, 도중 실패 뒤 표식 유지). `WebViewSessionTests` +5(`Disconnect_WhileConnecting_ThePageStays_TheSessionEnds`, `Disconnect_DuringTheSignIn_ThePageStays_TheSignInGoesOn`, `Close_AnUnexpectedFailureWhileDisposing_StillEndsTheClose`, `BrowserEnded_TheErrorComesWhileThePageStillHasTheFocus` 2 — 가짜 컨트롤 `DisposeFailure`). `InAppTestSwitchTests`에 새 스위치. UI 46 → 48: `WebViewHostTests` +2(위), 기존 3개에 시작 창 위치 로그(메인 창·분리 창)·종료 뒤 "stays open" 1줄 그대로
- 문서: GR.md §5.7(m1·m2·m3·m5·m7·닫기·시작 창·테스트 스위치)·§3(GR-07·GR-08 행), ARCHITECTURE §5A, TESTING §3(스위치·`WebViewHostTests` 7–8)·QA-17 5·QA-41(준비: 표식 없는 개발 빌드 폴더, 4a, 5c, 5d)·§5.4
- verify: `-Mode Full` 통과(빌드·단위 2642: Core 937, App 993, Infrastructure 409, Rdp 303 · 포맷 · UI 48: Rdp 9, App 39 — 6분 44초), `dotnet build RemoteView.slnx -c Release --no-incremental` 통과(경고 0). 데스크톱은 내내 풀려 있었다. 첫 시도에서 새 단위 테스트 하나가 수동 시계 위에서 가짜 브라우저 프로세스의 종료를 기다려 멈췄다 — 그 실행을 끝내고 테스트 도우미를 고쳤으며(브라우저가 이미 끝난 환경), 그 실행이 남긴 임시 폴더는 지웠다. 남은 앱·WebView2 프로세스 없음, 이번 실행의 테스트 데이터 폴더 없음(`%TEMP%\RemoteView.UiTests`의 2026-12-19 폴더 3개는 전부터 있던 것)
- 스냅샷 검토(DESIGN-SYSTEM §7): 화면 변경 없음. `settings-google-signin`(라이트, 푸터 완료 상태)·`session-google-inapp-floating`(다크, 분리 창 웹 호스트)·`session-google-signin-blocked`(다크)·`session-google-inapp-error`(라이트, 버튼 넷 한 줄)를 열어 보았고 이전과 같다(잘림·겹침·대비 문제 없음)
- 미검증(사용자 확인 필요): 배율이 다른 모니터에서 새로 연 앱 안 세션의 선명도·크기와 숨은 시작 창의 배율(QA-17 5·QA-41 5c), CRD가 beforeunload를 쓰는지와 숨은 호스트에서 그 대화 상자가 보이는지(QA-41 5d), 실제 CRD 세션에서 입력 중 오류 뒤 포커스(QA-41 4a). m3 UI 테스트는 WebView2 내부의 정확한 경합(컨트롤러가 생기기 전 Dispose)을 재현하지 않는다

### 2026-12-21 — 앱 안 실사용 결함: 로그인 경유 호스트 허용, 앱 안 오류는 앱 안에서 다시 시도 (rv-ui-dev)

- 범위: 사용자 실사용 결함과 사용자 결정(위 표 2026-12-21)이다. 게시본 앱의 '앱 안 (실험)'에서 개인 계정으로 로그인했다. 앱이 로그인 직후의 `accounts.youtube.com`을 허용 목록 밖으로 막았고, '허용 밖 페이지' 화면은 [브라우저로 열기]를 주 버튼으로 보였다([spikes/GR-S0-results.md](spikes/GR-S0-results.md) §3.1).
  - Core 한 곳(`GoogleRemoteLink`)은 오케스트레이터 허용으로 이번만 rv-ui-dev가 고쳤다.
  - Infrastructure·Rdp는 고치지 않았다. RDP와 브라우저 창(A) 동작은 그대로다. 새 NuGet 패키지 없음. 커밋하지 않음
- 문서 먼저
  - GR.md: §1.1 D7·D11, §3(GR-03·GR-08 행), §5.2(허용 호스트 표 — 일부 확정), §5.5(`IsOpenInBrowserPrimary` 없앰), §5.7 '사용자 결정 반영', §6 위험 표
  - DESIGN-SYSTEM §2.6(표의 (B) 행 셋, '사용자 결정 반영'), ARCHITECTURE §5A, PRD GR-03(요구·수용 기준, "S0-1 개인 계정 통과(2026-12-21)" 메모)
  - TESTING §3(`WebViewHostTests` 2)·QA-41(1–2단계·기대·기록)·QA-44 2, ADR-0006 '추가 (2026-12-21)', spikes/GR-S0-results §3.1 '반영'
- Core: `GoogleRemoteLink.Classify`가 `accounts.youtube.com`(정확히 이 호스트, ASCII 비교)을 SignIn으로 분류한다. 다른 YouTube 호스트·하위 호스트·닮은꼴은 그대로 Outside다. 주석의 '잠정'을 사실대로 고쳤다(허용 호스트는 2026-12-21 관찰로 일부 확정, 거부 경로는 미관찰).
- App
  - `SessionViewModel`: `ShowsReconnect`는 오류 화면이면 늘 true다(전에는 SignInBlocked·UnsupportedPage에서 숨김). 그래서 앱 안 오류의 주 버튼은 [다시 연결]이다. 런타임 없음만 [구성 요소 확인]이 주 버튼이다.
  - `IsOpenInBrowserPrimary`를 없앴다. `SessionView.xaml`의 [브라우저로 열기]는 늘 `RV.Button.Secondary`다. 첫 포커스 규칙은 그대로라 주 버튼이 받는다.
  - 계약 추가 `IInAppSession.RefusedHost`(App 전용)와 순수 `WebViewPolicy.RefusedHost`: https는 호스트 이름만, http는 `http://` + 호스트, 그 밖은 null이다. 포트·사용자 정보·경로·쿼리·조각은 넣지 않는다. `WebViewSession`이 막을 때 넣고, 다시 열기·끊기·다른 문제에서 지운다. 허용 밖 페이지 상세가 이 이름을 보인다.
  - 문자열: 4개를 바꿨다(`Session_Google_UnsupportedPage`·`…UnsupportedPageDetail`·`…SignInBlockedDetail`·`…RuntimeMissingDetail`). 1개를 더했다(`Session_Google_UnsupportedPageHostDetail`). 원문은 DESIGN-SYSTEM §2.6 표에 있다.
  - 그 밖의 '브라우저' 문자열도 훑었다. 편집기의 앱 안 설명, 설정, 구성 요소 모달은 브라우저 창을 권하지 않아 그대로 두었다. 세션 작업 모달의 '브라우저로 열기'도 그대로다.
- 테스트: Core 937 → 959(+22), App 993 → 1016(+23)
  - Core `GoogleRemoteLinkTests.Classify_SignInCookieHost_IsSignIn_OnlyThatExactHost`: SetSID·대소문자·443은 SignIn이다. `www.youtube.com`·`youtube.com`·`consent.youtube.com`·`m.youtube.com`·하위 호스트·`accounts.youtube.com.example.com`·`accounts-youtube.com`·`accounts.youtube.co`·http·8443·사용자 정보·키릴 혼동 문자 3개는 Outside다.
  - App `SessionViewModelGoogleRemoteTests`: `Problem_SelectsTitleDetailAndButtons`(열을 `reconnectPrimary`로 바꿈, 주 버튼은 정확히 하나), `InAppProblems_HaveTheirSecondaryText`(새 문구, 상세에 '브라우저' 없음), 새 `UnsupportedPage_NamesTheRefusedHostOnly`(실제 `WebViewSession` + 가짜 컨트롤 — 상세에 호스트만), 새 `InAppProblem_Reconnect_OpensAgainInTheApp`(3: 같은 세션이 다시 열리고 브라우저 창 세션은 만들지 않음), `SavedConnection_EditOnlyForARefusedSignIn`(+UnsupportedPage 행, [다시 연결] 주 버튼)
  - App 새 `SessionStatusButtonTests.OpenInBrowser_IsNeverTheAccentButton`(XAML), `WebViewPolicyTests.RefusedHost_IsTheHostNameOnly`(15), `WebViewSessionTests`(`Navigation_OutsideTheAllowList_IsCancelled`에 `RefusedHost` 열, 새 `SignInCookieHost_IsPartOfTheSignIn`·`RefusedHost_IsForgottenWhenTheSessionOpensAgain`)
  - UI `WebViewHostTests`의 로그인 차단(이제 [다시 연결]이 있음, 새 상세)·런타임 없음(새 상세) 단언을 새 규칙으로 바꿨다(컴파일만 확인).
- verify: 기본 모드 통과(빌드 + 단위 2,687: Core 959, App 1016, Infrastructure 409, Rdp 303). `dotnet format --verify-no-changes` 통과, `dotnet build RemoteView.slnx -c Release` 통과(경고 0)
- 하지 않은 것: 사용자가 이 PC로 게시본 앱을 쓰는 중이라 UI 테스트(`-Mode Full`)와 스냅샷을 돌리지 않았다. 사용자 앱 프로세스, `%APPDATA%`·`%LOCALAPPDATA%\RemoteView`(WebView2 프로필 포함), `artifacts\publish`는 건드리지 않았다. Google 페이지·실제 브라우저도 열지 않았다.
- 미검증(다음 Full 때): `WebViewHostTests` 로그인 차단·런타임 없음, 스냅샷 `session-google-signin-blocked`(이제 버튼 넷: [다시 연결] 강조 · [브라우저로 열기] · [연결 편집] · [닫기])·`session-google-inapp-error`(새 상세 두 줄)의 잘림·줄바꿈·라이트/다크. 허용 밖 페이지 화면은 아직 스냅샷이 없다(시뮬레이션 스위치 값 추가 후보)
- 사용자 확인 필요: 새 빌드로 QA-41 1–2. 로그인 뒤 앱 안에서 장치 목록까지 가는지 본다. 다른 호스트에서 또 막히면 오류 화면에 보이는 호스트 이름을 알려 준다(국가별 `accounts.google.<국가>`일 수 있다).

### 2026-12-21 — Google 원격 항상 앱 안: 실행 방식 선택 없앰, 브라우저 창은 비상용 (rv-ui-dev)

- 범위: 사용자 결정 2026-12-21 '항상 앱 안'(위 표). 사용자가 '서버1(구글)'(저장값 `"launch": "browser"`)을 열자 바깥 Chrome 창이 떴다. App만 고쳤다. Core 모델·Infrastructure·Rdp는 그대로다. RDP 동작과 사이드바 버튼도 그대로다. 새 NuGet 패키지 없음. 커밋하지 않음
- 문서 먼저: PRD v0.4 §3.7(GR-03 P0·'실험' 뗌, GR-02 비상용, GR-01·05·06·07)·§5 Q9·Q10·Q12·Q13 답, ADR-0006 '추가 (2026-12-21): 항상 앱 안', GR.md §9 '앱 안 단일화'(범위·계약 변경·테스트·남은 확인) + §2.3 메모 + D4·D5·D9·D13·D15·D16·§5.5–5.8에 §9 참조 + §3 매핑 표 이름 갱신(GR-02에 [앱 안에서 다시 열기] 행), ARCHITECTURE §5A, DESIGN-SYSTEM §2.6(먼저)·§3.2(편집기·설정·목록·구성 요소·세션 작업)·§6, TESTING §3·QA-40(비상용 경로)·QA-41(주 경로, 0단계 '서버1(구글)')·QA-42, ROADMAP M7
- 동작
  - 모든 Google 원격 연결(저장 연결·빠른 연결의 CRD 링크·[Google 원격 장치 목록]·일괄 연결, 분할·분리 창 포함)은 앱 안 세션이다. 저장된 `launch`, 설정의 `googleRemoteDefaultLaunch`·`googleRemoteBrowser`는 읽어도 쓰지 않는다. 마이그레이션 없음. 새로 저장하면 `"inApp"`
  - 바깥 브라우저 창은 세션 작업 '브라우저로 열기'(와 앱 안 오류 화면의 보조 버튼)로만, 이번 한 번만 연다. 브라우저는 늘 자동 규칙이다
  - 그 탭의 모든 화면(자리표시·창 닫힘·브라우저 없음·시작 실패)과 세션 작업에 **[앱 안에서 다시 열기]**(주 버튼, 맨 앞). 추적 중인 창만 닫고(탭 닫기와 같은 `CloseAsync`) 같은 탭 자리를 그 탭의 장치로 앱 안 세션으로 바꾼다. [창으로 이동]·[다시 열기]·[구성 요소 확인]은 보조
  - 편집기의 실행 방식 라디오·설명이 없어졌다. 구성 요소 안내는 WebView2 런타임이 없을 때만이다. 설정 'Google 원격'은 [구성 요소 점검…]과 '앱 안 Google 로그인'만 남았다. 목록 행·탭 툴팁·정보 카드는 "Google 원격"만 보인다('(실험)' 없음)
  - 구성 요소 모달: WebView2 런타임(필수)이 맨 위, Edge·Chrome "선택 — 비상용 '브라우저로 열기'에만 필요", CRD 호스트 선택. 푸터 "앱 안에서 열 수 있습니다/없습니다"
  - 설정이 바뀐 세션은 Google 원격이면 장치 링크만 비교한다(저장된 `launch`가 바뀌어도 '설정이 바뀜'이 아니다). 새 설정으로 다시 열면 세션의 방식을 유지한다
- 코드(App): 새 `Sessions/IAppGoogleRemoteSessionFactory`(`CreateBrowserWindow`). `GoogleRemoteSessionFactory`(늘 앱 안, 설정 서비스 뺌), `ExternalBrowserSession`·`BrowserSelection`(자동만), `SessionWorkspace`(`ReopenInApp`, `SessionAction.ReopenInApp`, `Add`·`Recreate`의 `inBrowserWindow`, `SameSettings`), `SessionViewModel`(`ShowsReopenInApp`·`ReopenInAppCommand`·`IsComponentsPrimary`, `KindText` "Google 원격", 브라우저 없음 제목 하나), `SessionActionsViewModel`·`SessionActionsView`(행 `Modal.SessionActions.ReopenInApp`), `SessionView.xaml(.cs)`(`SessionStatus.ReopenInApp` 맨 앞·강조, [창으로 이동] 보조, `StatusComponents` 스타일, 첫 포커스), `ConnectionEditorViewModel`·`ConnectionEditorView`, `GoogleRemoteSettingsViewModel`·`GoogleRemoteSettingsView`·`SettingsViewModel`, `AppSettingsService`(setter 둘 없앰), `QuickConnectViewModel`, `ConnectionItemViewModel`·`ConnectionListViewModel`, `ComponentsViewModel`, `AppServices`. `Services/GoogleRemoteFeatures`는 지웠다
- 문자열: 23개를 지웠다(실행 방식·브라우저 선택·브라우저별 없음·'(실험)'·구성 요소 요약 등). 5개를 바꿨다(`Components_PurposeBrowser`·`…PurposeInApp`·`…PurposeHost`, `Session_Google_ExternalOpenDetail`, `Settings_GoogleHint`). 4개를 더했다(`Session_ReopenInApp`, `SessionActions_ReopenInApp`, `Components_SummaryInApp`·`…NoInApp`)
- 테스트: App 1016 → 1019. 실행 방식 선택에만 있던 테스트는 지우고 새 계약 단언으로 바꿨다(약하게 하지 않음)
  - 지운 것(이유): `ExternalBrowserSessionTests.ChosenBrowserMissing_IsBrowserMissing`(직접 고르는 브라우저가 없어짐 — `Auto_NeitherBrowser_…` 강화, 새 `Reconnect_PicksTheBrowserAgain`). `ComponentsViewModelTests`의 `ChosenBrowserMissing_IsANeededRowWithItsDownloadPage`·`Automatic_NeitherBrowser_BothAreNeeded`·`Automatic_OnlyEdge_OpensWithEdge_ChromeIsOptional`(브라우저 '필요' 판단이 없어짐 — 늘 선택)·`WebView2Row_OnlyWhenInAppIsAvailable`(앱 안이 없는 빌드가 없어짐). `ConnectionEditorGoogleRemoteTests.InAppLaunch_OnlyWithInAppSessions_AndAStoredChoiceIsKept`(라디오 없음). `SettingsGoogleRemoteTests`의 `DefaultLaunch_AppliesToNewConnectionsAndQuickConnect`·`DefaultLaunch_WithoutInAppSessions_…`·`Browser_IsSavedAtOnce_AndAMissingOneIsDimmed`(설정 항목 없음). `GoogleRemoteFeaturesTests`(3, 클래스를 지움). `AppSettingsServiceTests.GoogleRemoteChoices_AreSavedAtOnce`(setter 없음). `SessionWorkspaceGoogleRemoteTests.OwnSettingsChange_…`의 `launch` 변경 사례(뜻이 반대가 됨 → `StoredLaunchChange_DoesNotMarkTheSession`)
  - 바꾼 것: `Rows_ShowStatusVersionAndLink` → `Rows_WebView2First_BrowsersAndHostOptional`, `InApp_IsAWebViewSession_OverItsOwnControl` → `Create_IsAlwaysInTheApp_WhateverWasStored`(저장값 Browser·InApp), `Factory_InApp_OpensABrowserWindowAndSaysSo` → `Factory_SaysWhichWayEachSessionOpens_BySessionIdOnly`, `Factory_SessionsReadTheBrowserSettingAtEveryStart` → `Factory_BrowserWindow_NeverReadsTheStoredBrowserSetting`, `CheckComponents_…AndChecksTheBrowsersAgain` → `CheckComponents_OpensTheComponentsModal`, `ClearSignIn_OnlyWithInAppSessions` → `ClearSignIn_WhileNoInAppSessionIsOpen`, `MissingComponentNotice_FollowsTheBrowserSetting…` → `MissingComponentNotice_IsTheWebView2Runtime_…`, `WindowClosed_OffersReopen` → `WindowClosed_OffersReopenInAppFirst`, `BrowserMissing_NamesTheBrowser…` → `BrowserMissing_HasOneTitle_AndReopenInAppIsTheMainButton`, 빠른 연결 셋(`…IsGoogleRemoteInTheApp`, `Connect_CrdLink_OpensInTheApp`, `DeviceList_OpensInTheApp`), `GoogleRemoteRow_ShowsItsKindOnly`
  - 새 단언: 'browser'로 저장된 연결이 앱 안(`SessionWorkspaceGoogleRemoteTests.SavedAsBrowser_OpensInTheApp`, `ConnectionEditorGoogleRemoteTests.Save_StoredAsBrowser_IsSavedInApp`), 빠른 연결 CRD 링크·장치 목록이 앱 안(`QuickConnect_DeviceLinkAndDeviceList_OpenInTheApp`), '브라우저로 열기' 뒤 [앱 안에서 다시 열기]로 돌아옴(`ReopenInApp_ReplacesTheBrowserWindowSessionWithAnInAppOne`, `ReopenInApp_ClosesOnlyTheTrackedWindow` — 실제 `ExternalBrowserSession`, `ReopenInApp_SavedSettingsChanged_…`, `ReopenInApp_InAppOrRdpSession_DoesNothing`, `Reconnect_BrowserWindowWithNewSettings_StaysABrowserWindow`, `External_ReopenInApp_IsTheMainButtonOfEveryBrowserWindowScreen`, `InApp_NeverOffersReopenInApp`, `SessionActionsGoogleRemoteTests.BrowserWindow_OffersReopenInApp`, XAML `SessionStatusButtonTests.ReopenInApp_IsTheAccentAndComesFirst_…`), 편집기·설정에 실행 방식 컨트롤 없음(`Form_HasNoWayToOpen`, `Section_HasNoWayToOpenNorBrowser` — VM 멤버와 XAML AutomationId), 구성 요소 순서·필수/선택(`Rows_WebView2First_…`, `RuntimeMissing_IsTheNeededRow_…`, `NeitherBrowser_BothAreOptional_…`), `GoogleRemoteSessionFactoryTests.RdpConnection_IsRefusedByBothWays`, `AppSettingsServiceTests.Service_HasNoGoogleRemoteSetters`
  - RDP 회귀 방지: 같은 자리에 새로 만든 세션의 '설정이 바뀜' 계산을 `Recreate` 한 곳으로 모았으므로 `SessionWorkspaceTests.Reconnect_AfterTheSettingsChanged_StartsANewSessionInTheSameTab`에 새 세션의 `HasNewSettings` = false 단언을 더했다
  - UI(컴파일만, **실행하지 않음**): `AppSession.Launch`가 모든 UI 테스트에 `REMOTEVIEW_TEST_GOOGLE_START=about:blank`를 기본으로 넣는다(스위치를 잊은 테스트도 Google에 가지 않음). `AppSession.DeleteDirectory`는 WebView2 프로세스가 파일을 놓을 때까지 최대 10초 다시 지운다. `GoogleRemoteSessionTests`(4: 빠른 연결 → 앱 안 → [세션 작업] '브라우저로 열기' → 자리표시·[앱 안에서 다시 열기], 브라우저 없음은 `missing`, 경합은 두 탭을 잇달아 브라우저로), `GoogleRemoteEditorTests`(실행 방식·브라우저 컨트롤 없음, `"launch": "inApp"`, 구성 요소 모달 WebView2가 위, 빠른 연결 둘이 앱 안), `WebViewHostTests`(연결을 '브라우저 창'으로 심음, D14는 시작·RDP만 — RDP 빠른 연결 둘로 B1의 Ctrl+Tab 유지, 종류 "Google 원격", 설정에 `Launch.InApp` 없음). `SnapshotTests`는 Google 원격을 쓰지 않아 그대로다
- verify: 기본 모드 통과(빌드 + 단위 2,690: Core 959, App 1019, Infrastructure 409, Rdp 303). `dotnet format --verify-no-changes` 통과, `dotnet build RemoteView.slnx -c Release` 통과(경고 0). UiTests는 Debug·Release로 컴파일만 했다
- 하지 않은 것: 사용자가 이 PC를 쓰는 중이라 UI 테스트(`-Mode Full`)와 스냅샷을 돌리지 않았다. 사용자 앱 프로세스, `%APPDATA%`·`%LOCALAPPDATA%\RemoteView`(WebView2 프로필 포함), `artifacts\publish`는 건드리지 않았다. Google 페이지·실제 브라우저도 열지 않았다
- 미검증(다음 Full 때): 위 UI 테스트 3개 클래스, 스냅샷 `session-google-external`·`session-google-error`·`session-google-contested`(버튼 줄 맨 앞 [앱 안에서 다시 열기] 강조 — 버튼 넷이 한 줄에 들어가는지), `components-modal`(새 순서·용도 문구 길이), `settings-google`, `connection-editor-google(-new)`(이제 둘 다 WebView2 안내가 보임), `connection-list-google`의 라이트/다크
- 사용자 확인 필요: 새 빌드로 QA-41 0단계('서버1(구글)'이 바깥 창 없이 탭 안에서 열리는지)와 1–7, QA-40(비상용 '브라우저로 열기'와 [앱 안에서 다시 열기]가 그 창을 닫는지), QA-42 1·3단계

### 2026-12-21 — '항상 앱 안' 리뷰 반영: Major 1·Minor 4·Nit 8 (rv-ui-dev)

- 범위: rv-reviewer의 '항상 앱 안' 변경 리뷰와 사용자 확정 사항(CLAUDE.md — 바깥 브라우저 창은 세션 작업의 '브라우저로 열기'(비상용)로만, 앱은 브라우저로 유도하지 않음). App을 고쳤다. Core는 주석만 고쳤다(n3, 오케스트레이터 허용 — 이번만). Infrastructure·Rdp와 RDP 동작은 그대로다. 새 NuGet 패키지 없음. 커밋하지 않음
- 문서 먼저: GR.md §9.6(새 절) + §1.1 D7·D11·D15, §2.3 메모, §3 행, §5.5·§5.7·§5.8, §6 위험 표, §9.1·§9.2·§9.4에 참조. PRD GR-02·GR-03·§5 Q13, DESIGN-SYSTEM §2.3·§2.6(표, '리뷰 반영 (2026-12-21)')·§3.2(빠른 연결·세션 작업·편집기 안내), ARCHITECTURE §5A·§6.3, ADR-0006, spikes/GR-S0-results §3.1, TESTING §3·QA-40 10·QA-41 2·6a·QA-42 4·QA-44 2
- 지적별
  - M1(대체 세션이 탭의 신원을 버림): 새 `SessionWorkspace.TabConnection`(세션의 연결 + 탭의 지금 `ConnectionId`·이름)을 `OpenInBrowser`·`ReopenInApp`·[다시 연결]의 '새 세션 필요 + 저장 연결 없음' 경로가 쓴다. 저장한 빠른 세션은 왕복 뒤에도 그 연결이고(SS-02 — 목록에서 열면 같은 탭), 바꾼 이름은 그대로, 지운 연결은 빠른 세션으로 남는다
  - m1(새 창의 CRD 장치가 바깥 창으로 열림): 순수 `WebViewPolicy.NewWindow`(CrdDevice·CrdPage·Other). CRD 장치는 App 전용 이벤트 `IInAppSession.DeviceRequested`(UI 스레드의 다음 차례) → 작업 공간이 ① 그 장치를 보여 주는 탭 ② 그 링크의 저장 연결 ③ 빠른 세션 "Google 원격 · {끝 8자}" 순으로 앱 안 탭을 연다. 그 밖의 CRD 페이지는 열지 않고 로그 한 줄(호스트·분류). 관계없는 https만 기본 브라우저. M3 빈도 규칙은 셋 모두 같다
  - m2: 추적하지 않은 브라우저 창 화면(찾는 중·못 찾음·경합)의 보조 문구가 [앱 안에서 다시 열기]·탭 닫기로 그 창이 닫히지 않는다고 말한다
  - m3: `SameSettings(saved, session)` — 저장된 장치 링크가 없으면 어느 장치와도 같다. 링크 없는 저장 연결의 탭이 왕복해도 [다시 연결]이 장치 목록이 아니라 그 탭의 장치로 다시 붙는다
  - m4: 편집기 장치 링크 안내와 빠른 연결의 스킴 없는 링크 안내가 바깥 브라우저 주소 창을 말하지 않는다
  - n1: 새 설정으로 같은 탭 자리를 다시 열면(설정이 바뀐 탭의 [다시 연결|다시 열기], 오류 화면 '연결 편집' 저장 뒤 자동 다시 연결) 비상용 브라우저 창 탭도 앱 안이다. n2: 그래서 `CreateBrowserWindow`는 `OpenInBrowser`만 부른다(주석·ARCHITECTURE 정정)
  - n3: 낡은 주석(App `SessionViewModel`·`SessionActionsViewModel`, Core `GoogleRemoteProblem.BrowserMissing`·`GoogleRemoteLaunch`·`BrowserPreference`·`AppSettings` 두 속성·`GoogleRemoteSettings.Launch`·`IGoogleRemoteSession.Launch`, GR.md §6)
  - n4: 앱 안 오류 화면의 [브라우저로 열기]를 모두 없앴다(`SessionViewModel.ShowsOpenInBrowser`·`OpenInBrowserCommand`, `ISessionActions.OpenInBrowser`, XAML `SessionStatus.OpenInBrowser`). 허용 밖 페이지·앱 안 브라우저 오류 제목에서 '브라우저'를 뺐다. 세션 작업의 '브라우저로 열기'는 그대로
  - n6: `WebViewPolicy.RefusedHost` — 허용 호스트가 포트·사용자 이름 때문에 막혔으면 null(일반 문구)
  - n7: 저장값만 단언하던 테스트 이름 3개(`QuickConnectViewModelTests`)와 `SettingsGoogleRemoteTests` 주석을 사실대로
  - n8: 사용자가 있던 탭이 같은 자리의 새 Google 원격 세션으로 바뀌면 작업 공간이 기억했다가 상태 화면 버튼 줄이 나올 때 포커스를 요청한다(첫 버튼, [닫기] 제외. 페이지는 `Ready` 규칙, 사용자가 옮긴 포커스·모달·원격 입력 중이면 하지 않음). RDP 교체는 그대로. `FocusContent` 버튼 순서는 소스 테스트로 고정
  - 범위 밖: 쓰는 곳이 없는 `ConnectionList_Connect`를 지웠다(확인: src·tests·XAML 참조 0)
- 문자열: 7개를 바꿨다(`Session_Google_ExternalFindingDetail`·`…ExternalUntrackedDetail`·`…ExternalContestedDetail`, `Session_Google_UnsupportedPage`, `Session_Google_WebViewFailed`, `Editor_DeviceUrlHint`, `QuickConnect_DeviceLinkWithoutScheme`). 2개를 지웠다(`Session_OpenInBrowser`, `ConnectionList_Connect`). 원문은 DESIGN-SYSTEM §2.6·§3.2와 GR.md §9.6
- 테스트: App 1019 → 1053(+34, Theory 사례 포함)
  - 새로: `SessionWorkspaceGoogleRemoteTests`(M1 `SavedQuickSession_BrowserWindowAndBack_KeepsItsConnectionAndTitle`·`RenamedConnection_…`·`DeletedConnection_…`, m1 `PageAsksForADeviceInANewWindow_OpensItInTheApp`·`…_ReusesTheTabThatShowsIt_OrItsSavedConnection`, m3 `LinklessSavedConnection_BrowserWindowAndBack_ReconnectsToTheTabsDevice`, n1 `EditSave_BrowserWindowInError_ReconnectsInTheApp`, n8 `ReplacedTab_ItsNewScreensFirstButton_GetsTheFocus_OnceItSettles`), `WebViewSessionTests`(`NewWindow_CrdDevice_AsksForAnInAppTab_NeverTheDefaultBrowser`, `NewWindow_OtherCrdPage_OpensNothing_AndLogsHostAndPageOnly`, n6 사례 2), `WebViewPolicyTests`(`RefusedHost_AnAllowedHostRefusedForItsPortOrUserName_IsNotNamed` 9, `NewWindow_CrdDeviceIsAnInAppTab_…` 10), `SessionViewModelGoogleRemoteTests.External_UntrackedWindow_SaysReopeningInTheAppLeavesItOpen`, `SessionStatusButtonTests.FirstFocus_FollowsTheButtonOrder_WithoutEditOrClose`, `ConnectionEditorGoogleRemoteTests.DeviceUrlHint_ShowsTheAppsOwnWayToALink`
  - 바꾼 것: `Reconnect_BrowserWindowWithNewSettings_StaysABrowserWindow` → `…_OpensInTheApp`(n1로 뜻이 반대), `SessionStatusButtonTests.OpenInBrowser_IsNeverTheAccentButton` → `StatusScreen_HasNoOpenInBrowser_AndReconnectFollowsTheViewModel`(버튼이 없어짐), `QuickConnectViewModelTests` 이름 3개(n7), `Problem_SelectsTitleDetailAndButtons`(열 `openInBrowser` 삭제, 새 제목, 제목에 '브라우저' 없음), `ReopenInApp_ReplacesTheBrowserWindowSessionWithAnInAppOne`(링크 없는 저장 연결이라 m3로 '설정이 바뀜' 아님), `Ready_OnlyForInAppSessions`(브라우저 창 탭의 요청은 n8의 한 번뿐), `OpenInBrowser_ReplacesTheTabWithABrowserSessionThisTimeOnly`(세션 작업 경로), `UnsupportedPage_NamesTheRefusedHostOnly`(+n6)
  - M1 수정을 되돌리면 M1 테스트 3개가 실패함을 확인했다
  - UI(컴파일만, **실행하지 않음**): `WebViewHostTests` 로그인 차단(상태 화면에 [브라우저로 열기] 없음 → 세션 작업 '브라우저로 열기'로 브라우저 창)·런타임 없음([브라우저로 열기] 없음), `GoogleRemoteSessionTests`(경합 새 문구, 못 찾음 화면이 "그 창은 그대로입니다"로 끝남)
- verify: 기본 모드 통과(빌드 + 단위 2,724: Core 959, App 1053, Infrastructure 409, Rdp 303). `dotnet format --verify-no-changes` 통과, `dotnet build RemoteView.slnx -c Release` 통과(경고 0). UiTests는 Debug·Release로 컴파일만 했다
- 하지 않은 것: 사용자가 이 PC를 쓰는 중이라 UI 테스트(`-Mode Full`)와 스냅샷을 돌리지 않았다. 사용자 앱 프로세스, `%APPDATA%`·`%LOCALAPPDATA%\RemoteView`, `artifacts\publish`는 건드리지 않았다. Google 페이지·실제 브라우저도 열지 않았다
- 미검증(다음 Full 때): 위 UI 테스트, 스냅샷 `session-google-external`·`session-google-contested`(보조 문구가 3–4줄 — 잘림·줄바꿈), `session-google-signin-blocked`(버튼 셋)·`session-google-inapp-error`(버튼 셋), `connection-editor-google(-new)`(새 안내 두 줄)의 라이트/다크. n8 포커스는 단위 테스트(요청 수)만 — 실제 첫 버튼 포커스는 QA
- 사용자 확인 필요: QA-41 6a(앱 안 장치 목록에서 Ctrl+클릭·가운데 클릭이 새 창 요청이 되어 앱 안 새 탭으로 열리는지 — 같은 탭 탐색이면 그대로 앱 안), QA-40 10(저장한 빠른 세션 왕복·이름 바꾸기·새 설정의 [다시 열기]가 앱 안), QA-41 2(오류 화면에 [브라우저로 열기] 없음)

### 2026-12-21 — 외부 접속(VPN) 하네스 작성 (rv-architect)

- 범위: 사용자 결정(위 표 2026-12-21 "외부 접속은 VPN 형식")의 하네스(계획·결정·요구사항·설계)다. docs/만 고쳤다. src/·tests/·CLAUDE.md는 건드리지 않았다. 개발은 사용자가 하네스를 본 뒤 시작한다. 커밋하지 않음
- 새로 만든 것
  - [adr/0007-vpn-external-access.md](adr/0007-vpn-external-access.md): **제안 — 사용자 확인 필요**(Tailscale 선택). 맥락·결정 7개·대안 12개와 기각 이유·결과
  - [plans/VPN.md](plans/VPN.md)
    - 'M8 — 외부 접속(VPN)'. 범위, 결정 D1–D13
    - VP-S0 스파이크 7항목과 분기
    - 수용 기준 → 검증 표
    - 단계 1a·1b(rv-core-dev) → 2a·2b·2c(rv-ui-dev) → 3(rv-tester) → 4(rv-reviewer)
    - C# 계약 초안, 로그 정책, 테스트 스위치, 위험, 열린 질문
- 고친 것
  - PRD v0.5: §1·비목표, ST-01, 새 §3.8 VP-01–07, NFR-01 메모, §5 Q14–Q19
  - ARCHITECTURE: 머리말, §1, 새 §5B, §7 한 줄
  - DESIGN-SYSTEM: §2.3 한 줄, 새 §2.7(상태 화면 안내 표·버튼 순서), §3.2 표(Tailscale 기기 모달·설정·편집기·빠른 연결·구성 요소), 새 상세 셋(설정 '외부 접속', 'Tailscale 기기', [Tailscale 기기] 링크)
  - ROADMAP: M8 절(M7 다음·M5보다 먼저 — 제안)
  - TESTING: §3 외부 접속 항목, §5.2 QA-50–54, §5.3 공통 준비·절차 다섯, §5.4 두 줄
  - ADR-0005·0006 추가 절, RDP-FEATURE-MATRIX 한 줄
  - 이 문서의 '사용자 확인 대기'
- 주요 설계 결정(plans/VPN.md §1.1)
  - 앱은 VPN을 만들지 않는다. Tailscale만 연동한다.
  - 연동은 읽기 전용이다
    - 실행하는 것: 고정 인수 `tailscale.exe status --json`(창 없음, 5초, 4M자 상한, 전체 경로만)과 Tailscale 앱 띄우기(인수 없음)
    - 상태를 바꾸는 명령은 없다.
  - 감지는 `IComponentProbe`·`ComponentLinks`에 `RemoteComponent.Tailscale`로 재사용한다.
    - Google 원격용 구성 요소 모달에는 행을 넣지 않고, 설정의 새 섹션 '외부 접속'에 둔다(D3 — 오케스트레이터 제안과 다른 점, 이유는 그 절).
  - 확인은 앱 시작 때·주기적으로 하지 않는다.
  - 세션 안내는 연결을 막거나 늦추지 않는다(D8).
  - 새 NuGet 패키지·프로젝트가 없다(System.Text.Json, advapi32 P/Invoke).
- 개발 PC에서 읽기만 해서 확인한 것(2026-12-21)
  - Windows 11 Pro(빌드 26300)는 `EditionID`가 Professional이고 `ProductName`은 "Windows 10 Pro"로 남아 있다.
  - 원격 데스크톱 설정(`fDenyTSConnections`)과 방화벽 규칙(`RemoteDesktop-UserMode-In-TCP`·`-UDP`)은 따로 켜지고 꺼진다. 하나만 켜져 있을 수 있다. → plans/VPN.md §2.1·§2.3(VP-07 분기)에 적었다.
  - `System.ServiceProcess.ServiceController`는 공유 프레임워크(Microsoft.NETCore.App·WindowsDesktop.App 10.0.11)에 없다 → 서비스 상태는 P/Invoke로 한다(D12).
- 검증: 문서만 바꿨으므로 verify는 돌리지 않았다. 링크·이름 교차 확인은 문서 안에서만 했다.
- 사용자 확인 필요: ADR-0007(Tailscale), PRD §5 Q14–Q19, VP-S0 스파이크 참여(위 '사용자 확인 대기')

### 2026-12-21 — M8 VPN 1a·1b단계: Core·Infrastructure (rv-core-dev)

- 범위: [plans/VPN.md](plans/VPN.md) §4 1a·1b, 계약 §5.1–5.3(이름 그대로). VP-S0 스파이크 전이라 기본값(§2.3)으로 했다. 사용자 추가 요구(Tailscale이 없으면 공식 다운로드 링크 안내)의 Core 몫을 넣었다. 안내 문구·화면은 2단계(rv-ui-dev) 몫이다. App 코드는 고치지 않았고 그대로 컴파일된다. 커밋하지 않음
- 문서: plans/VPN.md §5.1·§5.2·§5.3 '1단계 구현 확정', ARCHITECTURE 머리말·§1·§2 표·§5B(제목, ADR 승인 반영, '1단계 구현 확정'), ROADMAP M8 1a·1b 체크
- Core(1a, 순수 — 프로세스·레지스트리·SCM 없음)
  - `Tailscale/`
    - `TailscaleStatus`·`TailscaleDevice`·`TailscaleBackendState`: 값 비교, `OnlinePeerCount` 더함, `ToString()`에 이름·주소 없음
    - `TailscaleStatusParser`: `System.Text.Json`. 4M자·깊이 64 상한, 모르는 필드 무시, 형식이 다르면 기본값, 예외 없음. `AuthURL`·`User`·키·엔드포인트는 읽지 않는다.
    - `TailscaleAddress`: 100.64.0.0/10·fd7a:115c:a1e0::/48·`*.ts.net` 판별(표준 IPv4 표기만, ASCII 레이블만), CGNAT 대역 판별, 피어 찾기
    - `TailscaleDiagnosis`: (호스트, 스냅샷, 연결 중/실패) → 안내 11종 또는 None. 100.64/10 IPv4에는 '없음'·'기기 없음'을 내지 않는다. 이 PC 자신의 주소면 None이다.
  - `Abstractions/Tailscale.cs`(`ITailscale`·`TailscaleSnapshot`·`TailscaleAvailability`·`TailscaleFailure`), `Abstractions/RemoteDesktopHost.cs`(`IRemoteDesktopHostProbe`·`RemoteDesktopHostStatus`·`RemoteDesktopHostEdition` — Unknown이 기본값)
  - (1b) `RemoteComponent.Tailscale`(끝에), `ComponentLinks.DownloadPage(Tailscale)` = `https://tailscale.com/download`, `ComponentLinks.TailscaleRdpGuide` = `https://tailscale.com/kb/1095/secure-rdp-windows`
- Infrastructure(1b)
  - `Tailscale/LocalTailscale`(public): `CheckAsync`는 스레드 풀에서 설치 → SCM → `tailscale.exe status --json` 한 번을 한다. `OpenApp`은 `tailscale-ipn.exe`를 인수 없이 띄운다. 로그는 한 줄이고 상태·개수만 남긴다.
  - internal: `TailscaleInstallation`(서비스 `ImagePath`의 드라이브 경로 폴더 또는 `%ProgramFiles%\Tailscale`, 전체 경로만), `WindowsServiceStatus`(`advapi32` `LibraryImport`, 읽기 권한만), `WindowsProcessRunner`(전체 경로만, 셸·창 없음, `ArgumentList`, 표준 입력 즉시 닫음, 5초 제한·취소 때 토큰 콜백으로 트리 종료, 4M자 상한, 표준 오류는 읽어 버림)
  - `Components/RemoteDesktopHostProbe`(public, 레지스트리만): 에디션·Windows 이름(빌드 22000부터 11)·켜짐(정책 우선)·포트. `ComponentProbe.Probe(Tailscale)`, `IRegistryReader.GetInt32`(DWORD)
  - 새 NuGet 패키지 없음, 새 프로젝트 없음. 상태를 바꾸는 명령(`up`·`down`·`login` 등)은 어디에도 없다.
- 테스트(실제 Tailscale·네트워크를 쓰지 않음. 레지스트리·파일·SCM·실행기는 가짜 경계. 예외는 계획대로 두 곳이다: `WindowsProcessRunnerTests`는 `cmd.exe`만 실행하고, `WindowsServiceStatusTests`는 SCM에서 `RpcSs`와 없는 이름을 읽기만 한다)
  - Core 959 → 1175
    - `TailscaleStatusParserTests` 26개 메서드(픽스처 `Tailscale/*.json` 5개, 지어낸 값만)
    - `TailscaleAddressTests` 7, `TailscaleDiagnosisTests` 14
    - `ComponentLinksTests`(Tailscale 행, `Tailscale_DownloadPage_IsTheOfficialPage`, `TailscaleRdpGuide_IsTheOfficialKb`)
    - `ArchitectureTests`(금지 목록에 `System.Diagnostics.Process`)
  - Infrastructure 409 → 532
    - `LocalTailscaleTests` 19(설치 없음·서비스 멈춤이면 실행 없음, SCM 모름이면 CLI 실행, CLI 실패 6종, 고정 인수·전체 경로·5초·4M자, 폴더 찾기 12사례에서 `PATH`를 쓰지 않음, 호출 스레드를 막지 않음, 취소, `OpenApp` 인수 없음·실패, 로그에 이름·주소·로그인 링크·경로 없음)
    - `WindowsProcessRunnerTests` 12, `WindowsServiceStatusTests` 3, `RemoteDesktopHostProbeTests` 11
    - `ComponentProbeTests` +3(Tailscale)
    - 레지스트리·파일 가짜는 공유 파일 `ComponentFakes.cs`로 옮겼다.
  - App.Tests: `TestSupport.cs`의 `FakeComponentProbe` 사전에 `Tailscale`(없음) 한 줄(계획이 허용한 예외). App 1053개는 그대로 통과한다.
- 이 PC 수동 확인(테스트 아님, 읽기만, 저장소 밖 임시 프로젝트가 빌드된 DLL을 참조)
  - `RemoteDesktopHostProbe` = "Windows 11 Pro"·Supported·켜짐·3389
  - `ComponentProbe(Tailscale)` = 없음
  - `LocalTailscale.CheckAsync` = NotInstalled(13 ms, 아무것도 실행하지 않음)
  - `OpenApp` = false
- verify: Fast 통과(빌드·단위 3,063: Core 1175, App 1053, Infrastructure 532, Rdp 303), `dotnet format --verify-no-changes` 통과. UI 테스트는 돌리지 않았다(사용자가 PC를 쓰는 중, 이번 단계는 UI 변경 없음). 테스트가 띄운 `cmd.exe`가 남지 않았음을 확인했다.
- 미확인(VP-S0 S0-3 뒤): 실제 `status --json`의 키·형식(파서 픽스처와 대조), 서비스 이름·`ImagePath`·exe 이름, 보통 권한에서 1초 안에 끝나는지, Tailscale 서비스의 SCM 조회 권한
- 2단계(rv-ui-dev)에 필요한 것
  - `TestComponentProbe`에 Tailscale을 넣는다(§5.7).
  - DI에 `LocalTailscale`·`RemoteDesktopHostProbe`를 등록한다.
  - 구성 요소 모달의 `Detect()`는 이제 Tailscale 키도 읽는다(행은 없다, D3). 원하면 보이는 구성 요소만 감지하게 줄일 수 있다.

### 2026-12-21 — M8 VPN 2a·2b·2c단계: App (rv-ui-dev)

- 범위: [plans/VPN.md](plans/VPN.md) §4 2a·2b·2c, 계약 §5.4–5.5(이름 그대로), 사용자 결정(2026-12-21: 공식 다운로드 링크 안내 세 곳·보안 수칙). VP-S0 전이라 기본값(§2.3)으로 했다. 앱은 Tailscale 상태를 바꾸는 명령을 실행하지 않고, 로그인 정보·키를 다루지 않는다. 사이드바 버튼은 늘리지 않았다(설정 섹션·편집기·빠른 연결·상태 화면에서 들어간다). 커밋하지 않음
- 문서(코드보다 먼저)
  - PRD §3.8: ADR-0007 상태 '승인(2026-12-21)', 사용자 결정 블록(다운로드 링크·보안 수칙), VP-01–04 수용 기준
  - plans/VPN.md: 머리말 상태, D8·D9 '사용자 결정 반영', §5.4.2·§5.5, 새 §5.5A '2단계 구현 확정', §5.7 별칭 규칙
  - DESIGN-SYSTEM §2.7·§3.2: [Tailscale 받기], 보안 수칙, '2a/2b/2c 구현 확정'
  - ARCHITECTURE 머리말·§1·§5B '2단계 구현 확정', TESTING §3(단위·UI 테스트·스냅샷 목록)·QA-50·52·54, ROADMAP M8 2a–2c 체크
- 2a — 상태 창구·테스트 스위치·설정 '외부 접속'
  - `Services/ITailscaleStatus.cs`: `TailscaleStatusCache`(동시 요청을 확인 하나로 묶음, 최대 나이, 세대 번호 — [Tailscale 열기]가 결과를 버린다)
  - DI: `ITailscale`→`LocalTailscale`, `ITailscaleStatus`→캐시, `IRemoteDesktopHostProbe`→`RemoteDesktopHostProbe`, `TailscaleDevicesViewModel`. 컨테이너를 만들 때는 아무것도 확인하지 않는다.
  - 테스트 스위치(Debug 전용, 시작 로그 Warning)
    - `REMOTEVIEW_TEST_TAILSCALE`: `TestTailscale`. 프로세스를 띄우지 않고, JSON 파일은 실제 파서를 거친다.
    - `REMOTEVIEW_TEST_RDP_HOST`: `TestRemoteDesktopHostProbe`
    - `TestComponentProbe`가 Tailscale 스위치를 따른다.
    - `.invalid` 별칭은 스위치가 켜져 있고 `missing`이 아닐 때만 켠다. 그래야 기존 UI 테스트의 오류 화면이 바뀌지 않는다(계획과 다른 점 — §5.5A).
  - 설정 '외부 접속'(Google 원격과 단축키 사이)
    - '이 PC' 카드
      - Tailscale 행: 상태·버전·이 PC의 이름·기기 수와, [Tailscale 열기] 또는 [다운로드 페이지]
      - 원격 데스크톱 받기 행: 에디션·켜짐·포트와 [원격 데스크톱 설정 열기]
    - 준비 순서 일곱 단계(링크 셋), 보안 수칙 넷, 공식 안내 링크
    - 확인은 섹션을 처음 열 때만 한다.
    - 브라우저로 열지 못하면 주소와 [주소 복사]를 보인다(`OfficialPage` → `MessageViewModel.ErrorWithCopy`).
    - Windows 설정은 `ISystemLauncher.OpenSettingsPage`로 연다(`ms-settings:` 두 페이지 고정).
  - 구성 요소 모달(Google 원격)의 `Detect()`는 보이는 넷만 감지한다(`ComponentsViewModel.Shown`).
- 2b — 'Tailscale 기기' 모달(S)과 [Tailscale 기기]
  - 모달
    - 열 때 새로 한 번 확인한다.
    - 목록: 이 PC와, 이름도 주소도 없는 기기는 뺀다. 온라인 → Windows → 이름 순이다.
    - 행: 이름·OS·온라인/오프라인(마지막 연결)·만료·IP
    - '넣을 주소': MagicDNS 이름(기본) 또는 IP
    - 원인 화면 9종. 없음이면 [다운로드 페이지]와 [외부 접속 준비](설정을 이 모달 위에 연다)
  - 편집기(RDP만)와 빠른 연결의 레이블 줄 오른쪽에 [Tailscale 기기]가 있다(설치됐을 때만).
    - 고르면 편집기는 호스트를 채우고, 이름 칸이 비어 있으면 이름도 채운다. 빠른 연결은 주소만 채운다.
    - 연결·저장하지 않고, 포커스는 그 칸 끝으로 간다.
- 2c — 상태 화면 안내
  - `Sessions/TailscaleSessionHints`: Tailscale 주소인 RDP 세션만 본다.
    - 진단 시점: Connecting(2초 안 결과 재사용)과 Network/Unknown 오류(새 확인, 사유 260이면 이름 조회 실패)
    - `Connect()`를 기다리게 하지 않는다. 늦게 온 결과는 세대 번호로 버린다.
    - 100.64.0.0/10 IPv4에는 '없음'·'기기 없음'을 내지 않는다(Core 규칙).
  - `SessionViewModel`
    - 안내 문구(연결 중·오류)
    - [Tailscale 열기]: 앱이 있고 이 PC 쪽 문제일 때
    - [Tailscale 받기]: 없음. 오류 화면에서 주 버튼이다.
    - [외부 접속 준비]: 보조 버튼
    - 주 버튼은 하나, 버튼은 넷 이하다(없음 오류에는 [편집]이 없다).
    - 동작은 `SessionWorkspace`가 실행하고, 모달은 그 세션의 창 위에 뜬다.
  - `SessionView.xaml`: 안내 상자(`RV.Notice`)를 두었고, 버튼 한 줄에 [취소]가 들어갔다. 첫 포커스 순서는 DESIGN-SYSTEM §2.7과 같다.
- 토큰 6개를 더했다: `RV.Column.GuideNumber`, `RV.Guide.MarkerMargin`, `RV.Guide.LinkMargin`, `RV.Device.RowPadding`, `RV.Size.DeviceListMaxHeight`, `RV.Gap.Sides.XS`. 문자열은 Strings.resx(한국어)에 있다. 새 NuGet 패키지는 없다.
- 테스트: App 1053 → 1198
  - 새로 추가(메서드 수)
    - 캐시·설정: `TailscaleStatusCacheTests` 7, `RemoteAccessSettingsViewModelTests` 13
    - 기기 모달·편집기·빠른 연결: `TailscaleDevicesViewModelTests` 11, `TailscaleTextTests` 2, `ConnectionEditorTailscaleTests` 3, `QuickConnectTailscaleTests` 3
    - 상태 화면: `TailscaleSessionHintsTests` 11, `SessionViewModelTailscaleTests` 9, `SessionWorkspaceTailscaleTests` 4
    - 스위치: `TestTailscaleTests` 6
  - 다운로드 링크 세 곳, 열지 못할 때의 [주소 복사], 보안 수칙 네 문구와 공식 안내 링크를 단언한다. 로그에 기기 이름·주소·tailnet이 없는지도 단언한다.
  - 고침
    - 섹션 순서: `SettingsViewModelTests`와 설정 섹션 순서 테스트 두 개
    - `SystemLauncherTests` +2, `TestSwitchTests`(Tailscale 스위치), `ComponentsViewModelTests` +1
    - `SessionStatusButtonTests`: 새 버튼 순서, 안내가 오류 코드 위에 있는지
    - 생성자 인수
  - UiTests는 작성만 했고 컴파일만 확인했다.
    - `RemoteAccessTests` 3, `TailscaleDevicesTests` 3, `TailscaleHintTests` 2(실행 15회, 스냅샷 16장)
    - `TailscaleFixture`, `AppSession.Launch` 기본 스위치 둘(`missing`·`on`)
    - 오류 화면의 첫 포커스는 모달을 열었다 닫은 뒤 본다. 앱은 안내가 늦게 와도 포커스를 옮기지 않는다.
- 화면 확인
  - 공식 스냅샷은 돌리지 않았다.
  - 대신 저장소 밖 임시 프로젝트로 새 뷰를 창 없이 렌더링했다(RenderTargetBitmap, 라이트·다크). 리소스 키가 모두 풀리는지, 배치가 DESIGN-SYSTEM과 맞는지 봤다.
    - 설정 섹션
    - 기기 모달: 목록·꺼짐·없음
    - 상태 화면: 없음·꺼짐·오프라인·연결 중·600px
    - 편집기·빠른 연결의 레이블 줄
  - 고친 것: 번호·점을 2px 내렸고, 공식 안내 링크를 글 열에 맞췄다.
- verify
  - Fast 통과(Core 1175, Rdp 303, App 1198, Infrastructure 532), `dotnet format --verify-no-changes` 통과, Release 빌드 경고 0
  - UI 테스트(`-Mode Full`)와 스냅샷은 돌리지 않았다(사용자가 이 PC를 쓰는 중).
  - 사용자 앱·`%APPDATA%\RemoteView`·`%LOCALAPPDATA%\RemoteView`·`artifacts\publish`는 건드리지 않았다. 이 PC에 Tailscale을 설치하지 않았다.
- 미검증
  - UI 테스트 8개와 스냅샷 16장: 3단계(rv-tester) Full 실행 몫이다. 스냅샷은 DESIGN-SYSTEM §7 점검표로 본다.
  - 150% 배율과 좁은 패널에서 상태 화면 버튼 줄(오프스크린 렌더 600px만 봤다)
  - 실제 Tailscale(VP-S0·QA-50–54)
    - [Tailscale 열기]가 무엇을 여는지
    - 실제 `status --json`과 끊김 사유
    - 다운로드 페이지·공식 안내가 실제 브라우저에서 열리는지

### 2026-12-21 — M8 VPN 리뷰 반영: Minor 4·Nit 7 (rv-ui-dev)

- 범위: rv-reviewer의 M8 리뷰(승인 — Blocker 0·Major 0·Minor 4·Nit 10) 중 Minor 넷(m1–m4)과 Nit 일곱(n1–n7). n8(공유받은 기기 용어, S0-3 뒤)·n9(사유 520, S0-5 뒤)·n10(스냅샷 확인, 다음 Full 실행)은 미뤘다. App·Core를 고쳤고, 오케스트레이터 허용으로 Infrastructure 세 파일(n3·n4)과 그 테스트(n3–n5)를 고쳤다. Rdp·저장 형식·RDP·Google 원격 동작은 그대로다. 앱은 여전히 Tailscale 상태를 바꾸는 명령을 실행하지 않는다. 새 NuGet 패키지 없음. 커밋하지 않음
- 문서(코드보다 먼저)
  - plans/VPN.md: D8(m1·m2 메모), §3 표(새 테스트 이름), §5.1(`TailscaleHint.NowRunning`, `Diagnose(…, connectingHint)`), §5.3(n3·n4), §5.4.1(n1), §5.4.2(UI 컨텍스트·연결 중 원인), §5.5 3(m4), §5.5A, §5.7, 새 §5.8 '리뷰 반영'
  - PRD VP-01(창구 실패·MagicDNS 꺼짐), VP-02([Tailscale 기기]는 늘 보임), VP-03('이제 켜짐', 진단은 연결 시작 뒤)
  - DESIGN-SYSTEM §2.7(새 행 '이 PC의 Tailscale이 이제 켜짐'과 설명, 캐시 결과도 연결 시작 뒤), §3.2(설정 '외부 접속' n7·m3, 'Tailscale 기기' m4·m3·n6·글자 찾기, 편집기·빠른 연결의 [Tailscale 기기] 늘 보임)
  - ARCHITECTURE §5B(구성 요소 표, 감지하는 곳, '리뷰 반영'), §7(UI 스레드 컨텍스트를 쓰는 곳)
  - TESTING §3(단위·UI 테스트 설명, 스냅샷 `tailscale-devices-missing`), QA-51 1-2(새), QA-52 1·5·6
- 지적별
  - m1: `TailscaleSessionHints`가 작업 공간의 UI 컨텍스트를 받아 진단 전체(확인 요청 포함)를 다음 차례로 Post한다. 세대는 상태 변경 때 잡고, 차례가 왔을 때 지난 세대면 확인을 요청하지 않는다. `RdpSession`은 Connecting을 알린 뒤 `Connect()`를 부르므로 2초 안의 캐시 결과도 이제 `Connect()` 뒤에 세운다. 컨텍스트가 없으면(일부 테스트) 바로 한다
  - m2: 세션마다 이 시도의 연결 중 안내를 기억한다(새 Connecting·로그온·연결됨 등에서 잊음). Core `TailscaleDiagnosis.Diagnose`에 `connectingHint`를 더했다. 그것이 이 PC의 원인(없음·서비스·꺼짐·로그인·승인·연결 중)이고 지금 Running·상대 온라인이면 `PeerOnline`·`PeerNameNotResolved` 대신 새 `TailscaleHint.NowRunning`이다(주 버튼 [다시 연결], [편집]·[닫기]). 상대 없음·오프라인·만료와 이 PC가 아직 꺼짐이면 그대로다
  - m3: 설정 '외부 접속'과 'Tailscale 기기'가 창구의 예외(취소 제외)를 '상태를 읽지 못함'으로 보인다. 설정은 레지스트리가 '없음'이면 '없음'을 둔다. [Tailscale 열기]는 내지 않는다(앱이 있는지 모른다). 링이 멈추지 않거나 [다시 확인]이 전역 오류로 가던 일이 없다
  - m4(결정 (a)): RDP 편집기·빠른 연결의 [Tailscale 기기]는 늘 보인다. 둘 다 Tailscale을 감지하지 않는다(`ConnectionEditorViewModel.ShowsTailscalePicker` = RDP, `QuickConnectViewModel`의 `ShowsTailscalePicker`·`IComponentProbe` 삭제). 없으면 기기 모달의 '없음' 화면([다운로드 페이지]·[외부 접속 준비])이 다운로드 안내의 두 번째 자리다
  - n1: 캐시 나이를 `TimeProvider.GetTimestamp`/`GetElapsedTime`로 잰다. App.Tests `ManualTimeProvider`는 `Advance`만 단조 시계를 움직인다
  - n2: `TailscaleDeviceRow.ToString()` = 기기의 로그용 모양. 기기 목록은 `TextSearch.TextPath="Name"`으로 이름을 찾는다
  - n3: `WindowsRegistryReader.GetString`은 `RegistryValueOptions.DoNotExpandEnvironmentNames`로 읽는다. Tailscale `ImagePath`에 `%`가 있으면 버리고 `%ProgramFiles%\Tailscale`을 쓴다. App Paths·CRD 호스트 `ImagePath`도 펼치지 않는다(환경 변수가 든 값은 전체 경로 검사에서 걸러진다)
  - n4: `TailscaleInstallation.Locate(…, readVersion: false)` — `OpenApp`은 파일 버전을 읽지 않고 서비스 실행 파일도 찾지 않는다
  - n5: `WindowsProcessRunnerTests`의 긴 반복 1억 → 6천만 회. 이 PC에서 초당 약 200만 회를 재어(약 30초) 주석을 맞췄다
  - n6: 기기 모달 [다시 확인]이 고른 주소 종류와 같은 기기(MagicDNS 이름이나 Tailscale IP가 같은 기기)의 선택을 유지한다. 고른 적이 없으면 MagicDNS 켬·끔에 따른 기본값을 다시 정한다
  - n7: 설정의 Tailscale 행은 MagicDNS가 꺼져 있으면 "이 PC의 Tailscale 주소: {IP}"다
- 문자열: 1개 더함(`Session_TailscaleError_NowRunning` — "연결을 시작할 때는 이 PC의 Tailscale이 준비되지 않았습니다. 이제 켜져 있으니 [다시 연결]을 누르세요."). 토큰·AutomationId는 그대로다
- 테스트: Core 1175 → 1189, App 1198 → 1215, Infrastructure 532 → 538(Rdp 303 그대로)
  - Core `TailscaleDiagnosisTests.CauseOnThisPcWhileConnecting_RunningNow_SaysToReconnect`(6)·`OtherCausesWhileConnecting_ChangeNothing`(8)
  - App `TailscaleSessionHintsTests.Connecting_CachedAnswer_IsShownOnTheNextTurn_AfterConnect`·`Connecting_TurnAfterTheSessionMovedOn_AsksNothing`(m1 — 가짜 RDP에 실제 순서 옵션 `ConnectsAfterTheStateChange`, `QueuedSynchronizationContext`)·`Failure_AfterTheConnectingScreenBlamedThisPc_SaysItIsOnNow`·`ConnectingCause_IsForgottenOnceTheAttemptMovesOn`(m2), `SessionViewModelTailscaleTests.Hint_SelectsTextAndButtons`(+NowRunning)·`OtherScreens_ShowNoHint`, `RemoteAccessSettingsViewModelTests.GatewayFailure_ReadsAsUnreadable_NeverSpins`·`Running_MagicDnsOff_GivesThisPcsAddress`, `TailscaleDevicesViewModelTests.GatewayFailure_ShowsUnreadable_AndRecheckWorks`·`Recheck_KeepsTheChosenKindAndDevice`·`Recheck_DefaultKind_FollowsMagicDns_UntilTheUserChooses`·`IsSameDevice_SameNameOrAddress`(5)·`Row_ToString_HasNoNameOrAddress`, `TailscaleStatusCacheTests.Age_IsMeasuredOnTheMonotonicClock_NotTheWallClock`, `ConnectionEditorTailscaleTests.Picker_AlwaysForRdp_InstalledOrNot`, `QuickConnectTailscaleTests.Picker_WithoutTailscale_OpensTheInstallGuide`(앞의 두 '설치됐을 때만' 테스트를 대신함). 가짜 창구에 `Failure`(faulted task)를 더했다
  - Infrastructure `LocalTailscaleTests.FindsTheFolderFromTheServiceOrProgramFiles_NeverThePath`(+`%` 사례 4)·`OpenApp_ReadsNoFileVersion`, `ComponentProbeTests.WindowsRegistryReader_LeavesEnvironmentVariablesUnexpanded`(실제 레지스트리 읽기만 — `RpcSs`의 `ImagePath`)
  - m1 수정을 되돌리면 m1 테스트 2개가 실패함을 확인했다
  - UI(컴파일만, **실행하지 않음**): `RemoteAccessTests.Settings_NoTailscale_HomeEdition`(새 연결에 링크 있음 → 빠른 연결의 링크 → 기기 모달 '없음'·[다운로드 페이지]·[외부 접속 준비] → 스냅샷 `tailscale-devices-missing` → [외부 접속 준비]로 설정이 그 위에 열림), `SnapshotTests`의 두 '직접 입력' 맞춤 단언에 `PickTailscaleDevice`
- verify: 기본 모드 통과(빌드 + 단위 3,245: Core 1189, App 1215, Infrastructure 538, Rdp 303). `dotnet format --verify-no-changes` 통과, `dotnet build RemoteView.slnx -c Release` 통과(경고 0). 테스트가 띄운 `cmd.exe`가 남지 않았음을 확인했다
- 하지 않은 것: 사용자가 이 PC를 쓰는 중이라 UI 테스트(`-Mode Full`)와 스냅샷을 돌리지 않았다. 사용자 앱·데이터 폴더·`artifacts\publish`는 건드리지 않았다. Tailscale을 설치하지 않았다
- 미검증(다음 Full 때): 위 UI 테스트 두 곳, 스냅샷 `tailscale-devices-missing`(새)과 링크가 늘 보이게 된 `connection-editor-*`·`quick-connect-*`(레이블 줄 높이 — 링크 22px ≤ 레이블 줄 24px로 계산만 함), 상태 화면의 '이제 켜짐' 문구 줄바꿈(다른 안내와 길이가 비슷)
- 사용자 확인 필요: QA-51 1-2(연결 중에 Tailscale을 켠 시도의 오류 화면 — 실제 Tailscale 필요), QA-52 5·6(Tailscale이 없는 PC에서 [Tailscale 기기] → 기기 모달의 설치 안내)

### 2026-12-24 — '항상 앱 안' 2회차 재리뷰의 남은 Minor·Nit 반영 (rv-ui-dev)

- 범위: 위 '현재 상태'의 '2회차 리뷰의 남은 Minor·Nit' 전부. App만 고쳤다. Core·Infrastructure·Rdp, 저장 형식, RDP 동작은 그대로다. 새 NuGet 패키지·토큰·AutomationId 없음. 커밋하지 않음
- 문서(코드보다 먼저)
  - plans/GR.md: §9.6 m1·m3·m4·n8을 고쳤고, 새 §9.7에 이번 반영을 모았다. §3 표에 새 테스트를 더했다
  - PRD GR-03 수용 기준(새 창으로 연 장치), DESIGN-SYSTEM §2.6 '재리뷰 반영 (2026-12-24)'·§3.2(장치 링크 안내), ARCHITECTURE §5A·§6.2·§6.3
  - TESTING: QA-40 10(문구), QA-41 4a·6a·6b(6b는 새 단계)
- 지적별
  - N1(새 탭의 키보드 포커스): n8의 `_focusWhenSettled`를 '사용자가 기다리는 세션'(`SessionWorkspace._awaited`)으로 넓혔다. 장치 요청으로 연 새 탭이 여기에 든다. 이 세션의 `Ready`와 상태 화면은 가려진 탭의 포커스를 보지 않는다. 다른 앱에 갔다 와도 새 탭이 보인 채 포커스를 받는다
    - 뷰: `PaneView`는 가려진 페이지의 `GotFocus`를 클릭으로 보지 않는다. `SessionViewRegistry`는 화면에 보이는 세션을 먼저 답한다
    - 더 일반적인 규칙('가려진 세션의 포커스는 늘 무시')은 쓰지 않았다. 기다리는 세션은 늘 Google 원격이라 RDP와 일괄 연결의 규칙은 그대로다(테스트로 고정)
  - N2(분리 창에서 고른 장치): 새 탭은 요청한 페이지의 패널에 열린다(`LayoutService.AddSession(sessionId, paneId)`). 그 장치의 탭이 메인 창에 있으면 새 이벤트 `SessionWorkspace.ActivationRequested`로 메인 창이 앞으로 나오고 그 탭이 포커스를 받는다. 연결 목록에서 다시 열기와 일괄 연결은 메인 창을 끌어오지 않는다(그대로)
  - 비상용 브라우저 창: 장치 요청은 그 탭만 보여 준다(`Reveal(byUser: false)`)
  - CRD 페이지와 2초 차례: 열지 않는 CRD 페이지는 `_lastExternalOpen`을 갱신하지 않는다. 로그만 자기 시각으로 2초에 한 줄까지다
  - N3(브라우저 프로세스가 끝난 뒤의 [다시 연결]): 여는 연결에 장치 링크가 없으면 그 탭이 보여 주던 장치로 새 세션을 연다. 링크가 있으면 지금처럼 그 링크다
  - 저장 연결의 탭이 다른 장치를 보여 줄 때(결정): 요청한 장치를 빠른 세션으로 연다. 같은 링크의 저장 연결이 여럿이면 트리 순서로 첫 연결만 본다
  - N5(편집 모드 안내): `ConnectionEditorViewModel.DeviceUrlHint`가 새 연결이면 지금 문구를, 편집·연결 저장이면 "비워 두면 장치 목록이 열립니다."를 고른다
  - QA-40 10: "탭의 [다시 열기]" → "[세션 작업] → '다시 열기'"
- 문자열: 1개 더함(`Editor_DeviceUrlHintExisting`)
- 테스트: App 1215 → 1240(+25, Theory 사례 포함)
  - 새 파일 `SessionWorkspaceDeviceRequestTests`(17개 메서드, 사례 20)와 `FocusedSessionTests` 1. 종료 중·원본이 닫히는 중의 요청 무시, 같은 링크의 저장 연결 여럿도 여기에 있다
  - `SessionWorkspaceGoogleRemoteTests.Reconnect_InAppBrowserEnded_WithoutALinkOfItsOwn_KeepsTheTabsDevice`, `WebViewSessionTests.NewWindow_OtherCrdPage_TakesNoTurn_TheNextRequestStillOpens`, `LayoutServiceFloatingTests.AddSession_IntoAGivenPane_OpensThere_AndMakesItActive`, `ConnectionEditorGoogleRemoteTests.DeviceUrlHint_ExistingConnection_IsShort`
  - 바꾼 것: `DeviceUrlHint_ShowsTheAppsOwnWayToALink`(뷰 모델과 XAML 바인딩을 본다), 레이아웃 불변식 테스트(무작위 패널에 열기를 더함), `FakeGoogleRemoteSession.CloseResult`
  - 규칙을 하나씩 되돌리거나 넓힌 변형 22가지에서 해당 테스트가 실패함을 확인했다(소스는 모두 되돌림)
- verify: 기본 모드 통과(빌드 + 단위 3,270: Core 1189, App 1240, Infrastructure 538, Rdp 303). `dotnet format --verify-no-changes` 통과, `dotnet build RemoteView.slnx -c Release` 통과(경고 0). UiTests는 고치지 않았고 Debug·Release로 컴파일된다
- 하지 않은 것: 사용자가 이 PC를 쓰는 중이라 UI 테스트(`-Mode Full`)와 스냅샷을 돌리지 않았다. 사용자 앱·데이터 폴더·`artifacts\publish`는 건드리지 않았다. Google 페이지·실제 브라우저도 열지 않았다
- 미검증
  - 뷰 코드 두 곳은 단위 테스트가 없다: `PaneView`의 가려진 페이지 `GotFocus` 무시, `MainWindow`가 앞으로 나오기. 다음 Full의 `WebViewHostTests`(페이지 클릭 = 패널 활성)와 QA-41 6a·6b로 본다
  - 스냅샷 `connection-editor-google`(안내가 두 줄에서 한 줄로 줄어듦)의 라이트/다크
- 사용자 확인 필요(실제 Google 계정과 다른 PC의 CRD 호스트): QA-41 6a(새 탭에서 마우스 없이 PIN 입력, 다른 앱에 갔다 오기), 6b(분리 창에서 고른 장치), 4a(앱 안 브라우저가 끝난 뒤 같은 장치로 다시 연결)

### 2026-12-24 — UI 테스트 입력 보호 장치, M8 3단계 매핑, Full 검증 (rv-tester)

- 범위: 테스트와 문서만 고쳤다. src는 그대로다. 새 NuGet 패키지 없음. 커밋하지 않음. 사용자가 이 PC에서 배포본으로 원격 작업을 하는 중이라 입력 보호 장치를 먼저 만들고 UI 테스트를 돌렸다
- 입력 보호 장치(규칙은 TESTING §3 '입력 보호 장치')
  - 새 `tests/RemoteView.UiTests/GuardedInput.cs`·`GuardedInput.WindowsDesktop.cs`: 실제 키·마우스·화면 읽기는 여기 하나뿐이고, 테스트가 띄운 앱의 프로세스 id만 받는다. 새 `DropCatcher.cs`: 탭을 창 밖으로 끌 때 옆에 두는 테스트의 창. `AppSession`의 입력·캡처를 이것으로 바꾸고 UI 테스트를 모두 옮겼다
  - 없앤 것: 전경을 가져올 때 사용자 앱의 입력 큐에 붙던 `AttachThreadInput`, 사용자의 창 위에 탭을 놓던 끌기, 실패 때 주 모니터 전체를 찍던 캡처(이제 테스트 앱 창만)
  - 검사: `GuardedInputTests`(24, 가짜 데스크톱), App `UiTestSafetyTests`(35, 소스 검사). 둘 다 기본 모드에서 돈다. 규칙을 하나씩 빼거나 바꾼 변형 18가지에서 테스트가 실패함을 확인했다(저장소 밖 복사본)
  - Full 뒤에 고친 것 둘: ① 실패 메시지가, 테스트 앱이 끝나 전경을 돌려받은 다른 창이 스스로 만든 입력을 "누군가의 입력"이라고 했다 → 세지 않는다(`AppEnded`) ② UI Automation의 `Focus()`는 사람이 다른 앱에서 치는 중에도 앱을 앞으로 가져온다 → `AppSession.Focus`가 확인을 거친다
- 매핑
  - M8(plans/VPN.md §3): 기준 20개 모두 자동 테스트, 19개는 수동 QA도 있음, 빈칸 0. 틀린 이름 3개를 고쳤다. 메운 빈칸: App `RemoteAccessBoundaryTests`(14 — 시스템 설정·서비스를 바꾸지 않음, 프로그램은 정해진 곳에서만 시작, 기록된 패키지만, 상태 아이콘의 모양·색), 기기 모달·상태 안내 UI 테스트의 '로그에 기기 이름·주소·tailnet 없음'
  - M7(plans/GR.md §3, '항상 앱 안'과 §9.7로 바뀐 행): 없는 이름 0. '새 창으로 연 CRD 장치'를 행 하나로 나눠 기준 28개, 모두 자동, 26개는 수동 QA도 있음, 빈칸 0
  - 효력 없던 단언: `ImportExportTests`의 "가져오기를 취소하면 저장하지 않는다"가 로그에 나올 수 없는 문구를 보고 있었다(실제는 `Import of "MremoteNg" saved`). 이제 끝까지 가져오면 1줄, 취소하면 0줄을 단언한다
  - M8 리뷰 n10: 안내 없는 연결 중 화면의 버튼은 [취소] 하나이고 문구 아래 가운데(`WebViewHostTests`, 새 스냅샷 `session-google-connecting-light`), [Tailscale 기기] 링크가 있어도 호스트·포트 칸이 같은 줄(`SnapshotTests`). 새 스냅샷 `settings-remote-access-guide`(설정 '외부 접속'의 끝)
- verify
  - 기본 모드 통과(단위 3,343: Core 1189, App 1240 → 1289, Infrastructure 538, Rdp 303, UiTests 0 → 24)
  - `-Mode Full` 한 번(15:42:28–15:52:28): 단위(그때 3,333)·포맷 통과, UI 63개 중 62개 통과(Rdp 9/9, App 53/54). **`KeyboardFlowTests.ConnectionLifecycle_KeyboardOnly_Works`가 아래 src 결함 1로 실패했다. 그래서 온전히 통과한 Full 기록은 아직 없다**(결함을 고친 뒤 다시 돌려야 한다)
  - 처음 도는 클래스는 그 전에 `-Filter`로 돌려 테스트 쪽 기대 문구 두 곳을 고쳤다(로그의 열거형은 따옴표, 참·거짓은 소문자). Full 뒤에 도우미를 고치고는 `Focus`를 쓰는 네 클래스와 `KeyboardFlowTests`만 다시 돌렸다(16:05–16:08, 위 1개만 실패)
  - 사용자의 간섭으로 실패한 것은 없다. 남은 앱·WebView2·테스트 프로세스와 이번에 만든 임시 폴더 없음
- 스냅샷 검토(라이트·다크, DESIGN-SYSTEM §7): M7·M8 화면과 `connection-editor*`·`quick-connect*`를 열어 보았다. 버튼 줄은 모두 한 줄이고 잘린 문구가 없다. 앞 항목의 미검증이던 `connection-editor-google`의 안내는 한 줄이다. 지적은 아래 2–4
- src 결함(고치지 않음)
  1. **Major, 새 회귀 — 새 RDP 연결의 탭 순서**: Ctrl+N → 이름 → Tab이 호스트 칸이 아니라 [Tailscale 기기] 링크로 가고, 그 도구 설명이 호스트·포트 칸을 가린다. `Themes/Styles.xaml:256–262`의 `FormField` 틀이 `Accessory`를 입력 칸보다 먼저 두기 때문이다. 링크가 늘 보이게 된 M8 리뷰 반영(m4)부터 드러났다(`Views/Modals/ConnectionEditorView.xaml:120–136`). 같은 틀을 쓰는 곳은 여섯 군데다. M2 종료 기준(키보드만으로)의 테스트가 실패한다
  2. Minor — 폼 안내가 단어 중간에서 갈린다: `connection-editor-google-new`의 장치 링크 안내 "링크|까지". `Themes/Styles.xaml:243–246`(`RV.FormHint`)·`266–268`이 단어 단위 줄바꿈(`KeepAllText`, DESIGN-SYSTEM §3.1)을 쓰지 않는다
  3. Nit — 설정 '외부 접속'을 내리면 잘린 본문이 머리글 설명에 바로 붙는다(간격이 스크롤되는 첫 줄의 여백이다, `Views/Modals/RemoteAccessSettingsView.xaml:78–83`)
  4. Nit — 안내 둘째 줄에 한 단어만 남음(`session-google-external` "닫힙니다.", `session-tailscale-stopped` "누르세요."). RDP 연결 중 화면에서 [취소]가 나타날 때 문구가 28px 위로 움직인다(`Views/Sessions/SessionView.xaml:207–210`). 설정 '정보'의 제품 설명이 RDP만 말한다
- 미검증: 실제 Tailscale·두 집 PC(QA-50–54), 실제 Google 계정과 CRD 호스트(QA-40–44), 150% 배율(QA-17). `MainWindow`가 앞으로 나오는 뷰 코드(§9.7)는 QA-41 6b로만 본다. `RealServerTests`는 새 도우미로 옮기고 컴파일만 했다
- 결정 필요: 예전 방식의 실패 화면 12장(`artifacts/screenshots/failure-*.png`, 12-18–12-20)은 주 모니터 전체를 찍은 것이라 다른 앱의 내용이 들어 있을 수 있다. 열지 않았고 지우지도 않았다

### 2026-12-24 — UI 테스트가 찾은 결함 수정, 리뷰, 게시, GitHub 첫 푸시 (오케스트레이터)

- 고친 것(App. 문서 먼저: DESIGN-SYSTEM §2.3·§3.2·§3.3)
  - **폼의 Tab 순서**(위 항목의 결함 1): `RV.FormField` 틀에서 입력 칸을 레이블 줄의 링크보다 먼저 둔다. 이제 이름 → 호스트 → [Tailscale 기기] → 포트다. 링크가 있는 여섯 곳이 함께 고쳐졌다
  - 폼 안내·오류(`RV.FormHint`·`RV.FormError`)가 단어 단위로 줄을 바꾼다(`KeepAllText`)
  - 설정 '외부 접속'·'Google 원격': 머리와 본문 사이 간격의 절반을 스크롤 밖에 둔다. 전에는 내린 본문이 머리의 안내와 겹쳐 보였다
  - 세션 상태 화면: 버튼이 없을 때도 버튼 줄의 자리를 비워 둔다. 연결을 시작할 때 문구가 28 튀지 않는다
  - 설정 '정보'의 제품 설명에 Google 원격을 더했다
- 확인했고 고칠 것이 없던 것: 다른 RemoteView에서 끌어온 탭(위 항목의 의심). 저장소 밖 실험으로 확인했다. 보내는 쪽은 `DV_E_TYMED`로 실패하고, 받는 쪽의 `DataObject.GetData`는 어떤 실패든 null을 돌려준다. 그래서 예외 없이 거절된다
- 남긴 Nit: 안내 둘째 줄에 한 단어만 남는 두 화면(`session-google-external`, `session-tailscale-stopped`), 폼 틀의 검증 오류 문구를 화면에서 보는 UI 테스트 없음
- 테스트: App `FormFieldStyleTests`(3)를 더했다. `SessionStatusButtonTests`에 버튼 줄 자리, UI `KeyboardFlowTests`에 링크와 포트까지의 순서, UI `RemoteAccessTests`에 머리와 본문의 간격 단언을 더했다
- verify: `-Mode Full` 통과(16:29–16:38, 단위 3,346, 포맷, UI 63). 바뀐 화면의 스냅샷을 열어 보았다
- 리뷰(rv-reviewer): 이 항목과 '2회차 재리뷰의 남은 Minor·Nit 반영' 항목이 대상이다. 승인(Blocker·Major 0). Minor 3은 GR.md §9.7 끝에 적었다
- 게시: Release, framework-dependent. 보이지 않는 별도 데스크톱과 임시 데이터 폴더로 켜서 확인했다(창이 뜨기까지 1.1초, 종료 코드 0, 경고·오류 로그 0). 실제 서버 연결은 확인하지 않았다
- GitHub: 사용자가 만든 공개 저장소에 처음 올렸다. 저장소 전용 키로 푸시한다. 올리기 전에 문서에서 개발 PC의 상태를 뺐고, 새로 받은 폴더에서 빌드와 단위 테스트가 통과함을 확인했다. `.gitattributes`로 줄 끝을 LF로 고정했다
