# 계획: GR — Google 원격 데스크톱(Chrome 원격 데스크톱) 지원 (M7)

- 작성: 2026-12-19 (rv-architect)
- 근거: 사용자 결정(PROGRESS 2026-12-19 "Google 원격 데스크톱도 지원"), [PRD](../PRD.md) §3.7 GR-01–09, [ADR-0006](../adr/0006-google-remote-desktop.md), [ADR-0003](../adr/0003-lightweight-split-tab-layout.md)·[0005](../adr/0005-sidebar-and-modal-shell.md), [ARCHITECTURE](../ARCHITECTURE.md) §5A
- 선행 조건: M4(6b·테스트·리뷰)가 끝난 뒤 1단계를 시작한다. 스키마 v3는 M4의 v2 위에 올린다. 0단계(스파이크)는 저장소를 바꾸지 않으므로 M4와 함께 진행해도 된다. 코드를 고치는 에이전트는 포그라운드에서 순차로만 실행한다.
- 기존 계약: [plans/MVP.md](MVP.md) §4, [plans/LY-07.md](LY-07.md). 이 문서의 계약을 바꾸려면 이 문서를 먼저 고친다.
- 안전 규칙
  - **이 PC로는 연결하지 않는다.** 지금 쓰는 콘솔 세션이 끊길 수 있다. 스파이크와 QA는 다른 PC를 원격 장치로 쓴다.
  - 자동 테스트(단위·UI)는 실제 브라우저를 띄우지 않고 Google 페이지도 열지 않는다. UI 테스트는 Debug 전용 테스트 스위치(§5.6·§5.7)를 쓴다.
  - Google 암호·2단계 인증 코드·CRD PIN은 어디에도 남기지 않는다(문서·로그·스크린샷·테스트 데이터·커밋).
- 해석: 사용자 요청의 "드라이브 없으면 다운로드 링크 안내"는 "필요한 구성 요소(드라이버·프로그램)가 없으면 안내"로 본다(PRD §5 Q8에서 확인).

## 1. 범위

| 포함 | 제외 (사유) |
| --- | --- |
| GR-01 연결 종류(RDP \| Google 원격), Google 원격 연결의 저장·편집·목록 | 원격 지원(일회용 코드, `remotedesktop.google.com/support`) — PRD Q11, GR-09(P2) |
| GR-02 브라우저 창으로 열기(A) — §9(2026-12-21)부터 세션 작업의 '브라우저로 열기'(비상용)로만 | 앱 안 전체 화면·다중 모니터 — GR-09(P2) |
| GR-03 앱 안에서 열기(B, WebView2) — §9(2026-12-21)부터 모든 Google 원격 연결의 유일한 실행 방식 | Google 비공개 API(장치 목록 자동 가져오기 등) — ADR-0006 |
| GR-04 로그인 이어받기(장치 링크 잡기·붙여넣기·클립보드 제안) | CRD PIN 저장·자동 입력, 페이지 스크립트 주입·DOM 읽기 (D1·D10) |
| GR-05 빠른 연결의 CRD 링크와 장치 목록 | 이 PC에 CRD 호스트를 설치·설정하는 자동화(링크 안내만) |
| GR-06 필요한 구성 요소 점검·다운로드 링크 안내 | 브라우저 프로필 고르기(`--profile-directory`) — S0-5 결과에 따라 P2 |
| GR-07 설정 'Google 원격' | Google 원격 연결의 .rdp·mRemoteNG 가져오기/내보내기(해당 형식이 없다) |
| GR-08 비밀 정보·웹 보안 | 레이아웃·세션 복원(LY-06) — M6에서 Google 원격 세션도 함께 |
| 스키마 v3, 세션 추상화(`IRemoteSession`) | |

Rdp 프로젝트는 바꾸지 않는다. `IRdpSession`이 `IRemoteSession`을 상속해도 `RdpSession`은 그대로 컴파일된다(명시적 인터페이스 구현이 없음을 확인했다). 그래서 rv-rdp-dev 단계는 없다.

### 1.1 결정 (기본값 — 사용자 결정과 충돌 없음. 사용자에게 물을 것은 §7)

| # | 결정 |
| --- | --- |
| D1 | **공개 웹 클라이언트만 쓴다**(`https://remotedesktop.google.com/access`와 장치 세션 링크). 비공개 API 호출, 페이지 스크립트 주입, DOM 읽기, 사용자 에이전트 변경을 하지 않는다. 앱은 URL과 브라우저의 공개 이벤트(탐색·제목·권한·포커스)만 본다. |
| D2 | **연결 모델**: `ConnectionNode`에 `Protocol`(Rdp \| GoogleRemote)과 `GoogleRemote`(장치 링크·실행 방식)를 더한다(별도 노드 종류가 아님 — ADR-0006 대안). 종류는 만들 때만 고른다. 바꾸려면 새 연결을 만든다. Google 원격 노드는 카탈로그가 `host = ""`, `port = 3389`, `settings = {}`로 정규화하고, 폴더의 RDP 설정을 물려받지 않는다. |
| D3 | **스키마 v3**: 2 → 3 마이그레이션은 번호만 바꾼다. `protocol`이 없는 노드는 RDP다. M4 빌드(v2)는 v3 파일을 '새 버전'으로 보고 읽기 전용으로 연다(M4 D3와 같은 정책). `settings.json`은 버전을 올리지 않고 속성만 더한다(옛 빌드는 무시한다). |
| D4 | ~~**실행 방식 두 가지**를 연결마다 고른다. (A) 브라우저 창(기본) … 새 연결·빠른 연결의 기본값은 설정 'Google 원격'이다.~~ → **§9(2026-12-21 사용자 결정 '항상 앱 안')**: 모든 Google 원격 연결은 (B) 앱 안(WebView2, 앱 전용 사용자 데이터 폴더)에서 연다. 고르는 곳이 없다. (A) 브라우저 창(Edge·Chrome `--app=<링크>`, 평소 프로필)은 세션 작업의 '브라우저로 열기'로만, 이번 한 번만 연다(비상용). 저장된 `launch`와 설정의 기본값은 읽어도 쓰지 않는다. |
| D5 | **(A) 통합**(§9: 비상용 '브라우저로 열기'의 탭. 자리표시의 주 버튼은 [앱 안에서 다시 열기]): 세션 영역에 자리표시 탭('브라우저 창에서 열려 있습니다', [창으로 이동] [닫기])을 둔다. 실행 직전과 직후의 그 브라우저 최상위 창 목록을 비교해 10초 안에 새 창을 찾는다. 찾으면 [창으로 이동], 창이 닫히면 '브라우저 창이 닫혔습니다', 탭을 닫거나 앱을 끝내면 그 창도 닫는다(WM_CLOSE). 못 찾으면 추적하지 않는다(자리표시만, 어떤 창도 건드리지 않는다). 외부 창을 탭 안으로 끌어오지 않는다(SetParent 금지). |
| D6 | **(B) 통합**: RDP 세션과 같은 탭·분할·분리 창 모델을 쓴다. SessionView가 WebView2(WPF 컨트롤)를 한 번만 담고 옮기기만 한다(재생성 금지, 세션 보존). 분리 창 허용 여부는 S0-3 결과에 따른다. 앱 안 전체 화면은 범위 밖이다(GR-09). |
| D7 | **로그인 차단 감지**: (B)의 최상위 탐색이 Google 로그인 거부 페이지(경로는 S0-1에서 확정 — 2026-12-21 개인 계정 로그인에서는 나오지 않았다)로 가면 Error(`SignInBlocked`)로 바꾸고 호스트를 숨긴다. 상태 화면은 **[다시 연결]**(주 버튼, 앱 안에서 다시 연다), ~~[브라우저로 열기](보조, 이번만 (A)로 다시 연다)~~, [연결 편집](저장 연결)을 준다. **사용자 결정(2026-12-21)**: 앱 안 방식은 브라우저로 유도하지 않는다. 앱 안 오류의 주 동작은 앱 안에서 다시 시도하는 것이다(§5.7 '사용자 결정 반영'). → **§9.6(n4)**: 상태 화면의 [브라우저로 열기]는 없앴다. 바깥 창은 세션 작업의 '브라우저로 열기'로만 연다(CLAUDE.md 사용자 확정 사항). |
| D8 | **이어받기**: (B)는 장치 목록에서 고른 장치의 세션 링크를 `SourceChanged`로 잡아(`DeviceUrl`) 빠른 세션의 '연결 저장'에 채운다. (A)는 편집기·빠른 연결이 CRD 링크를 받고, 그 모달을 열 때 클립보드에 CRD 링크가 있으면 '클립보드의 링크 사용'을 제안한다(내용은 로그에 남기지 않는다). |
| D9 | **구성 요소 점검 모달(S)**(§9: 순서가 WebView2 런타임(필수, 맨 위) → Edge·Chrome(선택, 비상용) → CRD 호스트(선택)로 바뀌었다): Microsoft Edge, Google Chrome, WebView2 런타임((B)를 넣었을 때만), 이 PC의 Chrome 원격 데스크톱 호스트(선택). 레지스트리·파일만 읽는다(네트워크·설치 실행 없음). 없으면 공식 페이지 링크를 기본 브라우저로 연다(정해 둔 https 주소만). 진입: 설정 'Google 원격'의 [구성 요소 점검…], 세션 오류 화면의 [구성 요소 확인], 편집기 안내. |
| D10 | **비밀 정보**: 앱은 Google 암호·2단계 인증·CRD PIN을 받지도 저장하지도 않는다(Google·CRD 페이지에서만 입력). WebView2의 암호 자동 저장·자동 완성을 끈다. 로그에는 장치 id 끝 8자리와 페이지 분류만 남기고, URL 쿼리·조각(로그인 리디렉션의 일회용 코드)은 남기지 않는다. |
| D11 | **(B) 웹 보안**: 최상위 탐색은 https와 허용 호스트(`remotedesktop.google.com`, `accounts.google.com`, 그 밖의 `*.google.com`, S0-1에서 확인한 로그인 경유 호스트 — 2026-12-21 관찰로 `accounts.youtube.com`, §5.2 표)만. 그 밖은 취소하고 Error(`UnsupportedPage`: 상태 화면에 막은 호스트 이름 — 허용 호스트가 포트·사용자 이름 때문에 막혔으면 일반 문구(§9.6 n6), **[다시 연결]**(주) — 사용자 결정 2026-12-21. [브라우저로 열기]는 §9.6 n4로 없앴다). 단, 연결된 웹 클라이언트에서 **사용자가 누른**(리디렉트가 아닌) 링크가 밖으로 가면 취소하고 기본 브라우저로 연 뒤 세션을 유지한다(리뷰 반영 m1). 새 창 요청은 https이고 **사용자가 누른 것**만, **세션마다 2초에 1개까지** 기본 브라우저로 연다. 나머지는 버리고 개수만 로그에 남긴다(리뷰 반영 M3, `WebViewPolicy.ExternalOpen`). → **§9.6(m1, 2026-12-21)**: 새 창이 CRD 장치 링크면 기본 브라우저가 아니라 **앱 안 새 탭**으로 열고(같은 규칙: 사용자가 누른 것, 2초에 1개), 그 밖의 CRD 사이트 페이지는 열지 않는다(로그 한 줄). 기본 브라우저로 가는 것은 Google 원격과 관계없는 https 페이지뿐이다. 외부 앱 실행(`mailto:` 등 외부 스킴, iframe 포함)은 모두 거부한다(m7). 페이지 → 앱 통로(웹 메시지·호스트 개체)는 끈다(n8). 권한은 `https://remotedesktop.google.com`의 `ClipboardRead`만 허용하고 나머지는 거부. 인증서 오류 기본 동작(막음)은 바꾸지 않는다. 허용 목록(`*.google.com`)을 좁히는 일은 S0-1 기록 뒤 Core `GoogleRemoteLink`에서 한다(리뷰 반영 m1, 보류). |
| D12 | **세션 추상화**: Core에 공통 `IRemoteSession`을 두고 `IRdpSession`(기존 멤버 그대로)과 `IGoogleRemoteSession`이 상속한다. App의 `SessionViewModel`은 하나로 두고 종류별 화면·동작만 나눈다. `SessionWorkspace`는 `ResolvedConnection.Protocol`로 팩터리를 고른다. |
| D13 | **빠른 연결**: 입력이 CRD 장치 링크면 Google 원격으로 연다(~~설정의 기본 실행 방식~~ → §9: 앱 안). [Google 원격 장치 목록] 링크는 링크 없이 연다. 그 밖의 입력은 지금처럼 RDP다. |
| D14 | **가벼움**: (A)는 새 패키지가 없다. (B)를 넣을 때만 App에 `Microsoft.Web.WebView2`를 더한다(어셈블리 3개 약 0.66MB + x64 로더 0.16MB, BSD 3-Clause 형식 라이선스 — 이 PC 캐시의 1.0.2592.51 LICENSE.txt). WebView2 형식은 `RemoteView.App.GoogleRemote` 밖으로 내보내지 않는다(시작·RDP 경로에서 어셈블리를 읽지 않게). 새 프로젝트를 만들지 않는다. |
| D15 | **세션 작업·사이드바**: Google 원격 세션에는 Ctrl+Alt+Del 보내기·전체 화면·해상도가 없다(세션 작업에서 숨김, 사이드바 전체 화면은 흐림). Google 원격 전용 동작: (A)의 [창으로 이동]·[앱 안에서 다시 열기](§9), (B)의 [브라우저로 열기](세션 작업에만 — §9.6 n4). |
| D16 | **브라우저 고르기**: 설정 '자동'은 시스템 기본 https 처리기가 Edge·Chrome이면 그것, 아니면 Chrome → Edge 순이다. ~~Edge·Chrome을 직접 골랐는데 없으면 다른 것으로 바꾸지 않고 Error(`BrowserMissing`)와 [구성 요소 확인]을 보인다.~~ → §9: 브라우저를 고르는 설정이 없어졌다. 비상용 브라우저 창은 늘 '자동' 규칙이고, 둘 다 없으면 Error(`BrowserMissing`)와 [구성 요소 확인]이다. |

## 2. GR-S0 스파이크 (사용자 참여)

목적: (B)를 넣을지, (A)의 창 추적을 어떻게 할지, 장치 링크 형식을 확정한다. 결과는 `docs/spikes/GR-S0-results.md`(새 파일)에 적고, rv-architect가 이 계획 §1.1·§5, PRD GR-03, ADR-0006의 해당 줄을 고친다.

### 2.1 준비

- 도구는 rv-ui-dev가 **저장소 밖**(예: `%TEMP%\RemoteView.Spikes\gr-s0`)에 만든다. 솔루션·src·tests·`Directory.Packages.props`는 건드리지 않는다.
  - 임시 WPF 앱: 창 두 개, 창마다 패널 두 개를 흉내 낸 Grid, WebView2(WPF) 하나를 [숨기기]·[다른 패널로]·[다른 창으로]·[원래 창으로] 버튼으로 옮긴다. 이벤트 로그 창(탐색은 호스트·경로만, 권한 요청 종류·출처, 포커스, 키, 재생성 여부). 사용자 데이터 폴더는 스파이크 폴더 안에 두고 끝나면 지운다. 사용자 에이전트는 바꾸지 않는다.
  - PowerShell 스크립트: 브라우저 앱 모드 실행, 실행 전후 최상위 창 비교로 새 창 찾기, 앞으로 가져오기, WM_CLOSE, 닫힘 확인, `AssocQueryString(https)` 결과 출력.
- 사용자가 할 일
  1. 본인 Google 계정으로 Google 로그인 페이지에 직접 입력한다(개인 계정 하나, 회사 Workspace 계정이 있으면 그것도). 도구는 암호를 보지도 저장하지도 않는다.
  2. **이 PC가 아닌** 다른 PC 하나에 CRD 호스트가 설치·등록되어 있어야 하고, 그 PIN을 알아야 한다.
  3. 도구를 실행하며 아래 항목을 관찰해 알려 준다(약 30–45분).
  4. 평소 기본 브라우저가 Chrome인지 Edge인지 알려 준다(이 PC는 `UserChoiceLatest\ProgId`=ChromeHTML, `UserChoice`=MSEdgeHTM으로 두 값이 다르다).

### 2.2 항목

| # | 확인 | 방법 | 기록 | 통과 기준 |
| --- | --- | --- | --- | --- |
| S0-1 | WebView2 안 Google 로그인 | 스파이크 앱에서 `https://remotedesktop.google.com/access`를 열고 로그인한다 | 성공·차단, 차단 페이지의 호스트·경로, 로그인 중 최상위 탐색 호스트 목록(SSO 포함), 앱이 보는 사용자 에이전트와 Client Hints 브랜드 | 개인 계정으로 로그인해 장치 목록이 보인다 |
| S0-2 | 장치 세션 링크 형식 | 평소 브라우저에서 장치를 눌러 주소 창의 링크를 본다. 그 링크를 새 앱 모드 창(`--app=`)과 스파이크 WebView2에 바로 넣는다 | 경로(`/access/session/<id>`인지), id 모양·길이, 쿼리가 필요한지, 바로 열면 그 장치의 PIN 화면이 나오는지, 문서 제목에 장치 이름이 있는지 | 링크만으로 그 장치의 PIN 화면이 나온다 |
| S0-3 | WebView2를 옮겨도 세션 유지 | 원격에 메모장을 띄우고: ① 숨기기(Collapsed) 5분 ② 같은 창의 다른 패널로 ③ 다른 최상위 창으로 갔다가 원래 창으로 ④ 다른 창으로 옮긴 뒤 원래 창으로 돌리고 그 창 닫기 ⑤ (가능하면) 배율이 다른 모니터로 창 옮기기 | 단계마다 끊김·재연결 표시, 화면 갱신, 입력, 컨트롤·HWND 재생성, 선명도 | ①–④에서 끊김 없이 입력된다 |
| S0-4 | 키보드·클립보드·포커스 | 한글 입력(IME), Ctrl+C/V 양방향, 브라우저 단축키를 끈 상태의 Ctrl+W·Ctrl+Tab·F5·Ctrl+F, Win 키·Alt+Tab, Ctrl+Alt+←/→(`AcceleratorKeyPressed`), 원격 화면 클릭 때 부모 창의 `WM_PARENTNOTIFY`와 컨트롤 `GotFocus` | 키마다 원격·로컬, 클립보드 권한 요청(`PermissionRequested` 종류·출처), 포커스 이벤트 | 클립보드가 양방향이고 Ctrl+Alt+←/→를 잡을 수 있다 |
| S0-5 | 외부 브라우저 앱 모드 | `msedge --app=<링크>`·`chrome --app=<링크>`(평소 프로필)를 브라우저가 켜져 있을 때·꺼져 있을 때 각각 5번. 대조로 `--user-data-dir`(전용 프로필) | 실행한 프로세스가 바로 끝나는지(기존 프로세스로 넘김), 새 창을 찾는 데 걸린 시간·오인 횟수, 창 제목, 창이 앞으로 나오는지, `SetForegroundWindow`·WM_CLOSE(나가기 확인 창이 뜨는지), 닫힘 감지, `AssocQueryString(https)` 결과 | 평소 프로필에서 새 창을 10번 중 10번 맞게 찾는다 |
| S0-6 | 구성 요소 감지 | 레지스트리·파일 값이 아래 사전 확인과 같은지, WebView2 `GetAvailableBrowserVersionString()` | 값 | 사전 확인(2026-12-19, 이 PC): WebView2 런타임 159.0.4402.55(`HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}`의 `pv`), Edge 159.0.4402.55·Chrome 159.0.8154.108(`HKLM\…\App Paths\msedge.exe`·`chrome.exe`), CRD 호스트 서비스 `chromoting` |

### 2.3 분기 (결과에 따라 이 계획과 PRD를 고친다)

| 결과 | 결정 |
| --- | --- |
| **B-1**: S0-1·3·4 통과 | 3단계(WebView2)를 한다. GR-03은 P1, 이름은 '앱 안'. 기본 실행 방식은 그대로 (A)다(PRD Q9에서 사용자가 바꿀 수 있다) |
| **B-2**: S0-1 통과, S0-3·4 일부 실패 | 3단계를 '앱 안 (실험)'으로 한다. 실패한 동작을 막는다(예: ③ 실패 → 앱 안 세션은 분리 창으로 보낼 수 없음, ① 실패 → 숨은 탭에서 끊길 수 있다는 안내). 제약을 DESIGN-SYSTEM §2.6과 QA-41에 적는다 |
| **B-3**: S0-1 차단(개인 계정도) | 3단계를 하지 않는다(WebView2 패키지도 넣지 않는다). GR-03은 '보류'(P2)로 내리고 구성 요소 모달에서 WebView2 행을 뺀다. 사용자 요청의 '앱 안 웹 엔진' 방식이 Google 정책으로 막힌 것이므로 **사용자 확인 필요**(PRD Q13) |
| 회사 계정만 차단 | B-1·B-2로 진행하고 차단 안내에 "회사 계정은 브라우저 창으로 여세요"를 넣는다 |
| **A-1**: S0-5 통과 | D5 그대로(평소 프로필, 실행 전후 비교로 창 추적) |
| **A-2**: S0-5 창 찾기가 불안정 | 추적하지 않는다([창으로 이동] 없음, 탭을 닫아도 창은 그대로, 창이 닫혀도 탭은 '브라우저 창에서 열었습니다'로 남음). 창 추적이 확실한 전용 프로필 방식(처음 한 번 로그인)은 PRD Q10으로 사용자에게 묻는다 |
| **L-2**: S0-2 링크로 바로 열리지 않음 | 장치 링크를 저장하지 않고 장치 목록만 연다. GR-04의 링크 잡기·붙여넣기는 빠진다(GR-01의 장치 링크 필드도 숨김) |

사용자가 바로 참여할 수 없으면 1·2a·2b단계는 기본 가정(L-1, A-1)으로 진행하고 3단계는 S0 뒤로 미룬다. 링크 형식은 `GoogleRemoteLink` 한 곳에서만 고치면 된다.

> **변경 (2026-12-19 밤, 오케스트레이터)**: 3단계를 S0 전에 **'앱 안 (실험)'**(B-2 형태)으로 진행한다.
>
> 이유
>
> 1. 사용자가 '앱 안 웹 엔진' 방식을 명시적으로 요청했다.
> 2. 사전 시험(about:blank)에서 재부모화와 창 이동이 통과했다([spikes/GR-S0-results.md](../spikes/GR-S0-results.md)).
> 3. 앱 자체가 S0-1·S0-3·S0-4의 시험 도구가 되어, 사용자는 스파이크 도구 대신 실제 앱으로 한 번만 확인하면 된다.
>
> 기본 실행 방식은 그대로 (A)다. 켜고 끄는 곳은 `GoogleRemoteFeatures.IsInAppAvailable`·`IsInAppExperimental` 한 곳이다. S0 결과에 따라 확정한다.
>
> | 결과 | 조치 |
> | --- | --- |
> | B-1 | '(실험)' 표시를 뗀다 |
> | B-2 | 실험 표시와 함께 제약을 유지한다 |
> | B-3 | 플래그를 끄고 WebView2 패키지와 코드를 뺀다(사용자 확인 Q13) |
>
> **변경 (2026-12-21, 사용자 결정 '항상 앱 안' — §9)**: 분기는 아래처럼 정해졌다.
>
> - **S0-1(개인 계정 로그인)은 통과했다**([spikes/GR-S0-results.md](../spikes/GR-S0-results.md) §3.1). 앱 안 방식이 정식이고 유일한 방식이 됐다. 그래서 '(실험)' 표시를 뗐고, 켜고 끄던 `GoogleRemoteFeatures`는 없앴다(B-1의 처리). 기본 실행 방식이라는 말도 없어졌다 — 모든 연결이 앱 안이다.
> - **S0-3(옮겨도 유지)·S0-4(키보드·IME·클립보드)는 사용자 QA-41로 남는다.** 실패한 동작이 나오면 B-2처럼 그 동작만 막는다(예: 분리 창 이동). B-3(앱 안 방식 빼기)은 선택지에서 빠졌다(PRD Q13 답).
> - 회사(Workspace) 계정 로그인도 QA-41로 본다. 막히면 오류 화면의 [다시 연결]과, 비상용으로 세션 작업의 '브라우저로 열기'로 대응한다(§9.6 n4: 오류 화면의 [브라우저로 열기]는 없앴다).

## 3. 수용 기준 → 검증

4단계(rv-tester, 2026-12-20)에서 계획의 예정 이름을 **실제 테스트 이름**(`클래스.메서드`, 같은 클래스는 묶어서)으로 맞추고, PRD §3.7 수용 기준을 절 단위로 나눠 대응시켰다. 결과: 기준 26개 모두 자동 테스트가 있고, 그중 24개는 실제 Google 계정·다른 PC의 CRD 호스트·실제 브라우저로 보는 수동 QA(TESTING.md §5, QA-40–44)도 있다. 빈칸은 없다. GR-09(P2)는 M7 범위 밖이라 표에 넣지 않았다. 자동 테스트는 실제 브라우저를 띄우거나 Google 페이지를 열지 않는다(테스트 스위치, TESTING.md §3). GR-S0의 사용자 항목은 QA로 채운다: S0-1·S0-3·S0-4는 QA-41, S0-2·S0-5는 QA-40.

2026-12-21(§9 앱 안 단일화, rv-ui-dev): 지우거나 바꾼 테스트의 이름을 고치고, 기준 문구를 '항상 앱 안'에 맞췄다. GR-02에 [앱 안에서 다시 열기] 행을 더했다(기준 27개, 모두 자동 테스트가 있다). 이번 UI 테스트 변경은 실행하지 않았다(§9.5).

2026-12-21(§9.6 '항상 앱 안' 리뷰 반영, rv-ui-dev): 바꾼 이름(n7 — 저장값만 단언하던 빠른 연결 테스트, n1, n4)과 새 테스트(M1 탭 신원, m1 새 창의 장치, m3 링크 없는 저장 연결, n6, n8)를 아래 행에 맞췄다. 기준 수는 그대로다(27). UI 테스트 변경은 이번에도 실행하지 않았다.

2026-12-24(§9.7 재리뷰의 남은 Minor·Nit, rv-ui-dev): 페이지가 새 창으로 연 장치의 새 클래스 `SessionWorkspaceDeviceRequestTests`와 N3·2초 차례 테스트를 아래 행에 더했다. 기준 수는 그대로다(27). UI 테스트는 고치지 않았다.

2026-12-24(M8 3단계와 함께 대조, rv-tester): 위 세 번의 개정으로 바뀐 행의 이름을 테스트 소스와 대조했다. 없는 이름은 없었다. GR-08 행에 섞여 있던 '새 창으로 연 CRD 장치'의 테스트를 GR-03의 행 하나로 나눴다. 결과: 기준 28개 모두 자동 테스트가 있고, 26개는 수동 QA도 있다. 빈칸은 없다. 2026-12-21부터 실행하지 않았던 UI 테스트(`GoogleRemoteSessionTests`·`GoogleRemoteEditorTests`·`WebViewHostTests`)를 처음 돌려 모두 통과했고, 스냅샷을 라이트·다크로 검토했다. 테스트 쪽 한 곳을 고쳤다(로그의 참·거짓은 소문자 `true`).

| 기준 (PRD) | 자동 테스트 (실제 이름) | 수동 QA |
| --- | --- | --- |
| GR-01 새 연결에서 종류(RDP \| Google 원격)를 고르고, 만든 뒤에는 바꿀 수 없고 표시만 한다 | Core `ConnectionCatalogGoogleRemoteTests`: `Update_ProtocolChange_Throws`, `Update_GoogleRemote_KeepsProtocolAndNormalizes`. App `ConnectionEditorGoogleRemoteTests`: `New_GoogleRemote_ShowsOnlyTheBasicSection`, `Edit_ShowsTheProtocolReadOnly`, `SwitchingKinds_KeepsTheSharedFields_AndValidatesTheShownForm`, `SaveSession_GoogleRemote_PrefillsTheKindAndTheLink`, `SaveSession_Rdp_KeepsTheKind`. UI `GoogleRemoteEditorTests.ListEditorAndSettings_GoogleRemote`(읽기 전용 종류 줄, 새 연결의 종류 선택), 스냅샷 `connection-editor-google`·`connection-editor-google-new`·`connection-editor-new` | QA-40 1단계 |
| GR-01 Google 원격 연결 = 이름\*·장치 링크·폴더·설명(실행 방식은 없다 — §9, 저장하면 `inApp`). RDP 섹션은 없고 폴더의 RDP 설정을 물려받지 않는다 | Core `ConnectionCatalogGoogleRemoteTests`: `Add_GoogleRemote_NormalizesRdpFields`, `Add_GoogleRemote_HostPortAndRdpSettingsAreNotValidated`, `Add_Rdp_DropsGoogleRemoteSettings`, `Resolve_GoogleRemoteInAFolderWithRdpSettings_CarriesProtocolAndSettings`. `ConnectionValidatorTests`: `GoogleRemote_BlankName_IsRequired`, `GoogleRemote_HostPortAndRdpGroups_AreNotChecked`. App `ConnectionEditorGoogleRemoteTests`: `Save_GoogleRemote_BuildsTheNode`, `Form_HasNoWayToOpen`, `Save_StoredAsBrowser_IsSavedInApp`, `SessionWorkspaceGoogleRemoteTests.FolderRdpSettingsChange_DoesNotMarkGoogleRemoteSessions`. UI `GoogleRemoteEditorTests`(호스트·자격 증명·탐색·실행 방식 없음, 폼 전체가 스크롤 없이 들어감 — 구성 요소 안내가 있을 때도, 새 연결은 `"launch": "inApp"`) | QA-40 1단계 |
| GR-01 장치 링크는 `https://remotedesktop.google.com/access/session/<id>` 형식만 받고, 비우면 장치 목록을 연다 | Core `GoogleRemoteLinkTests`(24: `TryNormalize_DeviceLink_IsNormalized`, `TryNormalize_RejectsOtherSchemesHostsAndPaths`, `TryNormalize_FormatCharacters*`, `StartUrl_DeviceLinkOrDeviceList` …). `ConnectionValidatorTests`: `GoogleRemote_MissingSettingsOrBadLink_IsInvalid`, `GoogleRemote_NoLinkOrADeviceLink_IsValid`. `ConnectionCatalogGoogleRemoteTests`: `Add_GoogleRemoteWithoutLink_OpensTheDeviceList`, `Add_InvalidGoogleRemote_ThrowsAndChangesNothing`, `Add_LinkCopiedWithInvisibleCharactersAtTheEnds_IsStoredNormalized`. App `ConnectionEditorGoogleRemoteTests.BadLink_ShowsAnErrorUnderTheField`, `ExternalBrowserSessionTests.Connect_WithoutALink_OpensTheDeviceList`, `WebViewSessionTests.Connect_WithoutALink_OpensTheDeviceList` | QA-40 8단계 |
| GR-01 재시작 후에도 남고, 저장 스키마는 v3(이전 파일은 마이그레이션) | Infra `JsonConnectionStoreTests`: `Save_GoogleRemote_RoundTrips`, `Load_HandWrittenGoogleRemote_DefaultsLaunchAndAcceptsAnyCase`, `Load_SchemaV1_MigratesToV3`, `Load_SchemaV2_MigratesToV3`, `Load_SchemaV3_IsCurrent`, `Load_SchemaV4_IsUnsupported`, `Load_UnknownProtocol_IsInvalidFormat`. `ConnectionBackupStoreTests`: `Restore_V2Backup_IsMigratedToV3`, `TryInspect_GoogleRemoteBackup_CountsItAsAConnection`, `TryInspect_CorruptOrNewer_ReturnsNull`(새 스키마 = 4). Core `ConnectionCatalogGoogleRemoteTests`: `SaveAsync_WritesGoogleRemoteNodesAsStored`, `Load_RepairsProtocolFields`, `Load_ReportsTheConnectionsWhoseDeviceLinkWasDropped`. App `CatalogServiceTests.Load_DroppedDeviceLinks_AreLoggedByCountAndIdOnly`. UI `GoogleRemoteEditorTests`(`connections.json`에 새 링크) | — (로컬 자동으로 충분) |
| GR-01 목록·검색·최근·복제·이동·삭제·일괄 연결이 RDP와 같고, 행에 Google 원격 아이콘과 "Google 원격"(실행 방식 접미사 없음 — §9) | App `ConnectionListViewModelTests`: `GoogleRemoteRow_ShowsItsKindOnly`(행·검색·최근·복제), `GoogleRemoteRow_MovesAndIsDeletedLikeAnRdpRow`(이동·삭제, 4단계 추가), `Batch_OpensGoogleRemoteThroughTheWorkspace`(예전 '브라우저 창' 연결도 앱 안으로). Core `ConnectionCatalogGoogleRemoteTests`: `Search_GoogleRemote_MatchesNameAndDescriptionOnly`, `Duplicate_GoogleRemote_KeepsItsSettings`. App `ShellViewModelTests.RecentConnections_GoogleRemote_ShowTheKindAndOpenThroughTheWorkspace`. 스냅샷 `connection-list-google`·`empty-state-google` | QA-40 1·9단계 |
| GR-01 .rdp 내보내기에서 빠지고 결과에 그 수를 알린다 | App `ConnectionListViewModelTests.ExportRdp_SkipsGoogleRemote_AndSaysHowMany`. Core `RdpFileMapperTests.ToRdp_GoogleRemote_Throws`. UI `GoogleRemoteEditorTests`(Google 원격만 고르면 ⋯의 '.rdp 파일로 내보내기…' 흐림) | — (로컬 자동으로 충분) |
| GR-02 (비상용, §9) 앱 안 세션의 '브라우저로 열기'로만 Edge·Chrome 앱 모드 창으로 연다(평소 프로필, 검증한 링크만 인수로, 브라우저는 늘 자동 규칙) | App `ExternalBrowserSessionTests`(가짜 `IExternalWindows` + `ManualTimeProvider`): `Connect_StartsTheBrowserWithOnlyTheAppSwitchAndTheValidatedUrl`, `Connect_LinkThatDoesNotNormalize_OpensTheDeviceListOnly`, `StartFails_IsLaunchFailed`, `RdpConnection_IsRefused`, `Auto_UsesTheDefaultBrowserThenChromeThenEdge`, `Reconnect_PicksTheBrowserAgain`. Core `GoogleRemoteLinkTests`: `StartUrl_NormalizesAStoredLink`, `StartUrl_StoredTextThatIsNoDeviceLink_OpensTheDeviceList`. App `SessionWorkspaceGoogleRemoteTests`: `OpenInBrowser_ReplacesTheTabWithABrowserSessionThisTimeOnly`, `OpenInBrowser_BrowserWindowSession_DoesNothing`. `GoogleRemoteSessionFactoryTests.RdpConnection_IsRefusedByBothWays`, `GoogleRemoteLoggingTests`: `Factory_SaysWhichWayEachSessionOpens_BySessionIdOnly`, `Factory_BrowserWindow_NeverReadsTheStoredBrowserSetting`. `TestSwitchTests.GoogleRemoteSwitches_AreDebugOnly_StartNoProcess_AndAreLoggedAsWarnings`. UI `GoogleRemoteSessionTests`(빠른 연결 → 앱 안 → [세션 작업] '브라우저로 열기') | QA-40 1단계 (S0-2) |
| GR-02 세션 영역의 자리표시 탭('브라우저 창에서 열려 있습니다', [앱 안에서 다시 열기](주) [창으로 이동] [닫기]), 포커스를 빼앗지 않음 | App `SessionViewModelGoogleRemoteTests`: `External_ShowsThePlaceholderScreen`, `External_WindowNotFound_OffersReopenBesideClose`, `External_ReopenInApp_IsTheMainButtonOfEveryBrowserWindowScreen`, `InApp_NeverOffersReopenInApp`, `External_NeverAsksForTheFocus`, `ToolTip_ShowsKindDeviceStateAndTime`, `StateText_EveryState_IsNamed`. UI `GoogleRemoteSessionTests`: `BrowserWindow_Placeholder_ComesToTheFront_AndReopensInTheApp`, `WindowNotFound_OffersReopenInAppAndReopen`, 스냅샷 `session-google-external`·`quick-connect-google` | QA-40 1–2단계 |
| GR-02 [창으로 이동], 창이 닫히면 '브라우저 창이 닫혔습니다'와 [다시 열기], 탭 닫기·앱 종료 때 찾은 창만 닫기 | App `ExternalBrowserSessionTests`: `NewWindowFound_CanBringToFront`, `NoWindowWithinTenSeconds_StaysOpenWithoutTracking`, `SeveralNewWindows_AreNotTracked`, `WindowOfAnotherBrowser_IsNotItsWindow`, `TrackedWindowClosed_IsDisconnectedWindowClosed`, `BringToFront_WindowGone_IsWindowClosed`, `Close_ClosesOnlyTheTrackedWindow`, `Close_Untracked_TouchesNoWindow`, `Disconnect_ClosesTheTrackedWindowAndEnds`, `Reconnect_ClosesTheTrackedWindowAndOpensANewOne`, 겹친 찾기 6(`TwoSearchesOfOneBrowser_Overlapping_TrackNothing_AndCloseNothing` …), `Dispose_StopsTrackingAndClosesNothing`. `BrowserWindowSearchesTests`(8), `ExternalWindowsTests.AWindowNoSessionTracks_IsNeverAlive`. `SessionWorkspaceGoogleRemoteTests`: `OpenAgain_RevealsTheTabAndBringsTheWindowToFront`, `BatchTurn_OfAnOpenConnection_ShowsTheTabWithoutBringingTheWindowToFront`, `CloseAll_ClosesGoogleRemoteSessions`, `RunAsync_BringToFront_BringsTheBrowserWindowToTheFront`. `SessionViewModelGoogleRemoteTests`: `WindowClosed_OffersReopenInAppFirst`, `BringToFrontCommand_BringsTheTrackedWindowToTheFront`. UI `GoogleRemoteSessionTests`(가짜 창: [창으로 이동]·[앱 안에서 다시 열기]의 로그 1줄, 못 찾은 창은 0줄) | QA-40 2–5·9단계 (S0-5) |
| GR-02 (§9) [앱 안에서 다시 열기]: 찾은 창만 닫고(탭 닫기와 같은 규칙) 같은 탭 자리를 그 탭의 장치와 지금 신원(연결 id·이름 — §9.6 M1)으로 앱 안 세션으로 바꾼다. 세션 작업에서도 고른다. 새 설정으로 다시 열면 앱 안이다(§9.6 n1) | App `SessionWorkspaceGoogleRemoteTests`: `ReopenInApp_ReplacesTheBrowserWindowSessionWithAnInAppOne`, `ReopenInApp_SavedSettingsChanged_KeepsTheTabsDevice_AndReconnectOpensTheSavedOne`, `ReopenInApp_InAppOrRdpSession_DoesNothing`, `ReopenInApp_ClosesOnlyTheTrackedWindow`(실제 `ExternalBrowserSession`), `Reconnect_BrowserWindowWithNewSettings_OpensInTheApp`, `EditSave_BrowserWindowInError_ReconnectsInTheApp`, (§9.6 M1) `SavedQuickSession_BrowserWindowAndBack_KeepsItsConnectionAndTitle`, `RenamedConnection_BrowserWindowAndBack_KeepsTheNewName`, `DeletedConnection_BrowserWindowAndBack_StaysAQuickSession`, (m3) `LinklessSavedConnection_BrowserWindowAndBack_ReconnectsToTheTabsDevice`, (n8) `ReplacedTab_ItsNewScreensFirstButton_GetsTheFocus_OnceItSettles`. `SessionViewModelGoogleRemoteTests.External_ReopenInApp_IsTheMainButtonOfEveryBrowserWindowScreen`, `SessionActionsGoogleRemoteTests.BrowserWindow_OffersReopenInApp`, `SessionStatusButtonTests.ReopenInApp_IsTheAccentAndComesFirst_BringToFrontAndComponentsFollowTheViewModel`, `GoogleRemoteLoggingTests.Logs_HaveNoFullDeviceIdQueryOrClipboardText`("reopening in the app"). UI `GoogleRemoteSessionTests`: `BrowserWindow_Placeholder_ComesToTheFront_AndReopensInTheApp`(창 닫힘 로그 1, 브라우저 준비 2), `MissingBrowser_ErrorScreen_OpensTheComponents_AndReopensInTheApp` | QA-40 3·4단계, QA-42 3단계 |
| GR-02 브라우저(Edge·Chrome 모두)가 없으면 오류 화면에 [앱 안에서 다시 열기](주)·[구성 요소 확인]·[다시 열기](D16 — 직접 고르는 브라우저는 §9로 없어졌다) | App `ExternalBrowserSessionTests.Auto_NeitherBrowser_IsBrowserMissingWithoutAName`. `SessionViewModelGoogleRemoteTests`: `Problem_SelectsTitleDetailAndButtons`(문제 값마다), `BrowserMissing_HasOneTitle_AndReopenInAppIsTheMainButton`, `BrowserMissing_Reopen_TriesAgain`. UI `GoogleRemoteSessionTests.MissingBrowser_ErrorScreen_OpensTheComponents_AndReopensInTheApp`(브라우저 시작 0번), 스냅샷 `session-google-error` | QA-42 3단계 |
| GR-03 모든 Google 원격 연결을 앱 안(WebView2) 세션으로 탭 안에 열고(저장된 실행 방식과 관계없이 — §9), 탭 전환·분할·패널 이동·분리 창·모달 동안 유지(재생성 없음) | App `GoogleRemoteSessionFactoryTests.Create_IsAlwaysInTheApp_WhateverWasStored`, `SessionWorkspaceGoogleRemoteTests`: `Open_GoogleRemote_UsesTheGoogleFactory_InTheApp`, `SavedAsBrowser_OpensInTheApp`, `StoredLaunchChange_DoesNotMarkTheSession`. `WebViewSessionTests`(47: `SignInPage_IsLoggingOn_ThenTheWebClientIsConnected`, `Reconnect_OpensTheSavedLink_ThenTheCapturedOne_ThenTheDeviceList`, `Disconnect_*`, `Close_*`, `ControlShutDown_IsWebViewFailed_AndNeedsANewSession` …), `SessionWorkspaceGoogleRemoteTests`: `Ready_OnlyForInAppSessions`, `Reconnect_InAppSessionThatNeedsANewSession_StartsANewOneInItsPlace`, `Reconnect_InAppBrowserEnded_WithoutALinkOfItsOwn_KeepsTheTabsDevice`(§9.7 N3), `HasInAppSessions_FollowsTheInAppSessions`. `SessionViewModelGoogleRemoteTests.InApp_SignInAndConnected_ShowTheRemoteScreenAndAreReady`. UI `WebViewHostTests.InAppSession_IsMadeOnce_MovesWithoutBeingRecreated_AndIsOpaque`(about:blank, '브라우저 창'으로 심은 연결: 탭·좌우·2×2·세션 작업 모달·패널 이동·분리·합치기 동안 컨트롤 생성 1·파괴 0), 스냅샷 `session-google-inapp-floating` | QA-41 0·5단계 (S0-3) |
| GR-03 키보드·포커스: Ctrl+Alt+←/→로 포커스를 빼고, 웹 화면을 누르면 그 패널이 활성 | App `WebViewPolicyTests.FocusReleaseKey_IsCtrlAltLeftOrRight`, `WebViewSessionTests`: `FocusReleaseKey_IsHandled_AndReleasedAfterTheKeyCallback`, `Focus_FollowsThePage_AndTheSessionGivesItOnceTheBrowserRuns`. (§9.7 N1) `SessionWorkspaceDeviceRequestTests`: `NewTab_GetsTheKeyboard_ThoughThePageItCoversStillCountsAsFocused`, `NewTab_ASessionOnScreenHasTheKeyboard_KeepsIt`, `NewTab_ReadyWhileAnotherAppIsInFront_StaysShown_AndGetsTheKeyboardOnReturn`, `NewTab_StillOpeningWhenTheUserIsBack_StaysShown_AndGetsTheKeyboardOnceItsPageComes`, `NewTab_CannotOpen_ItsFirstButtonGetsTheKeyboard`, `NewTab_TheUserPlacedTheFocusMeanwhile_IsNotOverruled`, `BatchConnect_AHiddenTabWithTheFocus_StillKeepsIt`(RDP 규칙 그대로), `FocusedSessionTests.Focused_IsTheOneOnScreen_ThenAHiddenOne_ThenNone`. UI `WebViewHostTests.InAppSession_IsMadeOnce_MovesWithoutBeingRecreated_AndIsOpaque`(실제 마우스로 다른 패널 → 웹 페이지 클릭 = 활성, 실제 Ctrl+Alt+← → 사이드바 첫 버튼) | QA-41 3–4단계 (S0-4), 6a·6b단계 |
| GR-03 새 창으로 연 CRD 장치(장치 목록에서 Ctrl+클릭 등)는 요청한 페이지가 있는 창·패널의 앱 안 새 탭이고, 화면이 나오면 바로 입력할 수 있다. 그 장치를 보여 주는 탭이 있으면 그 탭(다른 창이면 그 창이 앞으로), 저장 연결이 있으면 그 연결, 그 연결의 탭이 다른 장치를 보여 주는 중이면 빠른 세션(§9.6 m1, §9.7) | App `SessionWorkspaceGoogleRemoteTests`: `PageAsksForADeviceInANewWindow_OpensItInTheApp`, `PageAsksForADeviceInANewWindow_ReusesTheTabThatShowsIt_OrItsSavedConnection`. `SessionWorkspaceDeviceRequestTests`: `RequestInADetachedWindow_OpensInThatWindow_AndGetsTheKeyboardThere`, `RequestInASplitWindow_OpensInThePagesPane`, `RequestInADetachedWindow_TheTabIsInTheMainWindow_ThatWindowComesToTheFront_WithTheKeyboardInTheTab`, `OnlyTheWindowThatShowsTheDevice_ComesToTheFront`, `DeviceInTheEmergencyBrowserWindow_ShowsItsTab_NotTheOutsideWindow`, `SavedConnectionsTabShowsAnotherDevice_TheDeviceOpensAsAQuickSession`, `SavedConnectionsOwnDeviceList_ItsDeviceOpensInANewTab`, `SeveralSavedConnectionsOfTheDevice_TheFirstInTreeOrderOpens`, `ThePagesTabIsClosing_NothingOpens`, `TheAppExits_NothingOpens`. `LayoutServiceFloatingTests.AddSession_IntoAGivenPane_OpensThere_AndMakesItActive`. 새 탭의 키보드는 위 행의 `NewTab_*`. `WebViewSessionTests.NewWindow_CrdDevice_AsksForAnInAppTab_NeverTheDefaultBrowser` | QA-41 6a·6b단계 (뷰 코드 두 곳 — `PaneView`가 가려진 페이지의 `GotFocus`를 무시함, 메인 창이 앞으로 나옴 — 은 실제 새 창 요청이 있어야 해서 여기서만 본다) |
| GR-03 앱 전용 사용자 데이터 폴더 | Infra `AppPathsTests`: `WebViewDataDirectory_Default_IsInLocalAppData`, `WebViewDataDirectory_EnvironmentOverride_IsInTheDataFolder`, `WebViewDataDirectory_Portable_IsInTheDataFolder`, `EnsureDirectories_DoesNotCreateTheWebViewFolder`. App `WebViewEnvironmentProviderTests.Paths_FollowTheDataFolder` | QA-44 3단계 |
| GR-03 Google이 로그인을 막으면 알아채고 오류 화면에 사유와 **[다시 연결]**(주, 앱 안에서 다시) — 사용자 결정 2026-12-21. 오류 화면에는 [브라우저로 열기]가 없고 문구도 브라우저를 말하지 않는다(§9.6 n4 — 바깥 창은 세션 작업에서만) | Core `GoogleRemoteLinkTests.Classify_KnownPages`(S0-1 경로, 잠정). App `WebViewSessionTests.SignInRejectedPage_IsSignInBlocked`, `SessionWorkspaceGoogleRemoteTests`: `OpenInBrowser_ReplacesTheTabWithABrowserSessionThisTimeOnly`(세션 작업 경로), `OpenInBrowser_KeepsTheDeviceTheSessionShows`, `OpenInBrowser_BrowserWindowSession_DoesNothing`. `SessionViewModelGoogleRemoteTests`: `Problem_SelectsTitleDetailAndButtons`, `SavedConnection_EditOnlyForARefusedSignIn`, `InAppProblems_HaveTheirSecondaryText`(제목·보조 문구에 '브라우저' 없음), `InAppProblem_Reconnect_OpensAgainInTheApp`. `SessionStatusButtonTests`: `StatusScreen_HasNoOpenInBrowser_AndReconnectFollowsTheViewModel`, `FirstFocus_FollowsTheButtonOrder_WithoutEditOrClose`(n8). UI `WebViewHostTests.SignInBlocked_HidesTheHost_AndTheSignInIsClearedOnceTheSessionIsGone`, 스냅샷 `session-google-signin-blocked` | QA-41 1–2단계 (S0-1) |
| GR-03 웹 화면 위에 WPF 요소를 겹치지 않고, 원격 화면이 비쳐 보이지 않는다 | UI `WebViewHostTests`: `InAppSession_IsMadeOnce_MovesWithoutBeingRecreated_AndIsOpaque`(호스트 영역이 한 색이고 앱의 층이 비치지 않음, 분리 창의 호스트도), `SignInBlocked_HidesTheHost_AndTheSignInIsClearedOnceTheSessionIsGone`(상태 화면이면 웹 호스트를 숨김), `RuntimeMissing_ShowsItsErrorScreen_AndTheComponents` | QA-41 5단계 (QA-28 기준) |
| GR-04 (B) 장치 목록에서 고른 장치의 링크를 잡아(정규화) 빠른 세션의 '연결 저장'에 채운다 | App `WebViewSessionTests.DeviceChosen_CapturesTheNormalizedDeviceUrl`, `SessionWorkspaceGoogleRemoteTests.SaveConnection_PrefillsTheDeviceTheSessionShows`, `ConnectionEditorGoogleRemoteTests`: `SaveSession_GoogleRemote_PrefillsTheKindAndTheLink`, `SessionSave_OpensTheGoogleRemoteEditor_AndTheSessionBelongsToTheNewConnection`. `SessionViewModelGoogleRemoteTests.DeviceList_IsNamedSo_AndAnInAppSessionFollowsTheDeviceItShows` | QA-41 6단계 |
| GR-04 (A) 편집기·빠른 연결의 클립보드 제안: 링크 형식일 때만 쓰고 로그에 남기지 않는다 | App `ConnectionEditorGoogleRemoteTests`: `ClipboardLink_IsOfferedOnlyWhenItIsACrdLink`, `ClipboardLink_SameAsTheConnection_IsNotOffered`, `ClipboardLink_IsOfferedOnceTheLaterReadIsDone`. `QuickConnectViewModelTests`: `ClipboardLink_IsOffered`, `ClipboardText_ThatIsNoDeviceLink_IsNotOffered`, `ClipboardLink_IsOfferedOnceTheLaterReadIsDone`. `ClipboardTextTests`(5: 이 프로세스 소유면 읽지 않음, Background 순서 …), `GoogleRemoteLoggingTests.Logs_HaveNoFullDeviceIdQueryOrClipboardText`, `TestSwitchTests.ClipboardSwitch_IsDebugOnly_LeavesTheSystemClipboardAlone_AndIsLoggedAsAWarning`. UI `GoogleRemoteEditorTests`(편집기·빠른 연결의 제안 → 칸에 링크, 포커스가 칸으로) | QA-43 1–4단계 |
| GR-05 빠른 연결: CRD 링크와 [Google 원격 장치 목록]은 Google 원격(앱 안 — §9), 호스트 주소는 RDP, 그 밖의 https는 입력 아래 오류 | App `QuickConnectViewModelTests`(모달이 작업 공간에 넘기는 연결 — 저장값만 본다, §9.6 n7): `CreateConnection_CrdLink_IsAGoogleRemoteQuickConnection`, `Connect_CrdLink_HandsTheWorkspaceAGoogleRemoteConnection`, `DeviceList_HandsTheWorkspaceTheDeviceList_AndCloses`, `HostAddress_StaysRdp`, `HostAddresses_AreNoDeviceLinksWithoutScheme`, `OtherHttpsLink_IsInvalid`, `DeviceLinkWithoutScheme_SaysToPasteTheWholeLink`, `Hint_FollowsTheKindOfAddress`. 앱 안에서 열린다는 것은 작업 공간이 정한다: `SessionWorkspaceGoogleRemoteTests.QuickConnect_DeviceLinkAndDeviceList_OpenInTheApp`. UI `GoogleRemoteEditorTests.QuickConnect_DeviceListAndClipboardLink_OpenInTheApp`(브라우저 시작 0), `GoogleRemoteSessionTests`(빠른 연결에 장치 링크 → 앱 안) | QA-41 6단계, QA-40 6단계, QA-43 5단계 |
| GR-06 구성 요소(WebView2 런타임 = 필수·맨 위, Edge·Chrome = 선택(비상용), CRD 호스트 = 선택 — §9)의 설치 여부·버전과 공식 https 페이지 링크, 앱은 설치하지 않는다 | Infra `ComponentProbeTests`(23, 가짜 레지스트리·파일: `WebView2_ReadsPvFromMachineThenUser`, `WebView2_EmptyOrZeroVersion_IsMissing`, `Browser_AppPathsThenKnownFolders`, `CrdHost_ServiceKey`, `DefaultBrowser_FromTheHttpsAssociation` …). Core `ComponentLinksTests`: `DownloadPages_AreOfficialHttpsPages`, `DownloadPages_CoverEveryComponent`. App `ComponentsViewModelTests`: `Rows_WebView2First_BrowsersAndHostOptional`, `RuntimeMissing_IsTheNeededRow_AndTheFooterSaysSo`, `NeitherBrowser_BothAreOptional_WhateverTheOldSettingSaid`, `InstalledWithoutAVersion_SaysInstalled`, `OpenDownload_OpensTheOfficialPageOnly`, `OpenDownload_Fails_ShowsTheAddressToCopy`. `SystemLauncherTests.OpenUrl_OnlyHttps`. UI `GoogleRemoteSessionTests.MissingBrowser_ErrorScreen_OpensTheComponents_AndReopensInTheApp`(행 순서, 푸터 "앱 안에서 열 수 있습니다"), `GoogleRemoteEditorTests`(WebView2 행이 Edge 위, "앱 안에서 열 수 없습니다"), 스냅샷 `components-modal`·`components-modal-webview2` | QA-42 1–2단계 |
| GR-06 설정 'Google 원격'·세션 오류 화면·편집기 안내에서 열고, [다시 확인]으로 다시 검사 | App `SettingsGoogleRemoteTests.CheckComponents_OpensTheComponentsModal`, `SessionViewModelGoogleRemoteTests.ShowComponentsCommand_OpensTheComponentsModal`, `SessionWorkspaceGoogleRemoteTests.ShowComponents_OpensTheComponentsModalOverTheSessionsWindow`, `ConnectionEditorGoogleRemoteTests.MissingComponentNotice_IsTheWebView2Runtime_AndFollowsTheComponentsModal`, `ComponentsViewModelTests`: `Recheck_ProbesAgain`, `Footer_IsCloseWithRecheckThatKeepsTheModalOpen`. UI `GoogleRemoteSessionTests.MissingBrowser_ErrorScreen_OpensTheComponents_AndReopensInTheApp`([다시 확인]은 모달을 닫지 않음), `GoogleRemoteEditorTests`(설정의 [구성 요소 점검…]), `WebViewHostTests.RuntimeMissing_ShowsItsErrorScreen_AndTheComponents` | QA-42 3–5단계 |
| GR-07 (§9) 설정 'Google 원격'은 [구성 요소 점검…]과 앱 안 로그인만: 기본 실행 방식·브라우저 선택이 없고, 예전 빌드가 저장한 값은 보이지도 바뀌지도 않는다(호환을 위해 파일에는 그대로) | Infra `JsonAppSettingsStoreTests`: `GoogleRemoteDefaults_RoundTrip`, `Load_FileFromAnOlderBuild_UsesTheGoogleRemoteDefaults`(저장 호환). App `SettingsGoogleRemoteTests`: `Section_IsBetweenBackupsAndShortcuts`, `Section_HasNoWayToOpenNorBrowser`(VM 멤버·XAML AutomationId 없음), `StoredWayAndBrowser_AreNeitherShownNorChanged`. `AppSettingsServiceTests`: `Service_HasNoGoogleRemoteSetters`, `Changes_KeepTheGoogleRemoteSettings`. `GoogleRemoteLoggingTests.Factory_BrowserWindow_NeverReadsTheStoredBrowserSetting`. UI `GoogleRemoteEditorTests`(설정에 `Launch.*`·`Browser.*` 없음), 스냅샷 `settings-google` | QA-42 1단계, QA-41 0단계 |
| GR-07 앱 안 로그인 정보 지우기(앱 안 세션이 열려 있으면 흐림) | App `SettingsGoogleRemoteTests`: `ClearSignIn_WhileNoInAppSessionIsOpen`, `ClearSignIn_DisabledWhileAnInAppSessionIsOpen`, `ClearSignIn_AsksThenClears_AndTheFooterSaysSo`, `ClearSignIn_NotConfirmedOrStillInUse`, `ClosedSettings_StopFollowingTheSessions`. `WebViewEnvironmentProviderTests`: `ClearAsync_NoInAppSession_DeletesTheFolder`, `ClearAsync_WhileAnInAppControlExists_DeletesNothing`, `ClearAsync_WhileTheBrowserStillHoldsTheFolder_DeletesItAtTheNextStart`, `ClearAsync_AFileInUse_DeletesItAtTheNextStart`, `StartPendingClear_WithoutAMarker_TouchesNothing`, (재리뷰 2회차 m5) `AnotherAppsProfileWhereTheDataFolderPoints_IsNeverMarkedNorDeleted`, `TheAppMarks_OnlyAFolderItMade_OrAnEmptyOne`. UI `WebViewHostTests.SignInBlocked_HidesTheHost_AndTheSignInIsClearedOnceTheSessionIsGone`, (재리뷰 2회차 m3) `WebViewHostTests.ClosedWhileItsBrowserStarts_LeavesNoBrowser_AndTheSignInCanBeCleared`, 스냅샷 `settings-google-signin-busy`·`settings-google-signin` | QA-41 7단계, QA-44 3단계 |
| GR-08 앱은 Google 암호·2단계 인증·PIN을 받거나 저장하지 않고, (B)는 암호 저장·자동 완성·브라우저 단축키·DevTools를 끈다 | App `WebViewSessionTests.Settings_TurnOffPasswordAutosaveAutofillAcceleratorsAndDevTools`, `WebViewPolicyTests.Options_TurnEverythingOff_ButDevToolsWhenAsked`, `InAppTestSwitchTests`: `InAppSwitches_AreDebugOnly_AndLoggedAsWarnings`, `GoogleStart_NeverOpensGoogle`. `ConnectionEditorGoogleRemoteTests.New_GoogleRemote_ShowsOnlyTheBasicSection`(자격 증명 영역 없음). UI `GoogleRemoteEditorTests`(Google 원격 폼에 암호 칸 없음, "Google 암호와 PIN은 …" 안내) | QA-41 1·3단계, QA-44 1단계 |
| GR-08 최상위 탐색은 허용 목록으로 제한(밖은 취소 — 상태 화면에 그 호스트만, 허용 호스트가 포트·사용자 이름 때문에 막혔으면 일반 문구 — §9.6 n6), 권한은 CRD의 클립보드 읽기만, 새 창은 CRD 장치면 앱 안 새 탭(요청한 페이지의 창·패널 — §9.7 N2)·그 밖의 CRD 페이지는 열지 않음·나머지 https는 기본 브라우저(§9.6 m1) | App `WebViewPolicyTests`: `Navigation_ClassifiesTheTopLevelPage`, `Navigation_TheAppsOwnAboutBlank_IsTheAppPage`, `Navigation_UnreadableAddress_IsOutside`, `RefusedHost_IsTheHostNameOnly`, `RefusedHost_AnAllowedHostRefusedForItsPortOrUserName_IsNotNamed`, `Permission_OnlyClipboardReadForTheCrdOrigin`, `NewWindow_CrdDeviceIsAnInAppTab_OtherCrdPagesNothing_OthersTheDefaultBrowser`. `WebViewSessionTests`: `Navigation_OutsideTheAllowList_IsCancelled`(포트·사용자 이름이 붙은 허용 호스트는 이름 없음), `SignInCookieHost_IsPartOfTheSignIn`, `RefusedHost_IsForgottenWhenTheSessionOpensAgain`, `Permission_OnlyClipboardReadForTheCrdOrigin`, `NewWindow_OpensOnlyHttpsInTheDefaultBrowser`, `NewWindow_CrdDevice_AsksForAnInAppTab_NeverTheDefaultBrowser`, `NewWindow_OtherCrdPage_OpensNothing_AndLogsHostAndPageOnly`, `NewWindow_OtherCrdPage_TakesNoTurn_TheNextRequestStillOpens`(§9.7). 앱 안 새 탭이 열리는 곳은 위 GR-03 '새 창으로 연 CRD 장치' 행. `WebViewSessionTests`: `Disconnect_ThePageStays_TheSessionGoesOn_UntilThePageLeaves`(늦게 온 about:blank도 앱의 페이지). `SessionViewModelGoogleRemoteTests.UnsupportedPage_NamesTheRefusedHostOnly`. UI (재리뷰 2회차 m7) `WebViewHostTests.AFrameAsksToOpenAnotherApp_ItIsRefused`(외부 앱 실행 거부). Core `GoogleRemoteLinkTests`: `Classify_KnownPages`, `Classify_SignInCookieHost_IsSignIn_OnlyThatExactHost`(2026-12-21), `Classify_RelativeUri_IsOutside` | QA-44 2단계 |
| GR-08 저장 파일·로그에 암호·PIN이 없고, 로그에는 장치 id 끝 8자리와 페이지 분류만(URL 쿼리 없음) | Core `GoogleRemoteLinkTests`: `ShortId_IsTheEndOfTheId`, `ShortId_NotADeviceLink_ThrowsWithoutTheText`, `SettingsToString_ShowsOnlyTheShortId`. App `GoogleRemoteLoggingTests.Logs_HaveNoFullDeviceIdQueryOrClipboardText`, `WebViewSessionTests.Logs_HaveNoAddressQueryOrFullDeviceId`, `WebViewPolicyTests.Navigation_TellsTheLogTheHostOnly`, `SystemLauncherTests.OpenUrl_ShellFails_NeverLogsTheExceptionOrItsAddress`. UI `GoogleRemoteEditorTests`·`GoogleRemoteSessionTests`·`WebViewHostTests`(로그에 지어낸 장치 id 전체·`/access/session/` 없음) | QA-44 1단계 |
| 공통: RDP 회귀 없음, MVVM 경계, 가벼움(시작·RDP 경로에서 WebView2 미로드 — 2026-12-21부터 Google 원격은 모두 앱 안) | 기존 테스트 전부(Rdp 무변경 컴파일, RDP UI 테스트 포함). App `ArchitectureTests`: `ViewModels_DoNotReferenceUiFrameworkTypes`(금지 어셈블리에 `Microsoft.Web.WebView2.Core`·`.Wpf`·`.WinForms`), `ViewModels_DoNotReferenceTheGoogleRemoteImplementation`, `GoogleRemoteSessions_DoNotReferenceUiFrameworkTypes`, `WebView2Types_StayInsideTheGoogleRemoteNamespace`. `MvvmSourceTests`(2). Core `SessionContractsTests`. `SessionWorkspaceGoogleRemoteTests.RdpOnlyActions_AreNotOfferedForGoogleRemote`. UI `WebViewHostTests.InAppSession_IsMadeOnce_MovesWithoutBeingRecreated_AndIsOpaque`(`Assembly loaded: Microsoft.Web.WebView2` 0줄 → 앱 안 세션을 연 뒤 Core·Wpf) | QA-11 일부, QA-19 (메모리 기록) |

## 4. 작업 단계 (포그라운드, 순차)

단계마다 **문서 먼저**(§8의 해당 항목) 고친 뒤 코드를 고친다.

| 단계 | 담당 | 내용 | 생성·수정 파일 | 완료 조건 |
| --- | --- | --- | --- | --- |
| 0 | 사용자 + rv-ui-dev(도구) | GR-S0 스파이크(§2) | 저장소 밖 도구. `docs/spikes/GR-S0-results.md`(신규) | 분기(B·A·L) 결정. rv-architect가 이 계획·PRD·ADR-0006 갱신 |
| 1 | rv-core-dev | 모델·스키마 v3·검증·카탈로그·해석·링크·세션 계약·구성 요소 감지(§5.1–5.4) | Core: `Model/Enums.cs`, 새 `Model/GoogleRemoteSettings.cs`, `Model/Nodes.cs`, `Model/ResolvedConnection.cs`, `Model/AppSettings.cs`, `Services/ConnectionValidator.cs`, `Services/ConnectionCatalog.cs`, `Services/InheritanceResolver.cs`, 새 `Services/GoogleRemoteLink.cs`, 새 `Services/ComponentLinks.cs`, `Formats/RdpFileMapper.cs`(GR이면 거부), `Sessions/SessionContracts.cs`, 새 `Abstractions/Components.cs`. Infra: `Storage/JsonConnectionStore.cs`(2→3), `Storage/JsonAppSettingsStore.cs`(새 속성 저장), `AppPaths.cs`(`WebViewDataDirectory`), 새 `Components/ComponentProbe.cs`(레지스트리·파일·연결 프로그램 경계는 internal 인터페이스). 테스트: Core.Tests(`GoogleRemoteLinkTests`, `ConnectionCatalogGoogleRemoteTests`, `ComponentLinksTests`, 검증·해석 추가), Infrastructure.Tests(`JsonConnectionStoreTests`·`ConnectionBackupStoreTests` v3, `ComponentProbeTests`, `AppPathsTests`, `JsonAppSettingsStoreTests`) | verify 통과. App·Rdp는 고치지 않아도 컴파일된다. 기존 단언("스키마 2를 쓴다", "3은 새 버전", settings.json 속성 목록)은 새 계약(3·4, 새 속성)으로 바꾼다(약화 아님) |
| 2a | rv-ui-dev | 세션 일반화 + 브라우저 창 세션(A) + 상태 화면 + 세션 작업 + 빠른 연결 링크 + 구성 요소 모달 + 링크 열기(§5.5·§5.6·§5.8 일부) | App: `Sessions/SessionViewModel.cs`, `Sessions/SessionWorkspace.cs`, 새 `GoogleRemote/GoogleRemoteSessionFactory.cs`·`ExternalBrowserSession.cs`·`IExternalWindows.cs`·`ExternalWindows.cs`, `Interop/NativeMethods.cs`, `Views/Sessions/SessionView.xaml(.cs)`, `Views/Sessions/SessionViewRegistry.cs`, `ViewModels/Modals/SessionActionsViewModel.cs` + View, `ViewModels/Modals/QuickConnectViewModel.cs` + View, 새 `ViewModels/Modals/ComponentsViewModel.cs` + `Views/Modals/ComponentsView.xaml`, `Views/Modals/ModalTemplates.xaml`, `Services/SystemLauncher.cs`(`OpenUrl`), `TestSwitches.cs`, `AppServices.cs`, `Resources/Strings.resx`. 테스트: App.Tests(`ExternalBrowserSessionTests`, `SessionWorkspaceGoogleRemoteTests`, `SessionViewModelGoogleRemoteTests`, `ComponentsViewModelTests`, `QuickConnectViewModelTests` 추가, `TestSupport`의 가짜 Google 원격 세션·팩터리), UiTests(`GoogleRemoteSessionTests`, 스냅샷) | verify Full 통과. 실제 브라우저를 띄우지 않는다(테스트 스위치). 스냅샷 검토(DESIGN-SYSTEM §7) |
| 2b | rv-ui-dev | 편집기 종류·Google 원격 필드·클립보드 제안, 연결 목록 행·내보내기 제외, 빈 상태 최근 연결, 설정 'Google 원격', 빠른 연결 장치 목록 링크(§5.8) | App: `ViewModels/Modals/Editor/ConnectionEditorViewModel.cs` + `Views/Modals/ConnectionEditorView.xaml`, `ViewModels/Modals/List/ConnectionTreeItemViewModel.cs`·`ConnectionListViewModel.cs` + `Views/Modals/ConnectionListView.xaml`, `ViewModels/ShellViewModel.cs` + `Views/Shell/EmptyStateView.xaml`, `ViewModels/Modals/SettingsViewModel.cs` + `Views/Modals/SettingsView.xaml`, `Services/AppSettingsService.cs`, 새 `Services/IClipboardText.cs` + `Views/ClipboardText.cs`, `Resources/Strings.resx`. 테스트: App.Tests(`ConnectionEditorGoogleRemoteTests`, `ConnectionListViewModelTests` 추가, `SettingsGoogleRemoteTests`), UiTests(`GoogleRemoteEditorTests`, 스냅샷) | verify Full 통과. 스냅샷 검토 |
| 3 | rv-ui-dev | **(B-1·B-2일 때만)** 앱 안 세션(WebView2), 로그인 차단 안내, 장치 링크 잡기, 웹 보안 설정, 로그인 정보 지우기(§5.7) | `Directory.Packages.props`, App csproj(`Microsoft.Web.WebView2`), 새 `GoogleRemote/WebViewEnvironmentProvider.cs`·`WebViewSession.cs`·`IWebSessionView.cs`·`WebViewPolicy.cs`(순수), `GoogleRemoteSessionFactory.cs`, `Views/Sessions/SessionView.xaml(.cs)`(웹 호스트 자리), `Views/MainWindow.xaml.cs`·`FloatingSessionWindow.xaml.cs`(클릭 → 패널 활성 대체 경로가 필요하면), `Views/Sessions/KeyboardFocusState.cs`, `SettingsViewModel`(로그인 정보 지우기), `ComponentsViewModel`(WebView2 행), `TestSwitches.cs`(`REMOTEVIEW_TEST_GOOGLE_START`). 테스트: `WebViewPolicyTests`, `WebViewSessionTests`, `ArchitectureTests`, UiTests `WebViewHostTests`. PROGRESS '추가한 패키지 기록' | verify Full 통과. about:blank로 호스트 재생성 없음·불투명 확인. S0-3에서 실패한 동작은 막혀 있다 |
| 4 | rv-tester | 수용 기준 ↔ 테스트 매핑(§3), 빠진 테스트, Full 검증, TESTING §3 스냅샷 목록·§5 QA-40–44 다듬기 | tests/*, docs/TESTING.md | 매핑 표 |
| 5 | rv-reviewer | 리뷰: 링크·프로세스 인수 검증, 탐색 허용 목록·권한, 비밀 정보·로그, 에어스페이스·세션 보존·포커스, MVVM 경계, 가벼움(시작 경로에서 WebView2 미로드) | (읽기 전용) | Blocker/Major 해결 |

## 5. 레이어 경계 계약 (이름 고정 — 바꾸려면 이 문서를 먼저 고친다)

### 5.1 Core 모델·검증·해석 (1단계)

```csharp
namespace RemoteView.Core.Model;

public enum ConnectionProtocol { Rdp = 0, GoogleRemote = 1 }        // JSON "rdp" | "googleRemote"
public enum GoogleRemoteLaunch { Browser = 0, InApp = 1 }            // JSON "browser" | "inApp"
public enum BrowserPreference { Auto = 0, Edge = 1, Chrome = 2 }     // JSON "auto" | "edge" | "chrome"

/// <summary>Google 원격 연결의 설정(GR-01). 불변.</summary>
public sealed record GoogleRemoteSettings
{
    /// <summary>정규화한 장치 세션 링크(<c>GoogleRemoteLink.TryNormalizeDeviceUrl</c>). null = 장치 목록을 연다.</summary>
    public string? DeviceUrl { get; init; }
    public GoogleRemoteLaunch Launch { get; init; } = GoogleRemoteLaunch.Browser;   // §9(2026-12-21): 저장만 하고 앱은 쓰지 않는다(늘 앱 안)
}

public sealed record ConnectionNode : Node
{
    /* 기존: required Host, Port, Description, Settings */
    public ConnectionProtocol Protocol { get; init; } = ConnectionProtocol.Rdp;
    /// <summary>Protocol = GoogleRemote일 때만 있고 그때는 필수. RDP 노드에서는 null.</summary>
    public GoogleRemoteSettings? GoogleRemote { get; init; }
}
// ConnectionDocument.CurrentSchemaVersion = 3   (JsonConnectionStore.Migrations: 2 → 3, 번호만)

public sealed record ResolvedConnection(/* 위치 인자 그대로 */)
{
    public Guid? CredentialProfileId { get; init; }
    public ConnectionProtocol Protocol { get; init; } = ConnectionProtocol.Rdp;
    public GoogleRemoteSettings? GoogleRemote { get; init; }          // Protocol = GoogleRemote일 때만
}

public sealed class AppSettings
{
    /* 기존: Theme, RecentConnectionIds */
    public GoogleRemoteLaunch GoogleRemoteDefaultLaunch { get; set; } = GoogleRemoteLaunch.Browser;   // 새 연결·빠른 연결 — §9: 앱은 쓰지 않는다
    public BrowserPreference GoogleRemoteBrowser { get; set; } = BrowserPreference.Auto;     // §9: 앱은 쓰지 않는다(비상용 창은 늘 자동)
}
```

- 카탈로그(`AddConnection`·`Update`·`Duplicate`·`AddImported`의 정규화)
  - Google 원격 노드: `Host = ""`, `Port = 3389`, `Settings = SettingsOverrides.Empty`, `GoogleRemote.DeviceUrl`은 정규화한 값으로 바꾼다.
  - RDP 노드: `GoogleRemote = null`.
  - `Update`에서 `Protocol`이 바뀌면 `ArgumentException`("The connection protocol cannot change.").
  - `Duplicate`는 Google 원격 설정을 그대로 복사한다. `Search`는 바꾸지 않는다(Google 원격은 호스트가 비어 이름·설명으로만 찾는다).
- 검증(`ConnectionValidator`): Google 원격 노드는 이름 필수, `GoogleRemote`가 없으면 `Required`(`ValidationFields.GoogleRemote = "GoogleRemote"`), 장치 링크가 있는데 정규화되지 않으면 `Invalid`(`ValidationFields.GoogleRemoteDeviceUrl = "GoogleRemote.DeviceUrl"`). 호스트·포트 검사는 RDP만 한다.
- 해석: `InheritanceResolver.Resolve`는 `Protocol`·`GoogleRemote`를 그대로 옮긴다. RDP 그룹은 지금처럼 채운다(App은 Google 원격에서 쓰지 않는다).
- 빠른 연결: `InheritanceResolver.ResolveGoogleRemoteQuickConnect(SettingsSet defaults, string name, GoogleRemoteSettings settings)` → `ConnectionId = null`, `Name = name`(App이 리소스로 정한다), `Host = ""`, `Port = 3389`, 그룹 = 기본값, `Protocol = GoogleRemote`.
- `RdpFileMapper.ToRdp`는 Google 원격 연결을 받으면 `ArgumentException`이다(App이 먼저 거른다). mRemoteNG·.rdp 가져오기는 RDP 노드만 만든다(변경 없음).
- JSON 예(Google 원격 노드): `{ "kind": "connection", "id": "…", "parentId": null, "name": "집 PC", "order": 2, "protocol": "googleRemote", "host": "", "port": 3389, "googleRemote": { "deviceUrl": "https://remotedesktop.google.com/access/session/…", "launch": "browser" }, "settings": {} }`. RDP 노드에는 `"protocol": "rdp"`가 붙는다. 알 수 없는 `protocol` 값은 `InvalidFormat`이다.
- **1단계 구현 확정 (2026-12-19, rv-core-dev)** — 이름은 위 계약 그대로다. 계약에 없던 것을 아래처럼 정했다.
  - 카탈로그 `Load`도 위 정규화를 적용한다(손상·손으로 고친 파일 복구, 검증 없음). Google 원격 노드에 `googleRemote`가 없으면 기본값(장치 목록·브라우저 창)을 넣는다. 장치 링크가 정규화되지 않으면 버린다(장치 목록으로 열림). 그래서 메모리에 있는 링크는 항상 '정규화한 값 또는 null'이고, 브라우저 명령줄에는 검증한 형식만 간다.
  - `AddConnection`·`AddImported`는 정의되지 않은 `Protocol` 값(정수 캐스트)을 `ArgumentException`으로 거부한다. 프로필 존재 검사는 정규화한 노드로 한다(Google 원격 노드에 남은 RDP 설정은 지워지므로 막지 않는다).
  - 검증: 장치 링크가 비었거나 공백뿐이면 '링크 없음'이다(카탈로그가 null로 바꾼다). Google 원격 노드는 호스트·포트뿐 아니라 자격 증명·디스플레이 검사도 하지 않는다(카탈로그가 RDP 설정을 지운다).
  - 해석: `Resolve`는 Google 원격 초안에 설정이 없으면 기본값을, RDP 노드에는 항상 `GoogleRemote = null`을 준다(`ResolvedConnection`의 불변식). `ResolveGoogleRemoteQuickConnect`는 이름을 다듬고(빈 이름은 예외), 장치 링크를 정규화한다(링크가 아니면 `ArgumentException`, 메시지에 입력값 없음).
  - `GoogleRemoteSettings.ToString()`은 링크 대신 `…<ShortId>`·"device list"·"invalid"만 보인다(로그에 장치 링크 전체가 남지 않게).
  - `AppSettings.Clone()`을 더했다(모든 설정 복사). `JsonAppSettingsStore.Save`가 쓰고, App의 `AppSettingsService` 스냅샷도 2b에서 이것으로 바꿔야 새 속성이 유지된다.
- **리뷰 반영 (2026-12-19, rv-core-dev, GR 리뷰 m2)** — 공개 API 변경 1건. `Load`가 링크를 조용히 버려 다음 저장 때 원문이 사라지는데 로그도 안내도 없던 문제.
  - `ConnectionCatalog.Load()`는 `void` 대신 `CatalogLoadResult`(`RemoteView.Core.Services`, sealed record)를 돌려준다.
    - `IReadOnlyList<Guid> DroppedDeviceLinkIds`: 장치 링크가 정규화되지 않아 버린 Google 원격 연결의 id(트리 순서, 빈 id·중복 id는 `Load`가 새로 준 id). 비었거나 공백뿐인 링크는 '링크 없음'이라 넣지 않는다. RDP 노드에서 지운 `googleRemote`도 넣지 않는다(D2, 이 스키마에서 의미가 없다).
    - `int DroppedDeviceLinkCount` = `DroppedDeviceLinkIds.Count`.
  - 메모리 불변식('정규화한 값 또는 null')은 그대로다. 버린 원문은 다음 저장 때 파일에서 사라진다. 그 밖의 복구(새 id, 최상위로 옮김, 순서 다시 매김, 다른 종류의 필드 지움)는 결과에 넣지 않는다. `Load`가 예외를 내면 결과도 없다(지금 내용 유지는 그대로).
  - App(다음 작업, `CatalogService.Load`): `DroppedDeviceLinkCount > 0`이면 Warning 로그를 남긴다. 개수와 연결 id만 쓰고 링크 내용은 쓰지 않는다. 결과를 무시해도 컴파일은 된다(`Catalog.Load();`).
  - 장치 링크 형식을 넓힐 때의 규칙은 §5.2 '리뷰 반영'이다.

### 5.2 Core 링크·구성 요소 (1단계)

```csharp
namespace RemoteView.Core.Services;

public enum GoogleRemotePage { DeviceList, DeviceSession, SignIn, SignInRejected, OtherAllowed, Outside }

public static class GoogleRemoteLink
{
    public const string AccessUrl = "https://remotedesktop.google.com/access";

    /// 장치 세션 링크만 받는다: https, 호스트 remotedesktop.google.com(대소문자 무시), 경로 /access/session/<id>(끝 '/' 허용),
    /// id = [A-Za-z0-9_-]{1,128}(S0-2에서 확정). 쿼리·조각은 버리고 "https://remotedesktop.google.com/access/session/<id>"로 만든다.
    /// 앞뒤 공백과 감싼 따옴표·꺾쇠는 걷어 낸다. 그 밖(http, 다른 호스트, /support, 공백 포함, 2,048자 초과)은 false.
    public static bool TryNormalizeDeviceUrl(string? text, [NotNullWhen(true)] out string? deviceUrl);

    public static string StartUrl(GoogleRemoteSettings settings);   // DeviceUrl ?? AccessUrl
    public static GoogleRemotePage Classify(Uri url);                // (B) 최상위 탐색 분류. 허용 호스트·로그인 거부 경로는 S0-1에서 확정
    public static string ShortId(string deviceUrl);                  // 로그·UI용 id 끝 8자
}

public static class ComponentLinks
{
    public static Uri DownloadPage(RemoteComponent component);      // 아래 표의 https 공식 페이지(단위 테스트로 고정)
}
```

| 구성 요소 | 안내 페이지 | 비고 |
| --- | --- | --- |
| Edge | `https://www.microsoft.com/edge` | Windows 10/11에는 보통 있다 |
| Chrome | `https://www.google.com/chrome/` | |
| WebView2 런타임 | `https://developer.microsoft.com/microsoft-edge/webview2/` | 'Evergreen Bootstrapper'. Windows 11에는 보통 있다 |
| CRD 호스트 | `https://remotedesktop.google.com/access` | '원격 액세스 설정'에서 호스트(MSI)를 받는다. 안내 문구에 `winget install Google.ChromeRemoteDesktopHost`도 적는다(실행하지 않음) |

- **로그인 거부 경로 — 잠정(S0-1 확인 필요)**: `accounts.google.com`의 `/signin/rejected`, `/v3/signin/rejected`, `/signin/v2/deniedsigninrejected`(대소문자·끝 `/` 무시). 공개 자료에서 가져온 값이고 WebView2에서 아직 관찰하지 않았다. 2026-12-21 개인 계정 로그인에서는 거부 페이지가 나오지 않았다(Google이 로그인을 막지 않았다). 코드 주석(`GoogleRemoteLink.SignInRejectedPaths`)에도 같은 표시가 있다.
- **허용 호스트 — 일부 확정(2026-12-21 관찰, S0-1 개인 계정)**: ~~잠정 — D11 그대로 `remotedesktop.google.com`, `accounts.google.com`, 그 밖의 `google.com` 호스트~~. 사용자가 게시본 앱의 '앱 안 (실험)'으로 개인 계정 로그인을 했다(근거는 앱 로그, [spikes/GR-S0-results.md](../spikes/GR-S0-results.md) §3.1). 로그인은 `accounts.google.com`에서 진행됐다. 그 직후 로그인 쿠키를 설정하는 `accounts.youtube.com`으로 최상위 탐색이 일어났고, 이 호스트가 목록에 없어 앱이 막았다. 그래서 아래 표로 바꿨다. `Classify`는 https·기본 포트·사용자 이름 없음만 받는다. 호스트는 `Uri.IdnHost`(ASCII)로 대소문자만 무시해 정확히 비교한다.

  | 호스트 | 분류 | 근거 |
  | --- | --- | --- |
  | `remotedesktop.google.com` | DeviceList · DeviceSession · OtherAllowed | 웹 클라이언트(D1) |
  | `accounts.google.com` | SignIn · SignInRejected(아래 거부 경로) | Google 로그인. 2026-12-21 관찰: 개인 계정 로그인이 여기서 진행됐다 |
  | `accounts.youtube.com` | SignIn | **2026-12-21 관찰**: 로그인 직후 로그인 쿠키를 설정하는 경유 호스트(`/accounts/SetSID`)다. **정확히 이 호스트만** 받는다. `www.youtube.com`·`youtube.com`·`consent.youtube.com` 같은 다른 YouTube 호스트, 하위 호스트(`x.accounts.youtube.com`), 닮은꼴(`accounts.youtube.com.example.com`, `accounts-youtube.com`, `accounts.youtube.co`, 유니코드 혼동 문자)은 Outside다. 경로는 보지 않는다(거부 경로 검사는 `accounts.google.com`만) |
  | `google.com`과 그 밖의 `*.google.com` | OtherAllowed | 같은 소유자(D11). 좁히는 일은 보류 |
  | 그 밖 | Outside | 취소 + `UnsupportedPage`(상태 화면에 그 호스트 이름, §5.7 '사용자 결정 반영') |

  - 아직 관찰하지 않은 것: 로그인 거부 경로(위 '잠정'), 회사(Workspace) 계정 로그인, 국가별 `accounts.google.<국가>` 경유 여부. 거부 화면이 나오면 사용자가 상태 화면의 호스트 이름을 알려 준다(QA-41). 그 이름을 보고 이 표와 `GoogleRemoteLink` 한 곳에 더한다.
  - 테스트: `GoogleRemoteLinkTests.Classify_SignInCookieHost_IsSignIn_OnlyThatExactHost`(SetSID 경로 = SignIn, 대소문자·기본 포트 443 = SignIn, 다른 YouTube 호스트·하위 호스트·닮은꼴·http·다른 포트·사용자 정보·키릴 문자 혼동 = Outside).
- **1단계 구현 확정 (2026-12-19, rv-core-dev)** — 이름은 계약 그대로다.
  - 공개 상수를 더했다: `MaxTextLength = 2048`, `MaxIdLength = 128`, `ShortIdLength = 8`(App의 입력 칸 최대 길이 등에 쓸 수 있다).
  - `TryNormalizeDeviceUrl`: 길이 제한은 입력 전체(앞뒤 공백·쿼리 포함)에 건다. 감싼 쌍은 `"…"`, `'…'`, `<…>`, `“…”`, `‘…’`이고 겹쳐 있어도 모두 걷는다. 스킴·호스트는 **ASCII만** 대소문자를 무시한다(유니코드 닮은꼴·`ſ` 같은 접기 문자 거부). 사용자 이름(`user@`)·포트(`:443` 포함)·끝 점(`google.com.`)이 있으면 거부한다. 경로 `/access/session/`는 대소문자를 구분하고 `//`·`..`·퍼센트 인코딩은 거부한다. 결과는 접두어 + id만으로 다시 만든다(입력의 다른 부분이 결과에 들어가지 않는다).
  - `StartUrl`: 저장된 링크도 다시 정규화한다. 정규화되지 않으면(손으로 고친 파일) `AccessUrl`(장치 목록)을 준다. 그래서 브라우저 인수는 항상 두 검증 형식 중 하나다.
  - `Classify`: https·기본 포트·사용자 이름 없음만 허용하고, 호스트는 `Uri.IdnHost`(ASCII)로 비교한다. `google.com` 자체(apex)도 `OtherAllowed`로 둔다(같은 소유자, 로그인 리디렉션이 거칠 수 있음). `about:blank`는 `Outside`다 — 3단계 `WebViewPolicy`는 앱이 직접 연 about:blank를 `Classify` 전에 거른다.
  - `ShortId`: 장치 링크가 아니면 `ArgumentException`(메시지에 입력값 없음). 메모리의 링크는 늘 정규화돼 있으므로(§5.1 확정) 정상 경로에서는 나지 않는다.
  - 이 PC 수동 확인(테스트 아님, 읽기만): `AssocQueryString(https)` = `chrome.exe`(`ASSOCF_IS_PROTOCOL` 유무와 상관없이), `ComponentProbe` = Edge 159.0.4402.55 · Chrome 159.0.8154.108 · WebView2 159.0.4402.55 · CRD 호스트 설치(실행 파일 버전 160.0.8195.14), 기본 브라우저 Chrome.
- **리뷰 반영 (2026-12-19, rv-core-dev)** — 이름·시그니처는 그대로다.
  - (GR 리뷰 n3) `TryNormalizeDeviceUrl`은 양 끝의 **서식 문자(유니코드 Cf)** 도 공백·감싼 따옴표·꺾쇠와 함께 반복해 걷어 낸다. 웹 페이지·채팅·문서에서 복사할 때 붙는 U+200B–U+200F, U+2060, U+FEFF, U+00AD, U+061C, 양방향 제어 문자 U+202A–U+202E·U+2066–U+2069, 보조 평면의 태그 문자(U+E0001 등)가 그 예다. 예를 들어 U+200B + `<링크>` + U+FEFF, `<` + U+2066 + 링크 + U+2069 + `>`는 모두 정규화된다.
  - 걷은 뒤 **안쪽**에 공백·제어·서식 문자가 있으면 지금처럼 거부한다. 쿼리·조각도 마찬가지다. 전에는 쿼리·조각 안의 서식 문자가 쿼리와 함께 버려져 통과했으므로 이 부분만 좁아졌다. 결과는 지금처럼 상수 접두어 + id로만 다시 만들고, 길이 제한(2,048자)은 걷기 전 입력 전체에 건다. 같은 함수를 쓰는 검증(`ConnectionValidator`)·`StartUrl`·`ShortId`·App의 클립보드 제안·빠른 연결도 같은 규칙을 따른다.
  - (GR 리뷰 m2) **장치 링크 형식을 넓히면(이 함수가 받는 모양이 늘면) 연결 파일의 스키마 버전을 올린다.** 옛 빌드는 새 버전 파일을 읽기 전용으로 연다(`UnsupportedSchemaVersion`). 버전을 그대로 두면 옛 빌드의 `ConnectionCatalog.Load`가 모르는 모양의 링크를 버리고, 다음 저장 때 파일에서 지운다. `Load`가 버린 연결은 §5.1 '리뷰 반영'의 `CatalogLoadResult`로 알린다.

```csharp
namespace RemoteView.Core.Abstractions;

public enum RemoteComponent { Edge, Chrome, WebView2Runtime, ChromeRemoteDesktopHost }
public enum BrowserKind { Edge, Chrome }
public sealed record ComponentStatus(RemoteComponent Component, bool IsInstalled, string? Version);

/// 레지스트리·파일만 읽는다(네트워크 없음, 수 ms). 어느 스레드에서 불러도 된다.
public interface IComponentProbe
{
    ComponentStatus Probe(RemoteComponent component);
    string? FindBrowser(BrowserKind browser);   // 실행 파일 전체 경로, 없으면 null
    BrowserKind? DefaultBrowser();              // 기본 https 처리기가 Edge·Chrome이면 그것, 아니면 null
}
```

### 5.3 Core 세션 계약 (1단계)

```csharp
namespace RemoteView.Core.Sessions;

/// 모든 원격 세션의 공통 계약. 멤버는 UI 스레드에서만 부른다. 이벤트 규칙은 IRdpSession과 같다(자기 처리 뒤 발생, 구독자별 예외 격리).
public interface IRemoteSession : IDisposable
{
    Guid Id { get; }
    Guid? ConnectionId { get; }
    string DisplayName { get; }
    SessionState State { get; }
    DateTimeOffset? ConnectedAt { get; }
    event EventHandler? StateChanged;
    event EventHandler? FocusReleased;
    void Connect();
    void Disconnect();
    void Reconnect();
    void FocusSession();
    void UpdateDisplay(SessionDisplay display);   // Google 원격은 무시한다
    Task CloseAsync(TimeSpan timeout);
}

/// 기존 멤버 그대로. IRemoteSession에 있는 멤버만 옮겼다(RdpSession·FakeRdpSession은 고치지 않아도 컴파일된다).
public interface IRdpSession : IRemoteSession
{
    string Host { get; }
    DisconnectInfo? LastDisconnect { get; }
    (int Width, int Height)? RemoteSize { get; }
    bool IsFullScreen { get; }
    event EventHandler? FullScreenChanged;
    event EventHandler? MinimizeRequested;
    event EventHandler? RemoteSizeChanged;
    void SendCtrlAltDel();
    void SetFullScreen(bool fullScreen);
}

public enum GoogleRemoteProblem
{
    None,
    BrowserMissing,          // (A) 고른 브라우저(자동이면 둘 다)가 없다
    LaunchFailed,            // (A) 프로세스를 시작하지 못했다
    WindowClosed,            // (A) 추적하던 창이 닫혔다 (Disconnected와 함께)
    WebViewRuntimeMissing,   // (B)
    WebViewFailed,           // (B) 환경·컨트롤을 만들지 못했거나 브라우저 프로세스가 끝났다
    NavigationFailed,        // (B) 네트워크 등으로 페이지를 열지 못했다
    SignInBlocked,           // (B) Google이 이 브라우저의 로그인을 막았다
    UnsupportedPage,         // (B) 허용 목록 밖으로 가려 했다(회사 SSO 등)
}

public interface IGoogleRemoteSession : IRemoteSession
{
    GoogleRemoteLaunch Launch { get; }
    /// 지금 연 장치 링크. (B)는 장치 목록에서 고르면 바뀐다. 장치 목록이면 null.
    string? DeviceUrl { get; }
    GoogleRemoteProblem Problem { get; }
    /// (A) 외부 창을 찾아 추적 중이다 → [창으로 이동]. (B)는 항상 false.
    bool CanBringToFront { get; }
    /// (A) 추적 중인 창을 복원하고 앞으로 가져온다. 창이 없으면 false.
    bool BringToFront();
}
// StateChanged는 State·Problem·DeviceUrl·CanBringToFront 중 하나라도 바뀌면 발생한다.

public interface IGoogleRemoteSessionFactory
{
    IGoogleRemoteSession Create(ResolvedConnection connection);   // connection.Protocol == GoogleRemote, UI 스레드
}
```

상태 매핑(`SessionState` 재사용, ARCHITECTURE §5A와 같다)

| 상태 | (A) 브라우저 창 | (B) 앱 안 |
| --- | --- | --- |
| Connecting | 브라우저 고르기·실행(짧다) | 런타임 확인·환경·첫 탐색 |
| LoggingOn | — | Google 로그인 페이지를 보여 준다(입력 필요) |
| Connected | 실행함. 창 찾기는 뒤에서 계속(`CanBringToFront`) | `remotedesktop.google.com` 페이지(장치 목록·PIN·원격 화면) |
| Disconnecting | — | about:blank로 가는 중 |
| Disconnected | 창이 닫힘(`WindowClosed`) 또는 [연결 끊기] | [연결 끊기] |
| Error | `BrowserMissing`·`LaunchFailed` | `WebViewRuntimeMissing`·`WebViewFailed`·`NavigationFailed`·`SignInBlocked`·`UnsupportedPage` |

`Reconnecting`은 쓰지 않는다. `ConnectedAt`은 (A) 실행한 때, (B) 처음 CRD 페이지에 닿은 때다.

**1단계 구현 확정 (2026-12-19, rv-core-dev)**: 계약 그대로다. Core `SessionContractsTests`가 세 인터페이스의 멤버 목록과 `GoogleRemoteProblem` 값을 고정한다. Rdp·App(`FakeRdpSession` 포함)은 고치지 않고 컴파일된다.

### 5.4 Infrastructure (1단계)

- `AppPaths.WebViewDataDirectory`: 기본은 `%LOCALAPPDATA%\RemoteView\WebView2`, 데이터 폴더를 재정의했거나 포터블이면 `<data>\WebView2`(로그 폴더와 같은 규칙). 폴더는 (B)가 처음 쓸 때 만든다.
- `JsonConnectionStore`: 마이그레이션 2 → 3(번호만). `protocol`·`googleRemote` 직렬화(camelCase 열거 문자열).
- `JsonAppSettingsStore`: `Save`가 새 두 속성도 쓴다. 버전은 1 그대로(D3).
- `ComponentProbe : IComponentProbe`(레지스트리·파일·연결 프로그램 조회는 internal 인터페이스로 감싸 테스트에서 바꾼다)

| 대상 | 규칙 (이 PC 확인값, 2026-12-19) |
| --- | --- |
| WebView2 런타임 | `HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}`, 없으면 `HKCU\Software\Microsoft\EdgeUpdate\Clients\{…}`의 `pv`. 비었거나 `0.0.0.0`이면 없음(이 PC: HKLM `pv`=159.0.4402.55, HKCU 키 없음). (B)는 환경을 만들 때 `GetAvailableBrowserVersionString()`으로 다시 확인한다 |
| Edge·Chrome | `HKCU` → `HKLM`의 `SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe`·`chrome.exe` 기본값 → 파일이 있으면 그 경로, 없으면 알려진 설치 경로(`%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe`, `%ProgramFiles%\Google\Chrome\Application\chrome.exe`, `%ProgramFiles(x86)%\Google\Chrome\Application\chrome.exe`, `%LOCALAPPDATA%\Google\Chrome\Application\chrome.exe`). 버전은 파일 버전 |
| CRD 호스트 | `HKLM\SYSTEM\CurrentControlSet\Services\chromoting`이 있으면 설치됨(표시 이름 'Chrome 원격 데스크톱 서비스'). 버전은 `ImagePath`의 실행 파일 버전. 호스트 설정 파일(`host.json`)은 읽지 않는다(계정 정보가 있다) |
| 기본 브라우저 | shlwapi `AssocQueryString(ASSOCSTR_EXECUTABLE, "https", "open")`의 실행 파일 이름이 `msedge.exe`·`chrome.exe`인지 본다. 레지스트리의 `UserChoice`·`UserChoiceLatest`를 직접 해석하지 않는다(이 PC는 두 값이 Edge·Chrome으로 다르다 — S0-5에서 결과 확인) |

- **1단계 구현 확정 (2026-12-19, rv-core-dev)** — 이름은 계약 그대로다.
  - 파일: `Infrastructure/Components/ComponentProbe.cs`(감지 규칙 + internal 경계 `IRegistryReader`·`IFileProbe`·`IUrlAssociation`), `Components/WindowsComponentSources.cs`(실제 구현: 64비트 레지스트리 보기·읽기 전용, `FileVersionInfo`, `AssocQueryStringW`). 실제 구현은 예외를 내지 않는다(읽을 수 없으면 '없음'). 단위 테스트는 가짜 경계만 쓴다.
  - App Paths 값은 따옴표를 걷은 뒤 **전체 경로이고 파일 이름이 `msedge.exe`·`chrome.exe`이며 파일이 있을 때만** 쓴다(다른 실행 파일이나 인수가 붙은 값은 무시하고 다음 후보로).
  - 버전은 실행 파일의 고정 파일 버전(`major.minor.build.private`)이다. 0.0.0.0이면 null(설치됨, 버전 모름).
  - WebView2 `pv`: 비었거나 모든 자리가 0이면(`0.0.0.0`, `0.0`) 없음. HKLM 값이 0이면 HKCU를 본다. 그 밖의 값은 앞뒤 공백을 걷어 버전으로 보인다.
  - CRD 호스트: 서비스 키가 있으면 설치됨. `ImagePath`는 따옴표 부분, 없으면 `.exe`까지, 없으면 첫 공백까지를 실행 파일로 보고, 전체 경로이고 있을 때만 버전을 읽는다.
  - 기본 브라우저: `ASSOCF_IS_PROTOCOL | ASSOCF_INIT_IGNOREUNKNOWN`으로 묻는다(Windows가 사용자 선택을 적용한다).
  - `AssocQueryStringW`는 `[LibraryImport]`(System32)라 `RemoteView.Infrastructure.csproj`에 `AllowUnsafeBlocks`를 켰다(App과 같은 방식). 새 패키지는 없다.
  - `AppPaths`: 생성자에 선택 인수 `webViewDataDirectory`를 더했다(생략하면 로그 폴더 옆 `WebView2`). `Resolve`는 세 위치 모두 명시적으로 넘긴다. 상수 `WebViewFolderName = "WebView2"`. `EnsureDirectories`는 이 폴더를 만들지 않는다.
  - `JsonAppSettingsStore.Save`는 `AppSettings.Clone()`으로 복사한다. 알 수 없는 열거 값(`"firefox"` 등)은 `InvalidFormat`이다(기존 `theme`와 같다). 열거 문자열은 대소문자를 무시하고 읽는다(직렬화기 기본 동작).

### 5.5 App — 세션 일반화 (2a단계)

- `SessionViewModel`(하나로 유지)
  - 생성자 `SessionViewModel(IRemoteSession session, ResolvedConnection connection, string title, ISessionActions actions, TimeProvider time)`, `IRemoteSession Session { get; }`.
  - `Protocol`(= `Connection.Protocol`), `IRdpSession? Rdp`, `IGoogleRemoteSession? GoogleRemote`, `bool IsExternal`(A).
  - `SessionScreen`에 `External`을 더한다: (A)가 Connected인 동안. (A)에는 `Remote` 화면이 없다(호스트가 없다).
  - 상태 화면 문구는 RDP면 지금처럼 `DisconnectKind`로, Google 원격이면 `GoogleRemoteProblem`으로 고른다(오류 코드 줄 없음). 문구는 DESIGN-SYSTEM §2.6.
  - 버튼 노출: `ShowsBringToFront`(External이고 `CanBringToFront`), `ShowsComponents`(`BrowserMissing`·`WebViewRuntimeMissing`), ~~`ShowsOpenInBrowser`((B)의 `SignInBlocked`·`UnsupportedPage`·`WebViewRuntimeMissing`·`WebViewFailed`)~~. 명령 `BringToFrontCommand`, ~~`OpenInBrowserCommand`~~, `ShowComponentsCommand`. (§9.6 n4: 상태 화면의 [브라우저로 열기]와 그 두 멤버를 없앴다.)
  - `Address`: Google 원격은 "Google 원격"(리소스), `UserName`은 null, 탭 툴팁·정보 카드는 종류·실행 방식·장치(`ShortId` 또는 "장치 목록")·상태·연결 시간.
  - `StateText`: Google 원격은 Connecting "여는 중", LoggingOn "Google에 로그인하는 중", Connected (A) "브라우저 창에서 실행 중" / (B) "연결됨", Disconnected "닫힘", Error "오류".
- `ISessionActions`에 ~~`void OpenInBrowser(SessionViewModel)`~~(§9.6 n4로 뺐다 — 상태 화면이 부르지 않는다. 공개 메서드 `SessionWorkspace.OpenInBrowser`는 세션 작업 경로로 남는다), `Task ShowComponentsAsync(SessionViewModel)`을 더한다. `SessionAction`에 `BringToFront`, `OpenInBrowser`를 더한다.
- `SessionWorkspace`
  - 생성자에 `IGoogleRemoteSessionFactory`를 더한다. `Add`는 `connection.Protocol`로 팩터리를 고른다.
  - SS-02: 이미 열린 Google 원격 저장 연결을 다시 열면 그 탭을 보여 주고, (A)면 `BringToFront()`도 한다.
  - 설정 변경 비교: Google 원격은 `Protocol`·`GoogleRemote`만 비교한다(폴더의 RDP 설정이 바뀌어도 `HasNewSettings`가 되지 않게).
  - `OpenInBrowser(session)`: 같은 탭 자리에서 `Launch = Browser`로 바꾼 연결로 세션을 바꾼다(지금 한 번만. 저장된 연결은 그대로 — 다시 연결하면 저장된 방식).
  - 연결 저장(빠른 세션): `session.Connection`의 `GoogleRemote.DeviceUrl`을 세션이 잡은 `DeviceUrl`로 바꿔 `ConnectionEditorViewModel.InitializeFromConnection`에 넘긴다(편집기 API는 그대로).
  - `CanToggleFullScreen`·`RunAsync`의 Ctrl+Alt+Del·전체 화면·원격 크기 로그는 RDP 세션만. `CloseAllAsync`·종료 확인의 세션 수는 모든 종류를 센다.
  - Google 원격 세션의 `Ready`(LoggingOn·Connected): (B)는 RDP와 같은 포커스 규칙(ARCHITECTURE §6.3). (A)는 원격 화면이 없으므로 `Ready`를 내지 않는다(외부 창의 포커스를 빼앗지 않는다).
- `SessionView`: 세션 종류로 호스트를 고른다. RDP = WindowsFormsHost(지금 그대로, AutomationId `Session.Host`, **RDP일 때만 만든다**). (B) = `IWebSessionView.HostElement`를 담는 자리(AutomationId `Session.WebHost`, 상태 화면이 보이면 Hidden). (A) = 호스트 없음(상태 화면만). `RemoteHasFocus`: RDP `HostControl.ContainsFocus`, (B) `IWebSessionView.HasFocus`, (A) false. 접근성 이름 "원격 화면: {제목}"은 (B)의 웹 호스트에도 단다.
- `SessionActionsViewModel`: Google 원격 세션이면 정보 카드(종류·장치·상태·연결 시간)와 동작(다시 연결 또는 다시 열기 · 연결 끊기 · 창으로 이동(A) · 브라우저로 열기(B) · 연결 편집/저장 · 다른 패널로 이동 · 새 창으로 분리((A)는 허용, (B)는 S0-3) · 탭 닫기). Ctrl+Alt+Del·전체 화면 행은 보이지 않는다.
- **2a 구현 확정 (2026-12-19, rv-ui-dev)** — 위 이름은 그대로다. 계약에 없던 것을 아래처럼 정했다.
  - `SessionViewModel`: 생성자는 세션이 연결 종류(`Protocol`)와 맞지 않으면 `ArgumentException`. 더한 공개 멤버 — `IsGoogleRemote`, `ShowsStatusActions`(버튼 줄), `ShowsReconnect`·`IsReconnectPrimary`·`ReconnectText`("다시 연결"|"다시 열기"), ~~`IsOpenInBrowserPrimary`~~(2026-12-21 없앰 — [브라우저로 열기]는 늘 보조, §5.7 '사용자 결정 반영'), `EditText`("편집"|"연결 편집"), `KindText`, `DeviceText`. `ShowsEdit`는 Google 원격이면 `SignInBlocked`일 때만. `IsExternal`은 세션의 `Launch`를 따른다(앱 안 연결도 2a에서는 브라우저 창 세션이라 true).
  - App 전용 `Sessions/IBrowserWindowSession : IGoogleRemoteSession`(internal): `BrowserKind? Browser`, `bool IsFindingWindow`. 이 둘이 바뀌어도 `StateChanged`. Core 계약은 그대로다.
  - `SessionWorkspace`: `OpenInBrowser(SessionViewModel)`·`ShowComponentsAsync(SessionViewModel)`(public, `ISessionActions`), internal static `ConnectionToSave(SessionViewModel)`(연결 저장에 넘기는 연결). `OpenInBrowser`는 (A) 세션이면 아무것도 하지 않고, 세션이 보여 주는 장치를 유지하며, 저장 연결이면 새 세션의 `HasNewSettings`를 켠다. 다시 열기의 창 앞으로 가져오기는 SS-02의 모든 경로(직접 열기·일괄 연결 차례·`TryActivate`)에 적용된다.
  - 앱 안 방식이 있는지는 `Services/GoogleRemoteFeatures.IsInAppAvailable` 한 곳(2a: false)이 말한다. 팩터리와 구성 요소 모달이 읽는다. 3단계에서 켠다.
- **리뷰 반영 (2026-12-20, rv-ui-dev — GR 1·2a 리뷰, M4 재리뷰)**
  - (A3) **UI 컨텍스트 규칙은 하나다.** 컴포지션 루트(`AppServices.CreateUiContext`)가 UI 스레드에서 `DispatcherSynchronizationContext(dispatcher, Normal)`을 **하나** 만들어 `Services/UiThreadContext`(WPF 형식 없음)로 등록한다. `SessionWorkspace`와 `GoogleRemoteSessionFactory`는 생성자에서 이것을 받고 `SynchronizationContext.Current`를 읽지 않는다. 시작 코드의 컨텍스트는 모든 대기 작업을 앞지르는 Send 우선순위다. 이 컨텍스트는 그 대신 일반 UI 작업과 같은 Normal(먼저 들어온 순서)이다. WPF 우선순위가 Send > Normal > DataBind > Render > Input이므로 입력·렌더보다는 여전히 먼저 돈다(재리뷰 반영, 동작은 그대로이고 설명만 바로잡았다). 테스트용 internal 생성자(컨텍스트 직접)는 그대로다. 디스패처가 없으면 만들 때 Warning 한 번(일괄 연결은 시작을 거부, 브라우저 창은 추적하지 않음)이고, 세션마다의 경고는 Debug로 낮췄다.
  - (n2) 다시 열기의 창 앞으로 가져오기는 **사용자가 직접 연 경우**(직접 열기·`TryActivate`)에만 한다. 일괄 연결의 차례는 탭만 보여 주고 외부 창을 끌어오지 않는다.
  - (n8) 브라우저 없음(`BrowserMissing`) 오류 화면에도 [다시 열기]가 보조 버튼으로 나온다(`ShowsReconnect`). [구성 요소 확인]이 있으면 그것이 강조 버튼이다(`IsReconnectPrimary = IsEnded && !ShowsComponents`).

### 5.6 App — 브라우저 창 세션 (A, 2a단계 — §9: 비상용 '브라우저로 열기'로만 만든다)

```csharp
namespace RemoteView.App.GoogleRemote;   // ViewModel 아님. Win32는 IExternalWindows 뒤에만

internal interface IExternalWindows
{
    bool Start(string executable, IReadOnlyList<string> arguments);   // Process.Start(ArgumentList, UseShellExecute=false). 실패 false
    IReadOnlySet<nint> Snapshot(string executableName);                 // 그 실행 파일 프로세스의 보이는 최상위 창
    IReadOnlyList<nint> FindNew(string executableName, IReadOnlySet<nint> before);   // before에 없던 보이는 최상위 창 모두 (2a 확정: nint? → 목록)
    bool IsAlive(nint window);
    bool Activate(nint window);                                         // 최소화면 복원 후 SetForegroundWindow
    void RequestClose(nint window);                                     // PostMessage(WM_CLOSE)
}

internal sealed class ExternalBrowserSession : IGoogleRemoteSession { /* 아래 규칙 */ }
internal sealed class GoogleRemoteSessionFactory : IGoogleRemoteSessionFactory { /* Launch로 고른다. (B)가 없으면 Browser — §9: 늘 (B), (A)는 CreateBrowserWindow로만 */ }
```

- `Connect`: 브라우저 고르기(D16) → 없으면 Error(`BrowserMissing`) → 실행 직전 `Snapshot` → `Start(exe, ["--app=" + GoogleRemoteLink.StartUrl(settings)])` → 실패면 Error(`LaunchFailed`), 성공이면 Connected. 그 뒤 10초 동안 500ms마다 `FindNew` → 찾으면 `CanBringToFront = true`, 2초마다 `IsAlive` → 닫히면 Disconnected(`WindowClosed`). 못 찾으면 추적하지 않고 Connected로 남는다.
- 인수는 `--app=<정규화한 링크 또는 AccessUrl>` 하나뿐이다. 링크는 `GoogleRemoteLink`를 거친 값만 쓴다(명령줄 스위치 주입 방지).
- `Disconnect`·`CloseAsync`: 추적 중인 창에만 `RequestClose`, 기다리지 않는다. 추적하지 못했으면 아무 창도 건드리지 않는다. `Reconnect`는 새 창을 연다. `FocusSession`·`UpdateDisplay`는 아무것도 하지 않는다.
- 타이머는 `TimeProvider`로 만들고, 스레드 풀에서 울리면 UI 스레드의 `SynchronizationContext`로 넘긴다(일괄 연결과 같은 방식, 늦게 온 차례는 토큰으로 무시).
- 테스트 스위치(Debug 전용, 켜지면 시작할 때 Warning 로그): `REMOTEVIEW_TEST_BROWSER=fake`(프로세스를 띄우지 않고 창을 찾은 것처럼), `=fake-nowindow`(창을 못 찾음), `=missing`(브라우저 없음). `REMOTEVIEW_TEST_COMPONENTS=missing:Chrome,WebView2Runtime`(감지 결과를 덮어씀).
- **2a 구현 확정 (2026-12-19, rv-ui-dev)**
  - **계약 변경 1건**: `IExternalWindows.FindNew`는 `IReadOnlyList<nint>`(before에 없던 창 **모두**)를 돌려준다. `nint?` 하나로는 '아직 없음'과 '둘 이상'을 구분할 수 없어서다. 세션은 정확히 하나일 때만 추적하고, 둘 이상이면 그 자리에서 찾기를 그만둔다(§6 위험 표 '엉뚱한 창').
  - 창 목록은 보이고, 소유자가 없고, 도구 창이 아닌 최상위 창 중 그 실행 파일 이름(확장자 뺀 프로세스 이름)의 프로세스가 가진 것이다(사전 시험 도구와 같은 기준). `ExternalWindows`는 찾은 창의 프로세스 id를 기억했다가 `IsAlive`·`Activate`·`RequestClose`에서 같은지 본다(핸들 재사용 방지).
  - `ExternalBrowserSession`: Connected를 알리기 전에 찾기를 시작한다(`IsFindingWindow`). `Disconnect`는 Connecting·Connected에서만, 추적 중인 창만 닫고 Disconnected(`None`)가 된다. `Reconnect`는 추적 중인 창을 먼저 닫고 새 창을 연다. `BringToFront`는 창이 사라졌으면 그 자리에서 `WindowClosed`. 브라우저 설정은 시작할 때마다 읽는다. UI 컨텍스트 없이 만들어지면 추적하지 않는다(Warning). `Dispose`는 창을 닫지 않는다.
  - 브라우저 고르기(D16)는 순수 함수 `Services/BrowserSelection.Choose`다(세션·구성 요소 모달 공용).
  - 테스트 스위치의 가짜: `GoogleRemote/TestExternalWindows`(프로세스 없음, 가짜 핸들), `Services/TestComponentProbe`(fake: 가짜 경로의 Edge 100.0.0.0만 있고 기본 브라우저, missing: 브라우저 없음, 그 밖의 값도 missing). 두 파일 모두 `#if DEBUG`이고 `AppServices`의 등록도 Debug 전용이다(`TestSwitchTests`).
- **리뷰 반영 (2026-12-20, rv-ui-dev — GR 리뷰 Major A1, n1)** — 창 찾기가 겹치면 다른 세션의 창을 추적하고 닫던 문제(예: Google 원격 둘을 1초 간격으로 일괄 연결, 브라우저가 꺼져 있던 경우 두 세션이 모두 A의 창을 추적하고 B 탭을 닫으면 A의 창이 닫혔다). 규칙:
  - **찾기 등록부** `GoogleRemote/BrowserWindowSearches`(앱에 하나, DI 싱글턴, UI 스레드의 순수 로직): 세션은 실행에 성공하면 `Begin(세션, 실행 파일, 지금, FindTimeout, 알림)`으로 찾기를 등록한다. 찾기 기간은 시작할 때 정해지고(시작 + 10초), 세션이 찾기를 그만두거나 다시 열거나 닫아도 그 기간 동안은 남는다.
    - 같은 실행 파일(대소문자 무시)의 찾기 기간이 **겹치면 모두 '경합'**이고 어느 것도 창을 추적하지 않는다. 새 찾기는 경합인 채로 돌려받고, 진행 중이던 찾기는 그 자리에서 한 번 알림을 받아(UI 스레드, 동기) 이미 찾은 창을 **닫지 않고** 놓는다. 같은 세션의 이전 찾기도 겹침으로 본다(찾는 중 [다시 열기]).
    - **다른 세션이 추적 중인 창은 후보에서 뺀다**(`IsTrackedByAnother`).
  - **찾기는 `FindTimeout`(10초)까지 계속한다.** 새 창이 하나 보이면 바로 추적하고([창으로 이동]이 바로 나온다), 그사이 다른 새 창이 하나라도 더 보이면(사용자가 연 창 포함) 추적을 푼다. 기간이 끝나면 추적을 확정하고 2초마다 살아 있는지 본다(찾는 동안에는 500ms마다 본다).
  - **계약 변경**: `IExternalWindows`에 `bool Track(string executableName, nint window)`(추적 시작: 그 실행 파일의 보이는 최상위 창이면 그때의 프로세스 id를 기억)와 `void Forget(nint window)`(추적 끝, 창은 건드리지 않음)를 더했다. `FindNew`는 아무것도 기억하지 않는다. `IsAlive`·`Activate`·`RequestClose`는 **추적 중인 창에만** 동작하고 모르는 핸들은 없는 창으로 본다(fail-closed). `ExternalWindows._owners`에는 추적을 확정한 창만 남는다(n1).
  - 결과적으로 같은 브라우저의 Google 원격을 10초 안에 둘 이상 열면(일괄 연결 포함) 그 탭들은 창을 추적하지 않는다(탭을 닫아도 창은 그대로). 자리표시는 경합 전용 안내이고 찾기가 모두 끝날 때까지 [다시 열기]가 없다(아래 '재리뷰 반영'). 그 뒤 [다시 열기]는 다시 추적한다. 엉뚱한 창을 닫지 않는 쪽을 고른 것이다(§6 위험 표).
  - 테스트: `BrowserWindowSearchesTests`(등록부), `ExternalBrowserSessionTests`(두 세션이 가짜 창 하나를 함께 쓰고 창이 엇갈려 뜨면 둘 다 `CanBringToFront == false`이고 어느 탭을 닫아도 `CloseRequests`가 비어 있다, 먼저 찾은 창을 놓기, 기간 안 두 번째 새 창, 찾는 중 다시 열기, 다른 세션이 추적 중인 창 제외, 다른 브라우저는 서로 무관), `ExternalWindowsTests`(추적하지 않은 실제 창은 살아 있지 않다), `GoogleRemoteSessionFactoryTests`(받은 UI 컨텍스트로만 넘긴다).
- **재리뷰 반영 (2026-12-20, rv-ui-dev — Major 1, Minor 2)**
  - (Major) **찾기 기간은 반열린 구간 [시작, `Ends`)이다 — 등록부와 세션이 같은 규칙.** 등록부는 `Ends <= now`인 찾기를 지운다(겹침으로 세지 않는다). 세션도 틱 첫머리에서 `now`를 한 번 읽고 `now >= Ends`면 **후보를 받지 않고** 찾기를 끝낸다(이미 추적한 창은 그대로 추적하고 2초마다 살아 있는지 본다). 고치기 전에는 마지막 틱(now == Ends)이 `FindNew`로 후보를 받은 **뒤에** 끝을 확인해서, A의 기간이 끝난 순간 시작한 B(등록부가 A를 지워 경합이 아님)의 창을 A가 추적할 수 있었고 A 탭을 닫으면 B의 창에 WM_CLOSE가 갔다. 그래서 찾기 틱은 0.5 … 9.5초의 19번이고, 10초 틱은 끝내기만 한다(`NoWindowWithinTenSeconds_StaysOpenWithoutTracking`의 `FindCalls` 20 → 19). 리뷰어 재현은 `TheTickAtTheEndOfThePeriod_TakesNoWindow`(고치기 전 코드에서 결정적으로 실패).
  - (Minor) **경합된 탭은 [다시 열기]를 숨긴다.** 경합 직후 '창을 못 찾음' + [다시 열기]를 보여서, 10초 안에 누를 때마다 같은 장치의 창이 쌓였다(새 찾기도 경합). App 전용 계약 `IBrowserWindowSession.IsWindowSearchContested`(계약 추가): 경합이 된 뒤 **그 브라우저의 찾기가 하나도 남지 않을 때까지** true다. 등록부의 `BusyUntil(실행 파일, now)`(그 실행 파일의 진행 중인 찾기 중 가장 늦은 `Ends`, 없으면 null)까지 일회성 타이머로 기다리고, 그사이 다른 찾기가 시작됐으면 다시 기다린다. 끝나면 `StateChanged`(Info "… it can be reopened"). `SessionViewModel.IsWindowSearchContested`(public)이면 `ShowsReconnect` = false, 보조 문구는 경합 전용(DESIGN-SYSTEM §2.6 표의 '경합' 행), 세션 작업의 [다시 열기]도 흐리다. 경합이 끝나면 지금처럼 '창을 못 찾음' + [다시 열기]다.
  - (Minor, A3 설명) §5.5 '리뷰 반영' A3의 우선순위 설명을 바로잡았다(동작은 그대로).
  - 테스트: `ExternalBrowserSessionTests.TheTickAtTheEndOfThePeriod_TakesNoWindow`·`ContestedSearch_HoldsBackReopening_UntilNoSearchOfThatBrowserRuns`(세 번째 찾기가 기다림을 늘림), `TwoSearchesOfOneBrowser_…`(경합이 끝날 때 `StateChanged` 한 번 더 — 3 → 4), `BrowserWindowSearchesTests.BusyUntil_IsTheEndOfTheLastRunningSearchOfThatBrowser`, `SessionViewModelGoogleRemoteTests.External_SearchContested_HoldsBackReopen_UntilItIsOver`, `SessionActionsGoogleRemoteTests.BrowserWindow_Contested_HoldsBackReopen`, UI `GoogleRemoteSessionTests.TwoOpeningsAtOnce_ShowTheContestedPlaceholder_UntilTheSearchesEnd`(스냅샷 `session-google-contested`, 라이트/다크).

### 5.7 App — WebView2 세션 (B, 3단계 — §9: 모든 Google 원격 연결이 이 세션이다)

```csharp
namespace RemoteView.App.GoogleRemote;

/// View 전용(SessionView만 쓴다). ViewModel은 이 형식을 모른다.
internal interface IWebSessionView
{
    FrameworkElement HostElement { get; }   // WPF WebView2 컨트롤. 세션 수명 동안 하나, 재생성 금지. Dispose는 세션이 한다
    bool HasFocus { get; }                   // WPF 컨트롤의 GotFocus/LostFocus로 추적(아래 사전 시험 메모)
}

internal sealed class WebViewEnvironmentProvider   // 싱글턴: 사용자 데이터 폴더 하나, 환경 하나(지연 생성, UI 스레드)
{
    public string? RuntimeVersion();                 // GetAvailableBrowserVersionString(), 없으면 null(예외를 삼킨다)
    public Task<CoreWebView2Environment> GetAsync(); // CreateAsync(null, AppPaths.WebViewDataDirectory, options). AdditionalBrowserArguments 없음
    public bool TryClearSignIn();                    // 앱 안 세션이 없을 때 사용자 데이터 폴더 삭제, 잠겨 있으면 다음 시작 때 지우도록 표시
}

internal sealed class WebViewSession : IGoogleRemoteSession, IWebSessionView { /* 아래 규칙 */ }
internal static class WebViewPolicy { /* 순수: 탐색 판단, 권한 판단, 포커스 해제 키 판단 — 단위 테스트 대상 */ }
```

- `Connect`: 런타임이 없으면 Error(`WebViewRuntimeMissing`) → `EnsureCoreWebView2Async(공유 환경)` → 설정 → `Navigate(StartUrl)`. 실패하면 Error(`WebViewFailed`).
- 설정(탐색 전): `IsPasswordAutosaveEnabled = false`, `IsGeneralAutofillEnabled = false`, `AreBrowserAcceleratorKeysEnabled = false`, `AreDevToolsEnabled = false`(Debug에서만 켤 수 있음), `AreDefaultContextMenusEnabled = false`, `IsStatusBarEnabled = false`, `IsZoomControlEnabled = false`, `IsPinchZoomEnabled = false`, `IsSwipeNavigationEnabled = false`. `UserAgent`는 바꾸지 않는다.
- 탐색: `NavigationStarting`에서 `GoogleRemoteLink.Classify` → `Outside`면 `Cancel` + Error(`UnsupportedPage`), `SignInRejected`면 Error(`SignInBlocked`), `SignIn`이면 LoggingOn, 그 밖의 허용 페이지면 Connected. `SourceChanged`가 장치 세션이면 `DeviceUrl` 갱신. `NavigationCompleted`가 실패면(앱이 취소한 탐색 제외) Error(`NavigationFailed`, 상세는 `WebErrorStatus` 이름을 한국어 요약으로). `ProcessFailed` → Error(`WebViewFailed`).
- 권한: `PermissionRequested`에서 출처가 `https://remotedesktop.google.com`이고 종류가 `ClipboardRead`면 Allow, 나머지는 Deny(기본 묻기 창을 띄우지 않는다).
- 새 창: `NewWindowRequested`는 `Handled = true`, https면 `ISystemLauncher.OpenUrl`로 기본 브라우저에 연다. 다운로드(`DownloadStarting`)는 기본 동작(CRD 파일 전송). → **§9.6(m1, 2026-12-21)**: CRD 장치 링크면 기본 브라우저가 아니라 앱 안 새 탭(`IInAppSession.DeviceRequested`), 그 밖의 CRD 사이트 페이지는 열지 않음, Google 원격과 관계없는 https 페이지만 기본 브라우저다(판단은 순수 `WebViewPolicy.NewWindow`).
- 키: Ctrl+Alt+←/→면 `Handled = true`로 하고, 처리기가 끝난 뒤 `FocusReleased`를 Post로 보낸다. 나머지 키는 페이지(원격)로 간다.
- **사전 시험 메모(2026-12-19, [spikes/GR-S0-results.md](../spikes/GR-S0-results.md))**
  - WPF `WebView2` 컨트롤은 `CoreWebView2Controller`를 공개하지 않는다. 그래서 가속 키는 WPF `PreviewKeyDown`/`KeyDown`으로 받는다. 컨트롤이 `AcceleratorKeyPressed`를 이 이벤트로 올리고 Handled를 돌려받는다.
  - 포커스는 WPF `GotFocus`/`LostFocus`로 받는다.
  - 리플렉션으로 내부 컨트롤러에 접근하지 않는다.
  - about:blank로 숨기기, 패널 이동, 다른 창으로 이동, 원래 창으로 돌리기, 창 닫기를 했을 때 CoreWebView2·호스트 HWND가 그대로였다(selftest 5회). 실제 CRD 세션은 S0-3·S0-4에서 확정한다.
- `Disconnect`: about:blank → Disconnected. `Reconnect`: 저장된 장치 링크 → 마지막으로 잡은 링크 → 장치 목록 순. `CloseAsync`: about:blank → 컨트롤 Dispose(시간 초과는 짧게).
- 재부모화: SessionView를 옮기기만 한다. S0-3에서 실패한 경로(예: 다른 최상위 창)는 `SessionActionsViewModel`·`PaneView`가 막는다(B-2).
- 원격 화면 클릭으로 패널 활성: `WM_PARENTNOTIFY`가 오지 않으면(S0-4) 컨트롤 `GotFocus`로 그 세션의 패널을 활성으로 한다(포커스는 이미 그 세션에 있다).
- 테스트 스위치(Debug 전용): `REMOTEVIEW_TEST_GOOGLE_START=about:blank`면 시작 주소를 덮어써 Google에 접속하지 않고 호스팅·재부모화·불투명성을 UI 테스트한다.
- **3단계 구현 확정 (2026-12-20, rv-ui-dev — '앱 안 (실험)', GR-S0 전, §2.3 '변경')** — 위 이름은 그대로다. 계약에 없던 것과 바꾼 것은 아래와 같다.
  - **패키지**: `Microsoft.Web.WebView2` 1.0.4402.50(nuget.org 최신 안정판, 의존 패키지 없음, BSD 3-Clause 형식). 이 버전은 .NET 5+용 Wpf 어셈블리를 `lib_manual`의 `net5.0-windows10.0.17763.0` 판으로 참조시키고, 그 어셈블리는 `Microsoft.Windows.SDK.NET`·`WinRT.Runtime`을 참조한다. 메타데이터를 읽어 확인한 결과 그 참조는 `WebView2CompositionControl`·`GraphicsItemD3DImage`·`Direct3DHelper`에만 있고, 우리가 쓰는 HwndHost형 `WebView2`·`WebView2Base`에는 없다(그 두 SDK 어셈블리는 배포하지 않는다). App csproj의 두 타깃이 x64가 아닌 로더(arm64·x86)와 API 문서 XML을 출력에서 뺀다. 출력에 남는 것: Core 704KB · Wpf 87KB · WinForms 39KB(의존 매니페스트가 나열하므로 남김) · `runtimes\win-x64\native\WebView2Loader.dll` 195KB, 합계 약 1.03MB. (리뷰 반영) win-x64 RID 게시에서는 로더가 게시 루트에 하나만 들어간다 — 패키지 자체 타깃이 콘텐츠로 한 벌 더 넣던 것을 `WebView2NeverCopyLoaderDllToOutputDirectory=true`로 뺐다(RID 없는 빌드는 NuGet 런타임 자산이 `runtimes\win-x64\native`에 그대로 둔다).
  - **격리(D14)**: WebView2 형식은 `GoogleRemote`의 `WebView*` 형식(`WebViewControl`·`WebViewElement`·`WebViewEnvironmentProvider`·`WebViewRuntime`)에만 있다. `WebViewSession`·`WebViewPolicy`·`IWebViewControl`·`IWebSessionView`에는 WebView2 형식이 없다. 시작 때 만들어지는 `WebViewEnvironmentProvider`는 환경을 `Task<object>`로 들고, WebView2 호출은 인라인되지 않는 `WebViewRuntime`에만 있다. 팩터리는 컨트롤을 인라인되지 않는 `NewWebViewControl`에서 만든다. 확인: `ArchitectureTests.WebView2Types_StayInsideTheGoogleRemoteNamespace`(GoogleRemote 밖·ViewModel·A 세션 계열에 WebView2 형식 없음)와 UI `WebViewHostTests`(Debug 스위치 `REMOTEVIEW_TEST_ASSEMBLY_LOG=1`이 어셈블리 로드를 이름으로 로그에 남긴다 — 시작·RDP 세션·브라우저 창 세션 뒤 `Microsoft.Web.WebView2` 0줄, 앱 안 세션을 연 뒤 Core·Wpf).
  - **컨트롤 경계(계약 추가)**: `internal interface IWebViewControl : IDisposable` — `Element`(WPF 요소), `Source`, `InitializeAsync(WebViewOptions)`, `Navigate`, `Focus`, 이벤트 `NavigationStarting`·`SourceChanged`·`NavigationCompleted`·`ProcessFailed`·`PermissionRequested`·`NewWindowRequested`·`KeyDown`·`GotFocus`·`LostFocus`·`Lost`. 인수는 경계 자신의 형식(`WebView*EventArgs`, `WebViewPermission`, `WebViewProcessFailure`, `WebViewOptions`)이다. 실제 구현 `WebViewControl`(WPF WebView2 하위 클래스 `WebViewElement`), 테스트는 가짜(`FakeWebViewControl`). `WebViewSession`은 생성자에서 `Func<Guid, IWebViewControl>`로 세션 id를 넘겨 컨트롤을 하나 만든다.
  - **App 전용 계약(추가)**: `Sessions/IInAppSession : IGoogleRemoteSession` — `WebPageFailure? PageFailure`(NavigationFailed의 종류: Offline·NameNotResolved·CannotConnect·Timeout·ConnectionLost·Certificate·Authentication·Other, `Canceled`는 실패가 아님)와 `bool NeedsNewSession`. ViewModel은 이것만 본다(상태 화면 보조 문구, [다시 연결]). Core 계약은 그대로다.
  - **탐색(§5.7 그대로 + 확정)**: 앱이 연 about:blank는 기억해 두었다가 `WebViewPolicy.Navigation(uri, isAppPage)`가 `Classify` 전에 걸러 낸다(리뷰 반영 n1에서 '큐'가 '가장 최근 요청 하나 + 그 열기 번호'로 바뀌었다 — 아래 '리뷰 반영'). 페이지가 스스로 about:blank로 가면 Outside(취소·UnsupportedPage)다. 오류·끊김 상태에서도 허용 목록 밖은 취소하고, 끊는 중·끊김·닫는 중에는 앱 페이지 외의 모든 탐색을 취소한다. SignInRejected는 취소하지 않는다(Google의 안내 페이지가 숨은 채 남는다). `NavigationCompleted` 실패 중 `OperationCanceled`(다른 탐색이 대신했거나 멈춤)와 앱이 취소한 탐색은 실패가 아니다.
  - **장치 링크(GR-04)**: `SourceChanged`가 장치 세션이면 `DeviceUrl` = 정규화한 링크(쿼리·조각 없음), 장치 목록이면 `DeviceUrl` = null(연결 저장은 저장된 링크를 쓴다). 마지막에 잡은 링크는 따로 기억해 [다시 연결]이 '저장된 링크 → 잡은 링크 → 장치 목록' 순으로 쓴다.
  - **프로세스 실패**: 브라우저 프로세스 종료·페이지 렌더러 종료·응답 없음만 WebViewFailed다. GPU·유틸리티·iframe 렌더러 등은 로그만 남긴다(스스로 다시 뜬다). **브라우저 프로세스가 끝나면 컨트롤을 다시 쓸 수 없으므로** `NeedsNewSession` = true이고, 작업 공간의 [다시 연결]이 같은 탭 자리에 새 세션을 만든다(`SessionWorkspace.Reconnect`, 저장 연결이면 저장된 설정으로). 렌더러 실패는 같은 컨트롤로 다시 탐색한다.
  - **WPF WebView2의 '시작한 창' 문제(새로 찾음)**: WPF `WebView2`는 초기화가 끝날 때의 `Window.GetWindow(컨트롤)`을 기억하고, **그 창이 닫히면 브라우저를 닫는다**(창을 옮겨도 그대로). ~~분리 창 안에서 처음 시작하거나 다시 만들어진 세션은 그 분리 창이 닫힐 때 브라우저가 닫힌다(제약)~~ — **리뷰 반영 M1·M2로 없어졌다**: 모든 앱 안 브라우저는 앱의 보이지 않는 '시작 창'(`WebViewStartWindow`)에서 시작한다(아래 '리뷰 반영'). `Lost`는 그 시작 창이 닫힐 때(앱 종료)만 나는 안전망으로 남았다. 리플렉션으로 막지 않는다.
  - **닫기**: `CloseAsync`는 about:blank를 기다리되 `CloseNavigationTimeout`(1초, 주어진 시간이 더 짧으면 그것)까지만 기다리고, 컨트롤 Dispose는 UI 스레드의 다음 차례에 한다(컨트롤 자신의 이벤트 처리기 안에서 Dispose하지 않는다). `Disconnect`는 Disconnecting → about:blank → Disconnected이고, 2초(`DisconnectTimeout`) 안에 오지 않으면 페이지를 본다(리뷰 반영 m2 — 아래). 브라우저가 시작하는 중에 끊거나 닫으면 바로 끝난다(시작이 끝나도 탐색하지 않는다). (재리뷰 2회차 Nit) 컨트롤 Dispose가 예상 밖 예외를 내도 닫기는 `finally`에서 끝난다(`FinishClose`·`Dispose`) — 앱 종료는 모든 닫기를 기다리므로 멈추지 않는다. 예외는 삼키지 않는다(UI 스레드 처리기가 로그로 남긴다).
  - **설정(D10) 확정**: `WebViewPolicy.Options(devTools)` — 암호 자동 저장·자동 완성·브라우저 가속 키·기본 상황 메뉴·상태 표시줄·확대·핀치·스와이프 끔, DevTools는 Debug 전용 스위치 `REMOTEVIEW_TEST_DEVTOOLS=1`일 때만. UserAgent는 손대지 않는다(옵션 자체가 없다). 권한 결정은 `SavesInProfile = false`, 결정하지 않은 요청도 거부다.
  - **배경색**: `WebViewElement`가 `RV.Color.Surface`를 동적 리소스로 따라 `DefaultBackgroundColor`에 넣는다(초기화 전에 넣으므로 WPF 컨트롤이 그 색으로 브라우저를 만든다 — 흰 번쩍임 없음, 테마를 바꾸면 따라 바뀜). about:blank 페이지 자체는 Windows 색 구성(어두운 모드면 #121212)으로 그려진다(측정).
  - **포커스·키(사전 시험 메모 그대로)**: 컨트롤이 자기 컨트롤러의 GotFocus/LostFocus를 WPF `GotFocus`/`LostFocus`로 올리는 것을 어셈블리에서 확인했다. `PaneView`가 세션 영역의 `GotFocus` 중 웹 호스트에서 온 것을 받아 그 패널을 활성으로 한다(`WM_PARENTNOTIFY`가 오지 않아도). 가속 키는 컨트롤이 `AcceleratorKeyPressed`를 WPF `PreviewKeyDown`(키 = `KeyInterop.KeyFromVirtualKey`)으로 올리고 Handled를 돌려받는다 — 그리고 컨트롤 자신의 클래스 처리기가 그 키를 버블링 KeyDown으로 **다시 올려** 창의 KeyBinding이 실행되던 것을 리뷰 반영 B1에서 막았다(아래). UI 테스트가 실제 클릭(패널 활성)과 실제 Ctrl+Alt+←(사이드바 첫 버튼으로 포커스)를 about:blank에서 확인했다.
  - **로그인 정보 지우기(계약 변경)**: `TryClearSignIn(): bool` → `Services/IInAppSignIn.ClearAsync(): Task<InAppSignInClearResult>`(Cleared·AtNextStart·SessionsOpen, `WebViewEnvironmentProvider`가 구현). 앱 안 컨트롤이 하나라도 있으면 지우지 않는다. 브라우저 프로세스가 폴더를 놓을 때까지(BrowserProcessExited) 최대 5초 기다린 뒤, Chromium 잠금 파일(`EBWebView\lockfile`)이 있으면 **아무것도 지우지 않고** `<폴더>.delete-pending` 표시를 남긴다. 지우는 도중에 실패하면(다른 프로그램이 파일을 열고 있음) 그때까지 지운 것은 지워진 채로 표시를 남기고, 다음 시작(또는 다음 앱 안 세션) 때 나머지를 지운다(리뷰 반영 n5 — 예전 문구 '반쯤 지우지 않음'은 잠금 파일 경우에만 맞았다). 다음 시작 때 `StartPendingClear`가 백그라운드에서 지우고, 환경을 만들기 전에도 한 번 더 확인한다. 지운 뒤에는 다음 세션이 새 환경을 만든다.
  - **설정 모달**: `GoogleRemoteSettingsViewModel`에 `ISessionWorkspace`(새 멤버 `HasInAppSessions`, 닫는 중인 세션 포함)와 `IInAppSignIn`. 앱 안 세션이 열려 있으면 버튼이 흐리고 "앱 안 세션을 모두 닫은 뒤 지울 수 있습니다."(`Modal.Settings.GoogleRemote.ClearSignInBusy`). 누르면 확인(Danger [지우기]) → 결과를 설정 모달 푸터 완료 상태로("앱 안 로그인 정보를 지웠습니다" 체크 아이콘, 또는 "…다음에 시작할 때 지웁니다"), 다른 섹션으로 가면 지운다. 모달을 닫으면 작업 공간 구독을 푼다.
  - **'(실험)' 표시(2b에서 미룬 것)**: `GoogleRemoteFeatures.KindText(launch)` = "Google 원격 · {실행 방식 이름}" 하나로 목록 행·탭 툴팁·세션 작업 정보 카드가 "Google 원격 · 앱 안 (실험)"을 보인다. 편집기의 앱 안 설명은 "이 창의 탭 안에서 엽니다(실험 기능). …"다.
  - **테스트 스위치(Debug 전용, 시작 로그 Warning)**: `REMOTEVIEW_TEST_GOOGLE_START=about:blank|signin-blocked|navigation-failed|window-close|external-scheme`(그 밖의 값은 about:blank. `window-close`는 리뷰 반영 M2 — 첫 about:blank 뒤에 그 페이지가 스스로 `window.close()`를 부른다. `external-scheme`은 재리뷰 2회차 m7 확인용 — 첫 about:blank 뒤에 그 페이지 안의 iframe을 지어낸 `mailto:` 주소로 보낸다) — 모든 열기([다시 연결] 포함)가 about:blank이고 about:blank는 웹 클라이언트처럼 Connected다. `signin-blocked`·`navigation-failed`는 첫 about:blank 뒤에 `WebViewTestControl`이 가짜 최상위 탐색 이벤트만 세션에 보낸다(Google 거부 페이지 주소, 또는 장치 목록 주소 + 실패 Offline — 아무것도 불러오지 않는다). `REMOTEVIEW_TEST_ASSEMBLY_LOG=1`, `REMOTEVIEW_TEST_DEVTOOLS=1`, `REMOTEVIEW_TEST_WEBVIEW_HOLD=<해제 파일>`(재리뷰 2회차 m3 확인용 — 앱 안 브라우저의 시작이 WebView2가 브라우저를 만든 직후, 컨트롤이 아직 '시작 중'일 때 해제 파일이 생길 때까지(최대 2분) 멈춘다. `WebViewControl`의 Debug 전용 코드). 런타임 없음은 기존 `REMOTEVIEW_TEST_COMPONENTS=missing:WebView2Runtime`을 `WebViewEnvironmentProvider.RuntimeVersion()`도 따른다.
  - S0-3에서 실패한 동작은 아직 없으므로 막은 동작이 없다(분리 창 허용). S0 결과에 따라 §2.3 표대로 고친다.
  - 테스트: App `WebViewPolicyTests`(10개, 사례 46)·`WebViewSessionTests`(가짜 컨트롤, 32개)·`WebViewEnvironmentProviderTests`·`SettingsGoogleRemoteTests`(`ClearSignIn_DisabledWhileAnInAppSessionIsOpen` 외 3, 1개를 새 계약으로)·`SessionWorkspaceGoogleRemoteTests`(2)·`SessionViewModelGoogleRemoteTests`(페이지 실패 8)·`GoogleRemoteSessionFactoryTests.InApp_IsAWebViewSession_OverItsOwnControl`·`ArchitectureTests`(2)·`InAppTestSwitchTests`(2)·`GoogleRemoteFeaturesTests.ThisBuild_HasExperimentalInAppSessions`. UI `WebViewHostTests` 3개(라이트·다크).
- **리뷰 반영 (2026-12-20, rv-ui-dev — GR 3단계 리뷰 Blocker 1·Major 4·Minor 10·Nit 8)** — 리뷰어가 NuGet 캐시의 `Microsoft.Web.WebView2` 1.0.4402.50 IL로 확인한 WPF 컨트롤 동작을 이번에 다시 디컴파일해 확인했다(`WebView2.OnPreviewKeyDown`, `WebView2Base.Init`·`Uninitialize`·`CoreWebView2_WindowCloseRequested`).
  - (B1) **페이지의 키는 페이지 것이다.** WPF 컨트롤은 `AcceleratorKeyPressed`를 PreviewKeyDown(internal `WebView2KeyEventArgs`)으로 올린 뒤, 클래스 처리기 `WebView2.OnPreviewKeyDown`이 같은 인수를 `KeyDownEvent`로 바꿔 버블링 KeyDown을 다시 올린다(`AreBrowserAcceleratorKeysEnabled`와 무관). 그래서 창의 KeyBinding(Ctrl+W·Ctrl+Tab·Ctrl+K/N/Q/L/,/.·F11)이 실행되어 Ctrl+W가 앱 안 탭(과 CRD 세션)을 닫았다. `WebViewElement`가 `OnPreviewKeyDown`·`OnPreviewKeyUp`을 **base 없이** 재정의한다(UIElement의 기본 구현은 비어 있어 잃는 것이 없다). 인스턴스 처리기(`WebViewControl`)는 그대로 키를 받으므로 Ctrl+Alt+←/→는 지금처럼 잡히고, 나머지는 Handled=false로 페이지에 간다. 창 수준 PreviewKeyDown 처리기는 앱에 없고 WPF-UI의 FluentWindow·TitleBar에도 없음을 디컴파일로 확인했다. 입력 바인딩(CommandManager)은 KeyDown에서만 돈다. UI 테스트: 페이지를 클릭한 뒤 Ctrl+W·Ctrl+Tab·Ctrl+K → 탭·제목 그대로, 모달 없음, 이어서 Ctrl+Alt+← → 사이드바(수정을 되돌리면 이 테스트가 실패함을 확인했다).
  - (M1·M2) **(A)안 채택 — 앱 수명의 숨은 '시작 창'.** `GoogleRemote/WebViewStartWindow`(앱에 하나, `WebViewEnvironmentProvider.StartWindow()`가 첫 사용 때 UI 스레드에서 만듦): `ShowInTaskbar=false`, `ShowActivated=false`, 테두리 없음의 `Window`. `WebViewControl.StartAsync`가 `EnsureCoreWebView2Async` 동안 WPF 컨트롤을 이 창에 두었다가, 끝나면 고정 컨테이너 `WebViewFrame`(`Element`, Border + Pane 자동화 피어 — `Session.WebHost`·접근성 이름은 여기에 붙는다)으로 옮긴다. 그래서 WPF가 기억하는 `_parentWindow`는 언제나 이 창이다.
    - 이 창의 `Closing`은 항상 취소한다. 페이지의 `window.close()`(→ `_parentWindow.Close()`)는 아무것도 닫지 않는다(로그 "the page asked to close its window; nothing closes"). 일반 `HwndSource`가 아니라 `Window`여야 한다 — 기억한 창이 없으면 WPF가 지금 컨트롤이 있는 창을 닫는다.
    - **실험 결과(저장소 밖 임시 WPF 앱, about:blank만, 2026-12-20)**: ① 한 번도 보이지 않은 창(`EnsureHandle`만)은 시각 트리가 연결되지 않아(`PresentationSource` 없음, Visibility=Collapsed라 측정도 없음) HwndHost `BuildWindowCore`가 불리지 않고 초기화가 15초 안에 끝나지 않았다. `Visibility=Hidden`도 같았다. ② **DWM으로 가린(`DWMWA_CLOAK`) 뒤 활성화 없이 한 번 `Show()`하고 바로 `Hide()`** 하면 루트 시각이 연결된 채 남아, 그 뒤 숨은 창에 넣은 컨트롤도 곧바로 `BuildWindowCore`가 불리고 초기화가 약 0.4초에 끝났다(두 번째 컨트롤도 같음). ③ 메인 창으로 옮긴 뒤 핸들 재생성 없음(생성 1·파괴 0), 크기(`innerWidth` = 배치 폭)·렌더링(가운데 픽셀이 페이지 색)·포커스(`GotFocus`, `document.hasFocus()`)·`devicePixelRatio`가 맞았다. ④ UI 자동화는 숨은 창을 최상위 창으로 나열하지 않는다(UI 테스트의 창 찾기에 영향 없음). ⑤ 다른 최상위 창으로 옮겼다가 그 창을 닫아도 페이지가 산다. ⑥ `window.close()` → 시작 창 Closing(취소)만, 메인 창은 그대로. ⑦ 앱 종료(`ShutdownMode=OnMainWindowClose`)에서 WPF는 취소를 무시하고 시작 창을 닫았고(Closing → Closed) 종료 코드 0. 앱에서도 UI 테스트 전부가 종료 코드 0으로 끝난다.
    - ~~시작 창은 메인 창 위치(가려져 그려지지 않음)에 만들어 브라우저가 그 모니터 배율로 시작한다~~ — 위치를 처음 한 번만 정해, 메인 창을 배율이 다른 모니터로 옮긴 뒤 연 세션은 첫 모니터 배율로 만들어진 뒤 옮겨졌다(WPF WebView2에는 배율 처리가 없다). **(재리뷰 2회차 m3)** 브라우저를 시작할 때마다(`WebViewStartWindow.Hold(컨트롤, 대상 창)`) 숨은 시작 창을 **대상 창 자리로** 옮긴 뒤 초기화한다. 대상 창은 그 세션의 프레임이 있는 창(`Window.GetWindow(WebViewFrame)` — 메인 창이나 분리 창), 없으면 지금의 메인 창이다. 물리 픽셀 그대로 옮긴다(`GetWindowRect` → `SetWindowPos`, 위치·크기만 — WPF의 Left/Top은 이 창의 배율로 환산되므로 쓰지 않는다). 숨은 채(가림)라 보이지 않는다. 대상 창이 최소화돼 있으면 옮기지 않는다. 여럿이 동시에 시작하면 마지막 대상이 이긴다(거의 늘 같은 창). 로그 "The in-app browsers' start window is over the {MainWindow|FloatingSessionWindow} ({대상 배율} %; start window {시작 창 배율} %)". **숨은 창을 옮길 때 Windows·WPF가 그 창의 배율을 바꾸는지는 이 PC(두 모니터 모두 100%)에서 확인하지 못했다** — QA-41 5c·QA-17 5(로그의 두 배율이 다르면 숨은 창의 배율이 따라가지 않은 것: 그때는 가린 채 보였다가 숨기는 방식을 검토). UI 테스트는 메인 창에서 연 세션이 MainWindow 위, 분리 창에서 다시 만든 세션이 FloatingSessionWindow 위에서 시작했음을 로그로 본다.
    - (재리뷰 2회차 Nit) DWM 가림(`DWMWA_CLOAK`)이 실패하면 한 번 보였다 숨기는 동안 창을 화면 밖(-32000, 1×1)에 둔다(그 뒤 옮길 때는 숨어 있다). 앱 종료 때 시작 창 Closing은 Debug "closes with the app"만 남기고, "asked to close; it stays open"(Information)은 앱이 끝나지 않을 때(메인 창이 살아 있을 때)만 남긴다 — 전에는 종료 때마다 사실과 다른 줄이 남았다.
    - `Lost`는 시작 창이 닫힐 때(앱 종료)만 나는 안전망으로 남았다. (n2) 닫는 중에 `Lost`가 오면 about:blank를 기다리지 않고 바로 정리하고, `HasFocus`를 false로 되돌린다(브라우저 프로세스 종료도 같다).
    - '알려진 제약'(분리 창에서 처음 시작한 세션)은 없어졌다. DESIGN-SYSTEM §2.6·TESTING QA-41·ARCHITECTURE §5A·spikes/GR-S0-results.md §4를 고쳤다. UI 테스트: 분리 → 그 창의 ⋯ '연결 편집'(새 링크) → [연결 끊기] → [다시 연결](새 세션이 분리 창에) → 합치기 → 세션 '연결됨', `Lost`·실패 로그 없음, 호스트 생성 2·파괴 1(교체된 첫 세션 것). `window-close` 스위치 → 시작 창만 거절 로그, 종료 확인 없음, 탭·연결 그대로.
  - (M3) **새 창**: 경계 인수 `WebViewNewWindowRequestedEventArgs.IsUserInitiated`(계약 추가). 순수 함수 `WebViewPolicy.ExternalOpen(uri, isUserInitiated, now, lastOpened) → WebViewExternalOpen(Target, Refusal)`: https가 아니면 `NotHttps`, 사용자 동작이 아니면 `NotUserInitiated`, 세션이 마지막으로 연 지 `ExternalOpenInterval`(2초) 안이면 `TooSoon`(시계가 뒤로 가면 막지 않음). 세션은 버린 요청의 첫 번째만 이유와 함께 한 줄, 나머지는 세기만 하고 다음에 열 때(또는 닫을 때) 개수를 남긴다(주소 없음). `NewWindowTarget`은 없앴다. → §9.6 m1: 같은 규칙(https·사용자 동작·2초)이 새 창의 CRD 장치(앱 안 새 탭)에도 걸린다. 새 창의 행선지는 `WebViewPolicy.NewWindow`가 먼저 가른다.
  - (M4) **해제가 중간에 멈추지 않는다.** 닫힌 브라우저에서 처리기를 떼면 예외가 날 수 있다(0x8007139F → InvalidOperationException, 또는 COMException). `WebViewControl.Teardown(떼기 목록, 마무리, 실패)`: 하나씩 try/catch(두 예외만)로 떼고 **`finally`에서** WPF 컨트롤 Dispose와 `ControlDisposed()`를 부른다(그 밖의 예외도 마무리 뒤 다시 던짐). 그래서 [로그인 정보 지우기]가 '세션 열림'으로 남지 않는다.
  - (재리뷰 Major·Minor는 §5.6 '재리뷰 반영'.)
  - (m1) 연결된(Connected) 웹 클라이언트에서 `IsUserInitiated && !IsRedirected`인 허용 목록 밖 탐색은 취소하고 `ExternalOpen`(M3 빈도 제한 포함)으로 기본 브라우저에 연 뒤 **세션을 유지한다**(https가 아니면 열지 않고 유지). 경계 인수 `WebViewNavigationStartingEventArgs`에 `IsUserInitiated`·`IsRedirected`(계약 추가). 로그인 중(LoggingOn)에 Google 밖으로 가는 것(회사 SSO), 스크립트·리디렉트로 밖으로 가는 것은 지금처럼 UnsupportedPage다('로그인 방식' 문구가 맞는 경우). 오류·끊김으로 바뀌어 상태 화면이 나올 때 페이지에 포커스가 있었으면 `SessionView`가 상태 화면의 첫 버튼으로 포커스를 옮긴다(숨은 페이지가 키를 받지 않게). 허용 목록(`*.google.com`)을 좁히는 일은 S0-1 기록 뒤 Core `GoogleRemoteLink`에서 한다(보류). (재리뷰 2회차 Nit) 브라우저 프로세스가 끝나거나 WPF가 컨트롤을 닫으면 세션은 오류 상태를 **먼저** 올리고 그 뒤에 `HasFocus`를 false로 한다 — 전에는 순서가 반대라 이때 포커스 이동이 빠졌다(`WebViewSessionTests.BrowserEnded_TheErrorComesWhileThePageStillHasTheFocus`). 포커스 이동 자체는 QA-41 4a(입력 중 오류 — 앱 안 브라우저 프로세스를 끝냄)로 본다.
  - (m2) [연결 끊기]의 2초가 지나면 **페이지를 본다**: 앱의 about:blank가 이미 출발했거나 `Source`가 about:blank이거나 읽을 수 없으면 Disconnected. 아직 원래 페이지면(beforeunload에서 '머무르기', 또는 놓지 않음) 끊기 전 상태가 **Connected·LoggingOn일 때만** 그 상태와 연결 시각으로 되돌리고 Warning을 남긴다. 그 요청은 같은 열기 동안 남아 있어, 페이지가 나중에 떠나면(사용자가 '나가기') 그 about:blank가 세션을 끝낸다. QA-41에 '세션 중 연결 끊기' 단계를 넣었다. **(재리뷰 2회차 m2)** 끊기 전이 Connecting이었으면(예: 연결된 페이지에서 [다시 연결] 직후 진행 화면의 [취소]) 되돌리지 않고 Disconnected로 끝낸다(Warning "…while connecting; the session ends"). 진행 화면이 호스트를 숨겨 페이지가 묻는 창에 답할 수 없으므로, Connecting으로 되돌리면 [취소] → 보이지 않는 '나가시겠습니까?' → 2초 → Connecting이 끝없이 반복됐다(빠져나가려면 탭을 닫아야 했다). 요청은 그 열기 동안 남아, 페이지가 나중에 떠나면 앱의 about:blank로 간다(취소하지 않음, 상태는 Disconnected 그대로). `WebViewSessionTests.Disconnect_WhileConnecting_ThePageStays_TheSessionEnds`·`Disconnect_DuringTheSignIn_ThePageStays_TheSignInGoesOn`, QA-41 5b·5d.
  - (m3) 브라우저를 만드는 중(`EnsureCoreWebView2Async` 진행 중)에 Dispose하면 WPF 컨트롤 Dispose와 `ControlDisposed()`를 **시작이 끝날 때까지** 미룬다(`StartAsync`의 `finally`, UI 컨텍스트). 그전에 Dispose하면 컨트롤러가 만들어진 뒤 아무도 닫지 않아 브라우저가 사용자 데이터 폴더를 쥔 채 남았다. **(재리뷰 2회차 — 확인 수단)** UI `WebViewHostTests.ClosedWhileItsBrowserStarts_LeavesNoBrowser_AndTheSignInCanBeCleared`: Debug 스위치 `REMOTEVIEW_TEST_WEBVIEW_HOLD`로 시작을 멈춰 둔 채 탭을 닫는다 → "still starting" 로그, 해제 전 "WebView2 control disposed" 0 → 해제 뒤 1, "The in-app browser process exited" 1, "WebView2 browser ready" 0 → 설정의 [로그인 정보 지우기]가 켜지고 지운다(지움 또는 다음 시작 때). WebView2 자체의 생성은 멈출 수 없어 그 **직후**(컨트롤은 아직 '시작 중')를 멈춘다 — 컨트롤의 미루기 경로와 정리는 같지만, WebView2 내부의 정확한 경합(컨트롤러가 생기기 전 Dispose)을 재현하지는 않는다.
  - (m4) [로그인 정보 지우기]가 진행 중이면(`_clearing`) 새 환경(`GetAsync`·`CreateAsync`)은 그 삭제가 끝난 뒤에 만든다(반쯤 지운 폴더나 지워지는 폴더 위에 환경을 만들지 않는다). 브라우저 프로세스를 기다리는 동안 세션이 열리면 지우지 않고 `SessionsOpen`이다. 지운 뒤 `_controls`를 다시 확인해 로그에 남긴다. 단위 테스트는 환경 생성을 대신하는 internal 생성자 인수로 순서를 확인한다(WebView2를 띄우지 않음).
  - (m5) **지우는 대상 방어**: `Inspect(폴더, AppPaths.WebViewFolderName, 보호 폴더)` — 마지막 폴더 이름이 `WebView2`이고 드라이브 루트가 아니며 사용자 프로필·알려진 폴더(시스템·사용자)가 그 폴더이거나 그 안에 있지 않을 때만, 재분석 지점(접합점·링크)이 아니고, 앱의 표식 파일 `remoteview.owner`가 있을 때만 지운다. ~~이전 빌드가 만든 폴더(표식 없음)는 WebView2 자신의 `EBWebView`만 들어 있으면 앱 것으로 보고 다음 사용 때 표식을 붙인다~~ — **(재리뷰 2회차 m5) 없앴다.** `EBWebView`만 있는 모양은 **모든** WebView2 사용자 데이터 폴더의 모양이라, `REMOTEVIEW_DATA_DIR`(또는 포터블 `data`)가 다른 앱이 `WebView2\EBWebView`를 두는 곳을 가리키면 [로그인 정보 지우기]가 그 앱의 프로필을 지웠고, 앱 안 세션을 한 번 열면 표식이 붙어 그 폴더가 영구히 '앱 것'이 됐다. 앱 안 기능은 출시된 적이 없어 표식 없는 앱 폴더는 개발 빌드만 만들었으므로 인정 규칙 없이 간다. 이제 표식이 없으면 빈 폴더(`Empty`, 지워도 잃는 것 없음)만 빼고 내용이 무엇이든 `NotOurs`다. 결과 `InAppSignInClearResult.NotDeleted`(계약 추가) → 설정 푸터 "앱이 만든 폴더가 아니어서(링크 등) 로그인 정보를 지우지 않았습니다"(성공 표시 없음, 안내), 다음 시작의 삭제 표시도 지운다. 환경을 만들 때 `WEBVIEW2_USER_DATA_FOLDER`·`WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS`·`WEBVIEW2_BROWSER_EXECUTABLE_FOLDER`·채널·디버거 변수가 있으면 **이름만** Warning으로 남긴다(값에는 경로·인수가 있다).
    - **표식 쓰기(재리뷰 2회차 m5)**: 환경을 만들 때(`CreateAsync`) 폴더가 없으면 만들고, 앱이 방금 만든 폴더나 빈 폴더(`Empty`)에만 표식을 쓴다. 이미 내용이 있는데 표식이 없는 폴더(다른 앱의 프로필, 개발 빌드가 남긴 폴더)와 링크는 **그대로 쓰되 앱 것으로 만들지 않는다**: 앱 안 세션은 동작하고, 표식을 쓰지 않으므로 [로그인 정보 지우기]는 `NotDeleted`로 아무것도 지우지 않으며, Warning "…not the app's own ({판정}): the in-app sessions use it as it is, and clearing the sign-in never deletes it"(경로 없음). 앱 안 세션을 막지 않은 이유: 막으면 그런 위치를 가리킨 사용자는 앱 안 방식을 전혀 못 쓰는데, 위험한 것은 지우기뿐이다. 개발 빌드가 만든 폴더라면 앱을 닫고 직접 지우면 다음 세션이 새로 만들고 표식을 쓴다(QA-41 준비).
    - **표식은 마지막에 지운다(재리뷰 2회차 m5)**: 지울 때 표식 밖의 항목을 먼저 지우고(실패해도 나머지를 계속 지움) 모두 지워졌을 때만 표식과 폴더를 지운다. 도중에 실패하면(다른 프로그램이 파일을 열고 있음) 표식이 남아 다음 시작 때도 앱 폴더로 알아보고 나머지를 지운다 — `Directory.Delete(재귀)`는 실패해도 계속 지우므로 표식까지 지워, 인정 규칙만 없애면 반쯤 지운 폴더가 영구히 `NotOurs`가 됐을 것이다.
    - 테스트: `WebViewEnvironmentProviderTests.AnotherAppsProfileWhereTheDataFolderPoints_IsNeverMarkedNorDeleted`(`AppPaths.Resolve`의 `REMOTEVIEW_DATA_DIR` 위치에 `EBWebView`만 → NotOurs, 환경을 만들어도 표식 없음·Warning, 지우기 NotDeleted, 다음 시작에도 그대로), `TheAppMarks_OnlyAFolderItMade_OrAnEmptyOne`(새 폴더·빈 폴더는 표식, 내용(파일 또는 `EBWebView`)이 있는 폴더는 표식 없음·NotDeleted), `ClearAsync_AFileInUse_DeletesItAtTheNextStart`(도중 실패 → 지울 수 있는 것은 지움, 표식 남음, 판정 Ours, 다음 삭제로 끝), `Inspect_TellsTheAppsFolderApart`(`EBWebView`만 → NotOurs).
  - (m6) `OnNavigationStarting`은 `WebViewControl.ShouldCancel(읽기, 판단, …)`로 판단한다 — 인수 읽기나 세션의 판단이 예외를 내면 **취소**(fail-closed)하고 형식 이름만 Error로 남긴다.
  - (m7) `CoreWebView2.LaunchingExternalUriScheme`을 구독해 모두 취소한다(iframe 포함, 묻는 창 없음, 로그는 스킴만). 이 이벤트가 없는 오래된 런타임이면 Info 한 줄(그 런타임이 스스로 묻는다). 최상위 탐색은 그보다 먼저 세션의 `NavigationStarting`이 허용 목록 밖으로 막으므로, 이 처리기가 실제로 막는 것은 iframe(과 세션이 보지 않는 탐색)이다. **(재리뷰 2회차 — 확인 수단)** UI `WebViewHostTests.AFrameAsksToOpenAnotherApp_ItIsRefused`: Debug 스위치 값 `REMOTEVIEW_TEST_GOOGLE_START=external-scheme`이 첫 about:blank 뒤 그 페이지에 iframe을 만들어 `mailto:rv-test@example.invalid`로 보낸다(Debug 전용 `WebViewControl.RunTestScriptAsync`, Google·메일 앱에 닿지 않음) → 거부 로그 "a page asked to open another app (mailto:); refused" 정확히 1줄, "cannot refuse"·"could not be refused" 0줄, 세션 '연결됨'·탭 그대로, 로그에 주소 없음. 처리기가 빠지면 WebView2 기본 동작(묻는 창)이 되고 거부 로그가 없어 실패한다.
  - (n1) 앱 about:blank 요청은 '가장 최근 요청 하나 + 열기 번호'다. 도착하면, 새로 열 때, 기다림이 끝났을 때 잊는다(m2의 '머무른' 경우만 그 열기 동안 남긴다). 그래서 앞선 열기의 요청이 다음 열기에서 페이지 자신의 about:blank를 앱 페이지로 잘못 알아보지 않는다.
  - (n4) `ArchitectureTests.UsedTypes`가 인터페이스·이벤트·제네릭 인수·배열/참조 요소 형식도 본다(`Task<CoreWebView2Environment>` 같은 것도 걸린다).
  - (n7) 런타임 없음 화면에 [다시 연결](보조)을 둔다(런타임을 설치하고 돌아와 탭에서 다시 시도). 버튼 넷이 상태 화면 최대 폭 440을 넘어 양 끝이 잘리던 것은, 440을 문구에만 적용하고 버튼 줄은 한 줄로 두어 고쳤다(DESIGN-SYSTEM §2.3).
  - (n8) `IsWebMessageEnabled`·`AreHostObjectsAllowed` = false(`WebViewOptions.WebMessages`·`HostObjects`).
  - (테스터 Nit) Debug에서 DevTools 스위치가 켜져 있으면 페이지의 F12로 `OpenDevToolsWindow`(키 콜백 뒤 디스패처로). Release에는 그 코드가 없다.
  - (n3) `RenderProcessUnresponsive`는 QA-41 관찰 뒤로 미룬다(지금처럼 WebViewFailed).
  - 테스트: App `WebViewPolicyTests`(+`ExternalOpen` 3, `Teardown` 2, `NavigationDecision_IsFailClosed`, `WebView2Calls_AreNeverInlined` — `GoogleRemoteSessionFactory.NewWebViewControl`·`WebViewRuntime.*`의 `NoInlining` 리플렉션), `WebViewSessionTests`(새 창 빈도·사용자 동작, 사용자가 누른 밖 링크, 클릭 없는/로그인 중 밖 페이지, 같은 NavigationId 리디렉트 취소와 그 실패 완료 무시 — 가짜 컨트롤 `Redirect`, 끊기 시간 초과 두 경우, 앞선 열기 요청 잊기, 닫는 중 Lost), `WebViewEnvironmentProviderTests`(남의 폴더·접합점·`Inspect`·`IsDeletablePlace` 9·환경 변수 이름·삭제 중 새 환경), `SettingsGoogleRemoteTests`(`NotDeleted`), `SessionViewModelGoogleRemoteTests`(런타임 없음 [다시 연결]), `ArchitectureTests.UsedTypes_SeeGenericArgumentsAndElementTypes`. UI `WebViewHostTests` 8개(B1 키, 소유 표식·시작 창 로그, 런타임 없음 [다시 연결], `SessionRecreatedInADetachedWindow_SurvivesThatWindowClosing`, `PageCallsWindowClose_NothingCloses`).
- **사용자 결정 반영 (2026-12-21, rv-ui-dev) — 앱 안 오류는 앱 안에서 다시 시도한다**
  - 배경: 사용자가 게시본 앱의 '앱 안 (실험)'으로 개인 계정 로그인을 했다. Google은 로그인을 막지 않았다. 그 직후 로그인 쿠키를 설정하는 `accounts.youtube.com`으로 최상위 탐색이 일어났고, 앱이 그것을 막아 '허용 밖 페이지' 화면을 띄웠다. 그 화면은 [브라우저로 열기]를 주 버튼으로 보였다([spikes/GR-S0-results.md](../spikes/GR-S0-results.md) §3.1). 사용자 결정(PROGRESS 2026-12-21): 앱 안 방식은 브라우저로 유도하지 않는다. 앱 안 문제는 앱 안에서 다시 시도하는 것을 주 동작으로 하고, [브라우저로 열기]는 보조 선택지로만 둔다.
  - 허용 호스트: `accounts.youtube.com`(정확히 이 호스트)을 SignIn으로 분류한다(Core `GoogleRemoteLink.Classify`, §5.2 표). 앱 안 세션에서는 로그인 중(LoggingOn)으로 보인다.
  - **버튼 규칙**(`SessionViewModel`, 굵게 = 주 버튼 = 강조색·첫 포커스)

    | 문제 | 버튼 |
    | --- | --- |
    | `WebViewRuntimeMissing` | **[구성 요소 확인]** [다시 연결] ~~[브라우저로 열기]~~ [닫기] — 런타임이 없으면 다시 시도해도 열리지 않으므로 그대로 |
    | `SignInBlocked` | **[다시 연결]** ~~[브라우저로 열기]~~ [연결 편집](저장 연결) [닫기] |
    | `UnsupportedPage` | **[다시 연결]** ~~[브라우저로 열기]~~ [닫기] |
    | `NavigationFailed` | **[다시 연결]** [닫기] (그대로) |
    | `WebViewFailed` | **[다시 연결]** ~~[브라우저로 열기]~~ [닫기] (그대로) |

    (§9.6 n4, 2026-12-21: 상태 화면의 [브라우저로 열기]를 모두 없앴다 — 바깥 창은 세션 작업의 '브라우저로 열기'로만 연다.)

    - `ShowsReconnect`: 오류 화면이면 문제와 상관없이 true다. 전에는 `SignInBlocked`·`UnsupportedPage`에서 숨겼다.
    - `IsReconnectPrimary`: 규칙은 그대로(`IsEnded && !ShowsComponents`)다. 이제 위 두 문제에서도 true다.
    - `IsOpenInBrowserPrimary`는 없앴다. 상태 화면의 [브라우저로 열기]는 늘 `RV.Button.Secondary`다(소스 테스트 `SessionStatusButtonTests`가 고정한다). `ShowsOpenInBrowser`(어느 문제에서 보이는지)와 세션 작업 모달의 '브라우저로 열기'는 그대로다. → §9.6 n4: 상태 화면의 버튼과 `ShowsOpenInBrowser`도 없앴다(세션 작업 모달의 '브라우저로 열기'만 남는다).
    - 버튼 순서와 첫 포커스 규칙([닫기]를 뺀 첫 버튼)은 그대로다. 그래서 첫 포커스는 주 버튼이 받는다.
  - **계약 추가** `IInAppSession.RefusedHost : string?`: `UnsupportedPage`일 때 막은 페이지의 호스트다. 값은 ASCII(`Uri.IdnHost`, 국제 도메인은 퓨니코드)이고 http·https 주소일 때만 있다. https면 호스트 이름만이다. http면 앞에 `http://`를 붙인다. 앱은 https만 연다. 그래서 `http://remotedesktop.google.com`을 막았을 때 이름만 보이면, 앱이 `remotedesktop.google.com`까지 열지 않는다고 잘못 읽힌다. 포트·사용자 이름·경로·쿼리·조각은 들어가지 않는다. 그 밖(about:blank·data:·javascript:·file:·읽을 수 없는 주소)과 다른 문제에서는 null이다. (§9.6 n6) https 주소인데 포트·사용자 이름을 뺀 같은 주소가 허용 목록 안이면(앱이 여는 호스트가 포트·사용자 이름 때문에 막힌 경우) 이름을 보이면 그 호스트를 열지 않는다고 잘못 읽히므로 null이다(일반 문구). 순수 함수 `WebViewPolicy.RefusedHost(uri)`가 만든다. `WebViewSession`은 막을 때 이 값을 넣고, 다시 열기·[연결 끊기]·다른 문제에서 지운다. ViewModel은 주소를 보지 않고 이 호스트만 본다(로그의 호스트와 같은 값).
  - **문구**(DESIGN-SYSTEM §2.6 표)
    - 허용 밖 페이지 제목: "앱 안 브라우저가 이 페이지로 이동하지 않았습니다". 전의 "이 로그인 방식은 앱 안에서 쓸 수 없습니다"는 사실과 달랐다(개인 계정 로그인 자체는 됐다). → §9.6 n4: "앱 안에서 이 페이지로 이동하지 않았습니다"(오류 화면 문구가 브라우저를 말하지 않게). 앱 안 브라우저 오류 제목도 "앱 안 화면에 문제가 생겼습니다"로 바꿨다.
    - 허용 밖 페이지 상세: "{호스트} 페이지는 앱 안에서 열지 않습니다. [다시 연결]을 누르면 앱 안에서 다시 엽니다." 호스트가 없으면 "앱 안에서는 Google 페이지만 엽니다. [다시 연결]을 누르면 앱 안에서 다시 엽니다."
    - 로그인 차단 상세: "Google 보안 정책 때문에 앱 안에서 이 계정으로 로그인하지 못했습니다. [다시 연결]을 누르면 앱 안에서 다시 엽니다."
    - 런타임 없음 상세: "필요한 구성 요소에서 설치 페이지를 열 수 있습니다. 설치한 뒤 [다시 연결]을 누르면 앱 안에서 엽니다."
    - 다시 연결하면 로그인 쿠키가 이미 저장돼 장치 목록으로 바로 갈 가능성이 크다. 다만 문구는 그렇게 단정하지 않는다.
  - [다시 연결]의 동작은 그대로다. 같은 컨트롤로 저장된 링크 → 잡은 링크 → 장치 목록 순으로 다시 연다. 브라우저 프로세스가 끝난 경우만 같은 자리에 새 세션을 만든다.
  - 그 밖의 앱 안 문구(편집기·설정의 앱 안 설명, 구성 요소 모달)는 브라우저 창을 권하지 않음을 확인했다. 구성 요소 모달 푸터의 "브라우저 창: Edge로 엽니다"는 브라우저 창 방식의 상태 요약이라 그대로 둔다.
  - 테스트: Core `GoogleRemoteLinkTests.Classify_SignInCookieHost_IsSignIn_OnlyThatExactHost`. App `SessionViewModelGoogleRemoteTests.Problem_SelectsTitleDetailAndButtons`(열을 `reconnectPrimary`로 바꿈 — 문제마다 보이는 버튼과 주 버튼, 주 버튼은 정확히 하나), `InAppProblems_HaveTheirSecondaryText`(새 문구, 어느 것도 '브라우저'를 말하지 않음), `UnsupportedPage_NamesTheRefusedHostOnly`(실제 `WebViewSession` + 가짜 컨트롤: 상세에 호스트만 — 스킴·사용자 정보·포트·경로·쿼리·조각 없음), `InAppProblem_Reconnect_OpensAgainInTheApp`(같은 탭·같은 앱 안 세션, 브라우저 창 세션을 만들지 않음), `SavedConnection_EditOnlyForARefusedSignIn`(+[다시 연결]이 주 버튼). `SessionStatusButtonTests.OpenInBrowser_IsNeverTheAccentButton`(XAML — §9.6 n4로 버튼이 없어져 `StatusScreen_HasNoOpenInBrowser_AndReconnectFollowsTheViewModel`이 되었다), `WebViewPolicyTests.RefusedHost_IsTheHostNameOnly`, `WebViewSessionTests.Navigation_OutsideTheAllowList_IsCancelled`(+`RefusedHost`), `RefusedHost_IsForgottenWhenTheSessionOpensAgain`, `SignInCookieHost_IsPartOfTheSignIn`. UI `WebViewHostTests`의 로그인 차단·런타임 없음 단언을 새 규칙과 문구로 바꿨다(사용자가 PC를 쓰는 중이라 이번에는 돌리지 않음 — 미검증).

### 5.8 App — 관리 UI (2a·2b단계 — 실행 방식·브라우저 선택·실험 표시는 §9로 없어졌다)

- `ISystemLauncher.OpenUrl(Uri url) : bool` — https만, `UseShellExecute = true`. 실패하면 로그 후 false(호출한 쪽이 오류 안내와 주소 복사를 보인다).
- `Services.IClipboardText { string? TryGetText(); }`(뷰 구현 `ClipboardText`, 예외는 삼키고 null). 편집기·빠른 연결이 열릴 때 한 번 읽고 `GoogleRemoteLink.TryNormalizeDeviceUrl`이 통과할 때만 제안한다. 내용은 로그에 남기지 않는다.
- `ComponentsViewModel`(S, `Modal.Components`): 행 = 구성 요소별 상태·버전·용도·[다운로드 페이지](없을 때). [다시 확인]은 백그라운드에서 다시 감지한다. WebView2 행은 (B)를 넣었을 때만.
- `ConnectionEditorViewModel`: `Protocol`(새 연결에서만 바꿀 수 있음), `DeviceUrlText`, `Launch`, `ClipboardDeviceUrl`(제안), `MissingComponentNotice`. Google 원격이면 `Sections`는 '기본' 하나이고 자격 증명 영역은 보이지 않는다. `BuildNode`는 Google 원격 노드를 만든다(정규화는 카탈로그). `InitializeFromConnection`은 Google 원격이면 종류·링크·실행 방식을 채운다.
- `ConnectionItemViewModel`: `Protocol`, `Address`는 Google 원격이면 "Google 원격 · 브라우저 창|앱 안". 아이콘은 종류별(DESIGN-SYSTEM §3.2).
- `ConnectionListViewModel.ExportRdpAsync`: Google 원격을 빼고 내보낸다. 모두 Google 원격이면 명령이 흐리다. 뺀 수는 푸터 완료 상태에 붙인다("· Google 원격 n개 제외").
- `QuickConnectViewModel.CreateConnection`: 입력이 CRD 링크면 `ResolveGoogleRemoteQuickConnect`(이름 "Google 원격 · {ShortId}", 실행 방식 = 설정 기본값). [Google 원격 장치 목록]은 링크 없이(이름 "Google 원격"). 그 밖의 https 주소는 "Google 원격 장치 링크가 아닙니다" 오류.
- `SettingsViewModel` 섹션 'Google 원격': 새 연결의 실행 방식, 브라우저(자동·Edge·Chrome), [구성 요소 점검…], 앱 안 로그인 정보 지우기((B)일 때, 앱 안 세션이 열려 있으면 흐림 + 안내).
- 로그 규칙: 장치 링크는 `ShortId`만, 탐색은 호스트 + `GoogleRemotePage`만, 클립보드 내용·URL 쿼리·문서 제목은 남기지 않는다.
- **2a 구현 확정 (2026-12-19, rv-ui-dev)** — `OpenUrl`·`ComponentsViewModel`·빠른 연결의 CRD 링크만 2a다(나머지는 2b).
  - `SystemLauncher.OpenUrl`: 절대 https이고 사용자 이름이 없을 때만 셸로 연다. 거부한 링크는 스킴만, 연 페이지는 호스트만 로그에 남긴다. 공개 `SystemLauncher.IsAllowedUrl(Uri)`. 테스트는 프로세스 시작 대리자를 받는 internal 생성자를 쓴다(실제로 아무것도 열지 않는다).
  - `ComponentsViewModel`: 생성자에서 바로 감지하고(수 ms), [다시 확인]은 `Task.Run`으로 다시 감지한다. [다시 확인]은 푸터 보조 버튼이며 모달을 닫지 않는다(`ModalViewModel.SecondaryCommand` — 모달 틀에 더한 선택 멤버, 기본 null = 닫기). 행은 `ComponentRow`(상태 `ComponentRowState` Installed·Missing·Optional, 버전, 용도, 링크 문구, 메모), 요약은 `FooterNote`. 열지 못한 링크는 오류 모달의 상세 칸에 주소를 보인다. 테스트용 internal 생성자가 `isInAppAvailable`을 받는다.
  - `QuickConnectViewModel`: 생성자에 `IAppSettingsService`(기본 실행 방식). `CreateConnection(defaults, address, userName, googleLaunch = Browser)`. 장치 링크면 사용자 이름을 쓰지 않는다(`IsDeviceLink`, 안내 문구 `Hint`가 바뀜). `://`가 있는데 장치 링크가 아니면 "Google 원격 장치 링크가 아닙니다." 장치 목록 주소(`/access`)도 2a에서는 이 오류다([장치 목록] 링크는 2b).
  - `AppSettingsService`의 저장 스냅샷은 `AppSettings.Clone()`이다(1단계 인계, 2a에서 반영). 테스트 `AppSettingsServiceTests.Changes_KeepTheGoogleRemoteSettings`.
- **2b 구현 확정 (2026-12-19, rv-ui-dev)** — 위 이름은 그대로다. 계약에 없던 것을 아래처럼 정했다.
  - **클립보드**: `Services.IClipboardText`에 쓰기 멤버 `bool TrySetText(string text)`를 더했다([주소 복사]). 뷰 구현 `Views/ClipboardText`는 읽기·쓰기 모두 예외를 삼키고(null·false) 예외 종류만 로그에 남긴다. 클립보드에서는 정규화한 장치 링크만 남기고 나머지 텍스트는 바로 버린다. 읽는 때: 빠른 연결은 열릴 때 한 번, **편집기는 Google 원격 화면이 처음 보일 때 한 번**(편집·연결 저장은 열릴 때, 새 연결은 'Google 원격'을 처음 고를 때 — RDP만 다루면 읽지 않는다). 제안은 입력 칸에 그 링크가 아직 없을 때만 보인다(쓰면 사라진다).
  - **테스트 스위치 1건 추가**(Debug 전용, 시작 로그 Warning): `REMOTEVIEW_TEST_CLIPBOARD=<텍스트>`면 앱이 자기 클립보드(`Services/TestClipboardText`, 그 텍스트로 시작, 쓰기는 메모리에만)를 써서 UI 테스트가 사용자 PC의 시스템 클립보드를 읽거나 바꾸지 않는다. `SnapshotTests`는 장치 링크가 아닌 값으로 켜서 스냅샷이 사용자의 클립보드에 따라 달라지지 않게 했다.
  - **[주소 복사](2a 후속 3)**: 구성 요소 페이지를 열지 못하면 `MessageViewModel.ErrorWithCopy(title, message, address, clipboard)` 오류 모달을 연다. 상세 칸에 주소, 푸터 보조 버튼 [주소 복사](`Modal.Secondary`, 모달을 닫지 않음)가 복사하고 푸터 완료 상태로 "주소를 복사했습니다"(실패면 "주소를 복사하지 못했습니다")를 보인다. 그 밖의 메시지 모달은 그대로다.
  - **앱 안 방식 표시**: `GoogleRemoteFeatures`에 `IsInAppExperimental`(false, B-2면 3단계가 켬), `LaunchName(launch[, experimental])`("브라우저 창"·"앱 안"·"앱 안 (실험)"), `Effective(launch, isInAppAvailable)`(앱 안이 없으면 Browser)를 더했다. 편집기·설정·목록은 `Effective`로 보여 주고(앱 안 연결은 2b에서 '브라우저 창'으로 보이고 그렇게 열린다), **저장된 '앱 안'은 사용자가 바꾸지 않으면 그대로 둔다**(편집기 `BuildNode`, 설정 기본 실행 방식). 테스트용 internal 생성자가 `isInAppAvailable`을 받는다(`ConnectionEditorViewModel`·`ConnectionListViewModel`·`SettingsViewModel`, 2a의 `ComponentsViewModel`과 같은 방식).
  - `ConnectionEditorViewModel`: 생성자에 `IAppSettingsService`·`IComponentProbe`·`IClipboardText`. 더한 공개 멤버 — `IsGoogleRemote`, `CanChangeProtocol`(새 연결이고 세션 저장이 아닐 때), `ShowsProtocolText`·`ProtocolText`(종류가 고정된 Google 원격: 읽기 전용 줄), `ShowsNavigation`, `NamePlaceholder`, `ShowsClipboardOffer`, `ShowsInAppLaunch`, `BrowserLaunchLabel`·`InAppLaunchLabel`, `LaunchHint`, 명령 `UseClipboardLinkCommand`·`ShowComponentsCommand`(구성 요소 모달을 편집기 위에 열고, 닫히면 안내를 다시 계산). `Protocol` 세터는 바꿀 수 없을 때 무시한다. **세션의 '연결 저장'은 RDP·Google 원격 모두 종류를 고정한다**(저장 뒤 세션이 그 연결에 속하므로). RDP 편집·저장 화면에는 종류 줄이 없다(기존 그대로). 링크 오류는 `DeviceUrlText` 아래에 "Google 원격 장치 링크가 아닙니다."(`ValidationMessages`에 `GoogleRemote.DeviceUrl` 매핑). 구성 요소 안내는 실행 방식이 브라우저 창이면 D16 고르기 결과(자동·둘 다 없음 → "Microsoft Edge나 Google Chrome이", 직접 고른 브라우저 → 그 이름), 앱 안이면 WebView2 런타임이다.
  - 2a 인계: 세션의 '연결 편집·저장'(`SessionWorkspace.EditAsync`·`SaveConnectionAsync`)은 편집기 API를 그대로 쓰므로 코드 변경 없이 Google 원격 편집기로 열린다. 연결 저장은 `ConnectionToSave`의 장치 링크를 채운다.
  - 연결 목록: `ConnectionItemViewModel(node, parent, state, folderPath, isInAppAvailable)` — `Protocol`·`IsGoogleRemote`, 주소 줄은 `SessionInfo_GoogleBrowser`·`SessionInfo_GoogleInApp`(세션 정보 카드·탭 툴팁과 같은 문구). `ConnectionListViewModel.ExportTargets()`(선택의 RDP 연결, 트리 순서)를 더했고 내보내기 명령의 사용 가능 여부도 이것이다. 하나만 남으면 파일 저장 대화 상자, 여럿이면 폴더다.
  - 빈 상태: `RecentConnectionViewModel`에 `IsGoogleRemote`(아이콘), 주소는 "Google 원격".
  - 빠른 연결: 생성자에 `IClipboardText`. `CreateDeviceList(defaults, googleLaunch)`(정적), `OpenDeviceListCommand`(열고 닫힘), `ClipboardDeviceUrl`·`ShowsClipboardOffer`·`UseClipboardLinkCommand`(주소로 넣기만 하고 연결은 Enter·[연결]).
  - 설정: 섹션 `SettingsSection.GoogleRemote`(백업과 단축키 사이). 본문은 하위 뷰 모델 `GoogleRemoteSettingsViewModel`(`SettingsViewModel.GoogleRemote`, 다른 섹션과 같은 구성) — `DefaultLaunch`·`Browser`(고르면 `IAppSettingsService.SetGoogleRemoteDefaultLaunch`·`SetGoogleRemoteBrowser`로 바로 저장), `IsEdgeInstalled`·`IsChromeInstalled`·`EdgeLabel`·`ChromeLabel`(섹션이 열릴 때와 구성 요소 모달 뒤에 다시 감지), `CheckComponentsCommand`, `ShowsClearSignIn`·`ClearSignInCommand`(앱 안이 없으면 행을 숨기고, 명령은 3단계가 기능을 붙일 때까지 꺼져 있다).
  - 테스트: App `ConnectionEditorGoogleRemoteTests`(계획의 5개 + 저장 세션·구성 요소 안내·앱 안·종류 전환·세션의 편집/저장 경로), `ConnectionListViewModelTests` 3개, `SettingsGoogleRemoteTests`·`GoogleRemoteFeaturesTests`, `QuickConnectViewModelTests`(`DeviceList_OpensWithoutALink`, `ClipboardLink_IsOffered`, 링크가 아닌 클립보드), `ShellViewModelTests.RecentConnections_GoogleRemote_…`, `ComponentsViewModelTests.OpenDownload_Fails_ShowsTheAddressToCopy`(주소 복사로 강화), `AppSettingsServiceTests.GoogleRemoteChoices_AreSavedAtOnce`, `TestSwitchTests.ClipboardSwitch_…`, `GoogleRemoteLoggingTests`(클립보드의 비밀 텍스트·링크 id·쿼리·조각이 로그에 없음). UI `GoogleRemoteEditorTests`(스냅샷 `empty-state-google`·`connection-list-google`·`connection-editor-google`·`connection-editor-google-new`·`settings-google`, 라이트/다크).
- **리뷰 반영 (2026-12-20, rv-ui-dev — GR 1·2a 리뷰 m1, GR 2b 리뷰 Major·Minor·Nit)**
  - (2b Major, A4) **클립보드 읽기 규칙.** RDP 클립보드 리디렉션이 켜져 있으면 원격에서 복사한 텍스트의 로컬 소유자는 이 프로세스의 mstscax 창이고 데이터는 지연 렌더링이다. 이때 `Clipboard.GetText()`는 UI 스레드에서 서버 응답을 기다린다(큰 텍스트·느린 망이면 수 초, 그동안 메시지가 다시 들어온다).
    - **계약 변경**: `IClipboardText.TryGetText()` → `Task<string?> TryGetTextAsync()`. 동기 읽기는 인터페이스에서 없앴다.
    - `GetClipboardOwner()`의 프로세스가 **이 프로세스면 읽지 않고 null**이다(원격 세션의 복사 또는 앱 자신의 복사). 로그는 Debug 한 줄 "The clipboard is owned by this process; not read"뿐이다. 판단은 `Views/ClipboardText.IsOwnedByThisProcess`(순수)와 internal 경계 `ISystemClipboard`(소유자 프로세스·읽기·쓰기)로 단위 테스트한다.
    - 읽기는 모달이 뜬 **뒤**다: UI 스레드 디스패처의 **Background** 우선순위로 미룬다(렌더·입력이 먼저). 제안은 읽기가 끝나면 나타난다(빠른 연결은 열 때, 편집기는 Google 원격 화면이 처음 보일 때 — 시점은 그대로). 다른 앱이 클립보드를 열고 있어 WPF가 재시도하는 동안에도 모달은 이미 떠 있다.
    - UI 테스트의 자기 클립보드(`TestClipboardText`)도 같은 비동기 계약이다.
  - (GR m1, A2) `SystemLauncher.OpenUrl`은 셸 실행이 실패해도 **예외를 로그에 넘기지 않는다**(그 메시지에는 FileName, 곧 URL 전체가 들어간다). 호스트, 예외 형식 이름, `NativeErrorCode`(Win32) 또는 `HResult`만 남긴다. 3단계에서 페이지 링크를 이 메서드로 넘겨도 안전하다.
  - (n4) 빠른 연결에 스킴 없는 링크(`remotedesktop.google.com/…`)를 넣으면 입력 아래 안내와 [연결] 오류가 "장치 링크는 `https://`로 시작합니다. ~~브라우저 주소 창의 링크를 그대로 붙여넣으세요.~~"다(`QuickConnectViewModel.IsDeviceLinkWithoutScheme`). → §9.6 m4: 뒤 문장은 "링크 전체를 그대로 붙여넣으세요."(바깥 브라우저로 이끌지 않게). 받아들일지는 Core `GoogleRemoteLink.TryNormalizeDeviceUrl`이 정한다(Core는 그대로, 받아들이게 되면 이 안내는 저절로 나오지 않는다).
  - (2b m2) [클립보드의 링크 사용]을 누르면 버튼이 사라지므로 키보드 포커스를 링크 입력 칸(편집기)·주소 칸(빠른 연결)으로 옮기고 커서를 끝에 둔다(View code-behind, 포커스 처리).
  - (2b n2) `InitializeFromConnection`은 종류가 Google 원격인데 설정이 null이면 기본값(`new GoogleRemoteSettings()`, 장치 목록·브라우저 창)으로 연다(RDP 화면으로 떨어지지 않는다).
  - (2b n7) 라디오 묶음의 접근성 이름: 이름을 단 StackPanel은 UIA 피어가 없어 이름이 전달되지 않았다. `Controls/ChoiceGroup`(StackPanel + Group 피어)으로 바꿨다 — 편집기의 연결 종류·실행 방식, 설정의 실행 방식·브라우저. 기존 테마·'모두 | 최근' 묶음(이름 없음)은 그대로다.
  - (2b n8) 빠른 연결 주소가 장치 링크면 입력 칸 아이콘이 `Desktop16` → `Globe16`이다.
  - (n6) `ComponentsViewModel`이 [다시 확인]을 마치면 Information 로그 한 줄("Components checked again: a browser window opens with {Browser}")을 남긴다(QA-42, UI 테스트가 `Thread.Sleep` 대신 이 줄을 기다린다). 생성자에 `ILogger<ComponentsViewModel>`.

## 6. 위험과 확인 방법

| 위험 | 영향 | 확인 | 대응 |
| --- | --- | --- | --- |
| Google이 WebView2 안 로그인을 막는다 | GR-03 전체 | S0-1 | B-3: (B) 보류, (A)만. UA를 바꾸는 등의 우회는 하지 않는다(ADR-0006) |
| 회사 계정 SSO가 Google 밖 페이지로 간다 | (B) 일부 사용자 | S0-1 탐색 호스트 기록, 상태 화면의 막은 호스트(QA-41) | 허용 목록 밖은 `UnsupportedPage`(상태 화면에 그 호스트) → [다시 연결](사용자 결정 2026-12-21). 비상용은 세션 작업의 '브라우저로 열기'(§9.6 n4 — 오류 화면에는 없다) |
| 장치 세션 링크 형식이 다르거나 바로 열리지 않는다 | GR-01·04·05 | S0-2 | L-2: 장치 목록만. 형식은 `GoogleRemoteLink` 한 곳에서 고친다 |
| Google이 웹 클라이언트 주소·페이지를 바꾼다(출시 뒤) | 링크·분류 | QA-40·41을 릴리스 전에 다시 | 알 수 없는 CRD 경로는 `OtherAllowed`로 그대로 보여 준다. 링크가 안 열리면 장치 목록으로 |
| WebView2를 숨기거나 다른 창으로 옮기면 세션이 끊긴다 | GR-03 분할·분리 | S0-3, UI `WebViewHostTests`, QA-41 | B-2: 실패한 동작을 막는다. WPF 컨트롤이 문제면 WinForms WebView2를 기존 WindowsFormsHost에 넣는 대안(ADR-0006) |
| 평소 프로필에서 외부 창을 잘못 짚는다(사용자가 그사이 다른 창을 엶, 같은 브라우저의 Google 원격을 잇달아 엶) | GR-02 [창으로 이동]·닫기 | S0-5, `ExternalBrowserSessionTests`·`BrowserWindowSearchesTests` | 새 창이 둘 이상이면 추적하지 않는다(엉뚱한 창을 닫지 않는 쪽). 찾기는 10초 내내 계속하고 그사이 새 창이 더 보이면 추적을 푼다. 같은 브라우저의 찾기 기간이 겹치면(일괄 연결·연달아 열기·찾는 중 다시 열기) 모두 추적하지 않고, 다른 탭이 추적 중인 창은 후보가 아니다(§5.6 리뷰 반영). A-2면 추적 기능을 끄거나 전용 프로필(Q10) |
| WM_CLOSE에 '나가기 확인' 창이 뜬다 | 탭 닫기·종료 | S0-5 | 기다리지 않는다. 확인 창은 사용자가 처리한다(QA-40에 적는다) |
| 기본 브라우저 판별이 틀린다(UserChoice·UserChoiceLatest 불일치) | D16 자동 | S0-5, `ComponentProbeTests` | `AssocQueryString` 사용. ~~틀리면 설정에서 직접 고른다~~ → §9(2026-12-21): 브라우저를 고르는 설정은 없다. 비상용 경로라 틀리면 Edge·Chrome 중 다른 쪽이 열릴 뿐이다(§9.6 n3) |
| Ctrl+Alt+←/→·클립보드가 WebView2에서 다르게 동작 | 포커스 해제·RD-01 같은 기대 | S0-4 | 포커스 해제는 사이드바 클릭으로도 된다. 클립보드 권한은 CRD 출처만 허용 |
| 명령줄 스위치 주입(조작된 링크) | 보안 | `GoogleRemoteLinkTests`, 리뷰 | 정규화한 https 링크만, ArgumentList, 인수 하나 |
| 앱 안 브라우저에 주소 창이 없어 피싱 페이지를 구분하기 어렵다 | 보안 | 리뷰 | 최상위 탐색 허용 목록(D11), 새 창은 기본 브라우저로 |
| WebView2 프로세스 메모리(세션마다 수백 MB) | NFR-01 체감 | QA-19 참고 기록 | '세션 제외'에 해당. 문서에 적는다 |
| M4와 동시 작업 충돌 | 일정 | — | 1단계는 M4 종료 뒤. 문서는 고치기 직전에 다시 읽고 자기 절만 더한다 |

## 7. 열린 질문 (사용자 확인 필요 — PRD §5 Q8–Q13)

| # | 질문 | 기본값(답이 없으면) |
| --- | --- | --- |
| Q8 | "드라이브 없으면 다운로드 링크 안내"를 "필요한 구성 요소(브라우저·WebView2 런타임·CRD 호스트)가 없으면 안내"로 이해했다. 맞는가? | 이 해석으로 진행 |
| Q9 | 기본 실행 방식은 브라우저 창(A)인가? 스파이크에서 앱 안(B)이 잘 되면 B를 기본으로 할까? | A |
| Q10 | 브라우저 창은 평소 프로필(이미 로그인한 계정 그대로, 창 추적은 추정)인가, RemoteView 전용 프로필(창 추적 확실, 처음 한 번 로그인)인가? | 평소 프로필 |
| Q11 | 원격 지원(일회용 코드로 다른 사람 PC 돕기)도 필요한가? | 제외(P2) |
| Q12 | 브라우저 창 방식에서 탭을 닫거나 앱을 끝내면 그 브라우저 창도 닫을까? | 닫는다(찾은 창만) |
| Q13 | (스파이크 뒤) Google이 앱 안 로그인을 막으면 앱 안 방식은 보류해도 되는가? | 보류하고 알린다 |

스파이크 참여 요청(§2.1): Google 계정, 이 PC가 아닌 다른 PC의 CRD 호스트와 PIN, 약 30–45분.

## 8. 문서 갱신

- 이번(하네스, 2026-12-19): PRD §1·§3.7·§5·ST-01·NFR-01, ADR-0006(신규), ARCHITECTURE §1·§2·§3·§4·§5A·§6.2·§6.3·§7·§8, DESIGN-SYSTEM §2.6·§3.2·§6, ROADMAP M7, TESTING §3·§5(QA-40–44), ADR-0001·0003·0005 한 줄, RDP-FEATURE-MATRIX·RDP-HOSTING-GUIDE 한 줄, PROGRESS(대기 질문·위험·작업 로그)
- 스파이크 뒤: `docs/spikes/GR-S0-results.md`(신규), 이 계획 §1.1·§2.3·§5.2(링크 형식·허용 호스트·거부 경로), PRD GR-03 우선순위, ADR-0006 상태(제안 → 승인), ARCHITECTURE §5A 확정값, TESTING QA-41
- 단계마다: ARCHITECTURE·DESIGN-SYSTEM '구현 확정', TESTING §3 스냅샷 목록, PROGRESS 작업 로그·패키지 기록(3단계 WebView2), ROADMAP 체크
- 오케스트레이터 몫(rv-architect가 고치지 않는 파일): CLAUDE.md 기술 스택(WebView2 — 3단계를 할 때)·규칙 7(ViewModel이 WebView2 형식을 참조하지 않음)·규칙 9, `.claude/skills/rv-feature`의 인자 범위(M0–M6 → M7), `.claude/agents/rv-ui-dev.md`(책임 범위에 `App/GoogleRemote`), README 소개 문장("RDP 연결 관리자")

## 9. 앱 안 단일화 (2026-12-21 사용자 결정)

- 근거: PROGRESS 사용자 결정 2026-12-21("Google 원격은 항상 앱 안에서 연다", "앱 안 방식은 브라우저로 유도하지 않는다"), [ADR-0006](../adr/0006-google-remote-desktop.md) '추가 (2026-12-21): 항상 앱 안', PRD §3.7(GR-01–07)·§5 Q9·Q10·Q12·Q13
- 배경: 사용자가 새 연결 '서버1(구글)'을 열었더니 바깥 Chrome 창이 따로 떴다. 저장값이 `"launch": "browser"`였고(기본값), 설정에도 `googleRemoteDefaultLaunch: "browser"`가 있었다. 사용자는 "SW 안에 있어야 한다"고 지적하고 '항상 앱 안'을 골랐다.
- 이 절이 §1.1 D4·D5·D9·D13·D15·D16, §5.5–§5.8의 해당 계약보다 우선한다(그 줄에 §9 참조를 달았다). Core·Infrastructure·Rdp는 바꾸지 않는다.

### 9.1 범위

| 바뀌는 것 | 그대로인 것 |
| --- | --- |
| 모든 Google 원격 연결(저장 연결·빠른 연결·[Google 원격 장치 목록]·일괄 연결)은 앱 안 세션(`WebViewSession`)이다 | 종류 선택(RDP \| Google 원격), 장치 링크, 클립보드 제안, 연결 저장(GR-04) |
| 편집기의 '실행 방식' 라디오와 설명, 설정의 '새 연결의 실행 방식'·'브라우저'가 없어진다 | 설정의 [구성 요소 점검…]·'앱 안 Google 로그인' |
| 목록 행·탭 툴팁·세션 정보 카드는 "Google 원격"만 보인다(실행 방식 접미사·'(실험)' 없음) | 앱 안 세션의 동작(탐색 허용 목록, 권한, 키, 포커스, 시작 창, 로그인 정보 지우기) |
| 구성 요소 모달: WebView2 런타임(필수)이 맨 위, Edge·Chrome은 선택(비상용), CRD 호스트는 선택 | 공식 링크, [다시 확인], [주소 복사] |
| 브라우저 창(A)은 세션 작업 '브라우저로 열기'~~와 앱 안 오류 화면의 보조 [브라우저로 열기]~~로만(§9.6 n4), 이번 한 번만 연다. 다시 열 때 저장된 설정이 바뀌었으면 앱 안으로 연다(§9.6 n1). 브라우저는 늘 '자동'(D16의 자동 규칙) | 브라우저 창 세션의 창 찾기·추적·닫기 규칙(§5.6) |
| (A) 탭의 모든 화면(자리표시·닫힘·오류)과 그 세션 작업에 **[앱 안에서 다시 열기]**(주 버튼) | 앱 안 오류 화면의 버튼 규칙(§5.7 '사용자 결정 반영') |

- **저장값**: `GoogleRemoteSettings.Launch`와 `AppSettings.GoogleRemoteDefaultLaunch`·`GoogleRemoteBrowser`는 모델과 JSON에 그대로 둔다(호환). 앱은 읽어도 쓰지 않는다. 그래서 '서버1(구글)'처럼 `"browser"`로 저장된 연결도 다음부터 앱 안에서 열린다. **데이터 마이그레이션은 하지 않는다.** 새로 저장하는(또는 다시 저장하는) 연결은 `"inApp"`을 쓴다. 설정 파일은 앱이 다른 설정을 저장할 때 읽은 값 그대로 다시 쓴다(`AppSettings.Clone`).
- **설정이 바뀐 세션**: Google 원격은 장치 링크만 비교한다(저장된 `launch`가 바뀌어도 세션은 `HasNewSettings`가 되지 않는다 — 여는 방식이 달라지지 않으므로).

### 9.2 계약 변경 (App만)

| 대상 | 변경 |
| --- | --- |
| 새 `Sessions/IAppGoogleRemoteSessionFactory : IGoogleRemoteSessionFactory` (public) | `Create(connection)`은 늘 앱 안 세션이다(저장된 `launch`를 보지 않는다). `IGoogleRemoteSession CreateBrowserWindow(ResolvedConnection connection)`: 비상용 브라우저 창 세션(A). `SessionWorkspace`가 이것을 받는다(Core의 `IGoogleRemoteSessionFactory`는 그대로). `CreateBrowserWindow`를 부르는 곳은 `SessionWorkspace.OpenInBrowser`(세션 작업 '브라우저로 열기') 하나다 — §9.6 n1 뒤로 새 설정으로 다시 여는 [다시 열기]도 앱 안이다(§9.6 n2) |
| `GoogleRemote/GoogleRemoteSessionFactory` | 위 인터페이스를 구현한다. 생성자에서 `IAppSettingsService`를 뺐다(브라우저 설정을 읽지 않음). 앱 안 부품 없이 만드는 테스트 생성자를 없앴다(앱 안이 없는 빌드는 없다). 로그: "opens in the app" / "opens in a browser window this time (the emergency way)" |
| `GoogleRemote/ExternalBrowserSession` | 생성자에서 브라우저 설정(`Func<BrowserPreference>`)을 뺐다. 시작할 때마다 `BrowserSelection.Choose(probe)`(자동 규칙)로 고른다 |
| `Services/BrowserSelection` | `Choose(BrowserPreference, IComponentProbe)` → `Choose(IComponentProbe)`(자동만). 못 찾으면 `Browser`도 null이다 |
| `Sessions/IBrowserWindowSession.Browser` | 연 브라우저, 못 찾았으면 null(직접 고른 브라우저라는 경우가 없어졌다) |
| `Services/GoogleRemoteFeatures` | 없앴다(`IsInAppAvailable`·`IsInAppExperimental`·`LaunchName`·`KindText`·`Effective`). 앱 안 방식은 늘 있다 |
| `Sessions/SessionWorkspace` | 생성자가 `IAppGoogleRemoteSessionFactory`를 받는다. `OpenInBrowser`는 `CreateBrowserWindow`로 만든다. 새 `ReopenInApp(SessionViewModel)`(`ISessionActions`): (A) 세션의 같은 탭 자리를 앱 안 세션으로 바꾼다 — 그 탭의 장치로(`[브라우저로 열기]`와 대칭 — 저장된 연결과 다르면 새 세션의 `HasNewSettings`가 켜져 [다시 연결]이 저장된 설정으로 연다), 바뀐 세션의 닫기는 탭 닫기와 같은 `CloseAsync`(추적 중인 창만 WM_CLOSE). `SessionAction.ReopenInApp`. ~~새 설정으로 다시 여는 [다시 연결\|다시 열기]는 세션의 방식을 유지한다(브라우저 창 세션은 브라우저 창으로).~~ → §9.6 n1: 새 설정으로 다시 열면 늘 앱 안이다. 같은 자리에 새로 만든 세션의 `HasNewSettings`는 저장된 연결과 장치 링크가 다를 때만 켠다. `SameSettings`는 Google 원격이면 장치 링크만 본다(§9.6 m3: 저장된 링크가 없으면 어느 장치와도 같다). 같은 자리의 새 세션은 그 탭의 지금 신원(연결 id·이름)을 잇는다(§9.6 M1) |
| `Sessions/SessionViewModel` | 새 `ShowsReopenInApp`((A)의 자리표시·닫힘·오류 화면), `ReopenInAppCommand`, `IsComponentsPrimary`(= [구성 요소 확인]이 있고 (A)가 아님). `IsReconnectPrimary` = 끝남 && ![구성 요소 확인] && ![앱 안에서 다시 열기]. `KindText`는 "Google 원격". 브라우저 없음 제목은 하나("Microsoft Edge나 Google Chrome을 찾지 못했습니다"). §9.6 n4: `ShowsOpenInBrowser`·`OpenInBrowserCommand`를 없앴다 |
| `ViewModels/Modals/SessionActionsViewModel` | (A)에 '앱 안에서 다시 열기' 행(`ReopenInAppCommand`, `Modal.SessionActions.ReopenInApp`) |
| `ViewModels/Modals/Editor/ConnectionEditorViewModel` | `Launch`·`LaunchHint`·`ShowsInAppLaunch`·`BrowserLaunchLabel`·`InAppLaunchLabel`을 없앴다. 생성자에서 `IAppSettingsService`와 테스트용 `isInAppAvailable`을 뺐다. `BuildNode`는 `Launch = InApp`을 쓴다. `MissingComponentNotice`는 WebView2 런타임이 없을 때만("이 PC에 WebView2 런타임이 없습니다.") |
| `ViewModels/Modals/GoogleRemoteSettingsViewModel`, `SettingsViewModel` | `DefaultLaunch`·`Browser`·라벨·설치 여부·`Refresh`·`ShowsInAppLaunch`·`ShowsClearSignIn`을 없앴다. 생성자에서 `IAppSettingsService`·`IComponentProbe`·`isInAppAvailable`을 뺐다 |
| `Services/IAppSettingsService` | `SetGoogleRemoteDefaultLaunch`·`SetGoogleRemoteBrowser`를 없앴다(저장된 값은 `Clone`이 그대로 둔다) |
| `ViewModels/Modals/QuickConnectViewModel` | 생성자에서 `IAppSettingsService`를 뺐다. `CreateConnection(defaults, address, userName)`, `CreateDeviceList(defaults)` — `Launch = InApp` |
| `ViewModels/Modals/List/ConnectionItemViewModel`, `ConnectionListViewModel` | `isInAppAvailable` 인수를 뺐다. Google 원격 행의 주소 줄은 "Google 원격"(`GoogleRemoteAddress` 없앰) |
| `ViewModels/Modals/ComponentsViewModel` | 생성자에서 `IAppSettingsService`와 `isInAppAvailable`을 뺐다. 행 순서 WebView2 런타임(필수) → Edge → Chrome(둘 다 선택) → CRD 호스트(선택). 푸터 요약은 앱 안에서 열 수 있는지("앱 안에서 열 수 있습니다" / "앱 안에서 열 수 없습니다"). [다시 확인] 로그 "Components checked again: in-app sessions can open: {bool}; a browser window would open with {Browser}" |
| `Views/Sessions/SessionView.xaml(.cs)` | [앱 안에서 다시 열기](`SessionStatus.ReopenInApp`, `TabDesktopArrowClockwise20`, 늘 강조)를 버튼 줄 맨 앞에 둔다. [창으로 이동]은 보조 버튼이다. [구성 요소 확인]은 `IsComponentsPrimary`일 때만 강조. 첫 포커스 순서도 [앱 안에서 다시 열기]가 맨 앞. §9.6 n4: [브라우저로 열기](`SessionStatus.OpenInBrowser`)는 없앴다 |

### 9.3 화면

DESIGN-SYSTEM §2.6(표·'항상 앱 안' 절), §3.2(연결 편집 — Google 원격, 설정 'Google 원격', 연결 목록·빈 상태, 구성 요소 상세, 세션 작업)을 먼저 고쳤다. 사이드바 버튼은 그대로다. [앱 안에서 다시 열기]는 사이드바 → [세션 작업]에서도 고를 수 있다(규칙 8).

### 9.4 테스트

- 바꾼 계약을 새 단언으로 고정한다(약하게 만들지 않는다). 실행 방식 선택에만 있던 테스트는 지우고 이유를 PROGRESS에 적는다.
- 새 단언
  - `"browser"`로 저장된 연결도 앱 안으로 열린다: App `SessionWorkspaceGoogleRemoteTests.SavedAsBrowser_OpensInTheApp`, `GoogleRemoteSessionFactoryTests.Create_IsAlwaysInTheApp_WhateverWasStored`, `ConnectionEditorGoogleRemoteTests.Save_StoredAsBrowser_IsSavedInApp`.
  - 빠른 연결 CRD 링크·장치 목록은 앱 안이다: `SessionWorkspaceGoogleRemoteTests.QuickConnect_DeviceLinkAndDeviceList_OpenInTheApp`(작업 공간이 앱 안으로 연다). 모달이 넘기는 연결(저장값 `inApp`)은 `QuickConnectViewModelTests.Connect_CrdLink_HandsTheWorkspaceAGoogleRemoteConnection`, `DeviceList_HandsTheWorkspaceTheDeviceList_AndCloses`(§9.6 n7 — 전 이름 `Connect_CrdLink_OpensInTheApp`·`DeviceList_OpensInTheApp`은 보장을 과장했다).
  - '브라우저로 열기' 뒤 [앱 안에서 다시 열기]로 돌아온다: `SessionWorkspaceGoogleRemoteTests.ReopenInApp_ReplacesTheBrowserWindowSessionWithAnInAppOne`, `…ReopenInApp_ClosesOnlyTheTrackedWindow`(실제 `ExternalBrowserSession`), `SessionViewModelGoogleRemoteTests.External_ReopenInApp_IsTheMainButtonOfEveryBrowserWindowScreen`, `SessionActionsGoogleRemoteTests.BrowserWindow_OffersReopenInApp`.
  - 편집기와 설정에 실행 방식 컨트롤이 없다: `ConnectionEditorGoogleRemoteTests.Form_HasNoWayToOpen`(VM 멤버 없음 + XAML에 `Launch` AutomationId 없음), `SettingsGoogleRemoteTests.Section_HasNoWayToOpenNorBrowser`(VM 멤버 없음 + XAML에 `Launch`·`Browser` AutomationId 없음).
  - 구성 요소 모달의 순서와 필수·선택: `ComponentsViewModelTests.Rows_WebView2First_BrowsersAndHostOptional`.
  - [앱 안에서 다시 열기]가 강조이고 맨 앞: `SessionStatusButtonTests.ReopenInApp_IsTheAccentAndComesFirst_BringToFrontAndComponentsFollowTheViewModel`(XAML 스타일·순서).
  - 저장된 `launch`가 바뀌어도 세션을 '설정이 바뀜'으로 보지 않는다: `SessionWorkspaceGoogleRemoteTests.StoredLaunchChange_DoesNotMarkTheSession`. ~~새 설정으로 다시 열면 방식을 유지한다: `Reconnect_BrowserWindowWithNewSettings_StaysABrowserWindow`.~~ → §9.6 n1: 새 설정으로 다시 열면 앱 안이다: `Reconnect_BrowserWindowWithNewSettings_OpensInTheApp`.
- 위 이름은 모두 실제 테스트 이름이다(2026-12-21 구현 뒤 맞춤). 지운 테스트와 이유는 PROGRESS 작업 로그 2026-12-21 'Google 원격 항상 앱 안'에 있다.
- UiTests(`GoogleRemoteEditorTests`, `GoogleRemoteSessionTests`, `WebViewHostTests`)도 새 계약으로 고쳤다(`SnapshotTests`는 Google 원격을 쓰지 않아 그대로). **모든 UI 테스트는 `REMOTEVIEW_TEST_GOOGLE_START=about:blank`를 기본으로 켠다**(`AppSession.Launch`) — 모든 Google 원격 연결이 앱 안이 되어, 스위치를 잊은 테스트가 Google 페이지를 열지 않게 한다. 브라우저 창 자리표시는 앱 안 세션의 [세션 작업] → '브라우저로 열기'로 만든다.

### 9.5 남은 확인 (사용자 QA)

- QA-41(주 경로): S0-1 장치 목록까지, S0-3(숨김 10분·패널 이동·분리·합치기 동안 유지), S0-4(IME·클립보드 양방향·단축키·포커스), 회사 계정. 실패한 동작이 있으면 그 동작만 막는다(§2.3 '변경 (2026-12-21)').
- QA-40(비상용 '브라우저로 열기'): 창 추적, [창으로 이동], [앱 안에서 다시 열기]가 그 창을 닫고 앱 안으로 돌아오는지.
- QA-42: WebView2 런타임이 없는 PC의 오류 화면·편집기 안내·구성 요소 모달.
- 이번 변경 때는 사용자가 PC를 쓰는 중이라 UI 테스트·스냅샷을 돌리지 못했다. 2026-12-24 `verify.ps1 -Mode Full`에서 확인했다.

### 9.6 리뷰 반영 (2026-12-21, rv-ui-dev — '항상 앱 안' 리뷰 Major 1·Minor 4·Nit 8)

근거는 사용자 확정 사항이다(CLAUDE.md, PROGRESS 결정 2026-12-21): Google 원격은 늘 앱 안에서 열고, 바깥 브라우저 창은 세션 작업의 '브라우저로 열기'(비상용)로만 연다. 앱은 브라우저 쪽으로 유도하지 않는다. 이 절이 §1.1·§5.5–§5.8·§9.1–§9.4의 해당 줄보다 우선한다(그 줄에 §9.6 참조를 달았다). Core는 주석만(n3), Infrastructure·Rdp는 고치지 않았다.

- **(M1) 같은 탭 자리의 새 세션은 그 탭의 지금 신원을 잇는다.**
  - `SessionWorkspace`의 `OpenInBrowser`·`ReopenInApp`과 [다시 연결]의 '새 세션이 필요하고 저장 연결이 없음' 경로는 새 세션을 세션을 만들 때의 연결(`SessionViewModel.Connection`, 스냅숏)로 만들었다. 이제 그 연결에 탭의 지금 신원을 얹은 연결(`TabConnection`)로 만든다.
    - `ConnectionId` = 탭의 `ConnectionId`('연결 저장'으로 붙고, 연결을 지우면 비워진다)
    - `Name` = 탭의 지금 이름(이름 바꾸기를 따른다)
    - `OpenInBrowser`는 여기에 `GoogleRemote`(세션이 보여 주는 장치)만 덧붙인다.
  - 고치기 전에는 빠른 연결 → '연결 저장'("집 PC") → '브라우저로 열기' → [앱 안에서 다시 열기]를 하면 탭이 빠른 연결로 돌아갔다('연결 저장'이 다시 나옴). 목록에서 "집 PC"를 열면 같은 장치의 탭이 하나 더 생겼다(SS-02 위반 — CRD는 클라이언트를 하나만 받으므로 한쪽이 끊긴다). 열린 동안 바꾼 이름은 옛 이름으로, 지운 연결은 지운 id로 되살아났다.
- **(m1) 새 창 요청의 CRD 장치는 앱 안 새 탭으로 연다.** 전에는 앱 안 장치 목록에서 장치를 Ctrl+클릭하거나 가운데 클릭하면(페이지의 새 창 요청) 기본 브라우저(바깥 창)에서 CRD 세션이 열렸다.
  - 순수 `WebViewPolicy.NewWindow(uri) → WebViewNewWindow(Kind, DeviceUrl, Page, Host)`가 행선지를 가른다: `CrdDevice`(`GoogleRemoteLink.TryNormalizeDeviceUrl` 통과, 정규화한 링크), `CrdPage`(그 밖의 `remotedesktop.google.com` http(s) 페이지), `Other`(나머지).
  - ~~셋 모두~~ `CrdDevice`와 `Other`는 M3 규칙(https, 사용자 동작, 세션마다 2초에 1개, 버린 요청은 개수만 로그)을 먼저 거친다. `CrdPage`는 아무것도 열지 않으므로 그 2초 차례를 쓰지 않는다(§9.7).
  - `CrdDevice`: 기본 브라우저를 열지 않는다. 세션이 App 전용 계약 `IInAppSession.DeviceRequested`(인수 `InAppDeviceRequestedEventArgs.DeviceUrl`, 정규화한 링크)를 UI 스레드의 다음 차례에 낸다(컨트롤 콜백 안이 아님). 로그는 장치 끝 8자리만이다.
  - 작업 공간(`Add`에서 구독, `Remove`에서 해제)이 아래 순서로 연다. 요청한 탭이 그사이 닫혔거나 닫는 중이거나 앱이 끝나는 중이면 아무것도 하지 않는다. 로그는 세션 id·장치 끝 8자리·연결 id만이다.
    1. 그 장치를 지금 보여 주는 탭(닫는 중이 아님)이 있으면 그 탭을 보여 준다. CRD는 장치마다 클라이언트 하나이므로 둘째 탭이 첫째를 끊지 않게 한다. (§9.7) **탭만** 보인다 — 비상용 브라우저 창 탭이어도 바깥 창을 앞으로 가져오지 않는다. 그 탭이 다른 창에 있으면 그 창이 앞으로 나온다.
    2. 그 링크의 저장 연결이 있으면(트리 순서로 첫 연결) 그 연결을 연다. ~~열려 있으면 그 탭이 보인다(SS-02).~~ → (§9.7, 결정 2026-12-24) 그 연결의 탭이 이미 열려 있으면 3으로 간다. 그 탭은 다른 장치나 장치 목록을 보여 주는 중이므로(요청한 장치면 1에서 끝난다) 그 탭만 보여서는 사용자가 고른 장치가 열리지 않는다.
    3. 없으면(또는 2의 탭이 다른 장치를 보여 주면) 빠른 세션 "Google 원격 · {ShortId}"를 연다(빠른 연결과 같은 `QuickConnectViewModel.CreateConnection`).
    - (§9.7 N2) 2·3의 새 탭은 요청한 페이지가 있는 창·패널의 끝에 열린다. (N1) 그 탭의 화면이 나오면 키보드를 받는다.
  - `CrdPage`: 열지 않는다. Info 한 줄(호스트와 페이지 분류 `GoogleRemotePage`만)을 남긴다. 2초에 한 줄까지이고 그사이 것은 개수만 센다.
  - `Other`: Google 원격과 관계없는 https 링크(도움말 등)는 지금처럼 기본 브라우저에 연다(일반 링크 동작).
  - ViewModel은 WebView2를 모른다(계약은 `Sessions/IInAppSession`, WebView2 형식 없음).
- **(m2) 비상용 브라우저 창 탭의 '찾는 중'·'못 찾음'·'경합' 보조 문구**가 추적하지 못한 그 창은 [앱 안에서 다시 열기]나 탭 닫기로 닫히지 않는다고 말한다. 문구는 DESIGN-SYSTEM §2.6 표에 있다. 동작은 그대로다(추적하지 못한 창은 닫지 않는다 — §5.6).
- **(m3) 링크 없는 저장 연결**(장치 목록)
  - `SameSettings(saved, session)`은 저장된 장치 링크가 null이면 어느 장치와도 같다고 본다.
  - 그래서 장치를 고른 앱 안 세션을 '브라우저로 열기' → [앱 안에서 다시 열기]로 왕복해도 '설정이 바뀜'이 아니다. [다시 연결]은 장치 목록으로 새 세션을 만들지 않고 그 탭의 장치로 다시 붙는다(`WebViewSession.Reconnect`: 저장된 링크 → 잡은 링크 → 장치 목록).
  - 열린 동안 저장 연결의 링크를 지워도 열린 세션은 '설정이 바뀜'이 아니다(다음에 열 때 장치 목록). 저장된 링크가 있으면 지금처럼 다를 때 '설정이 바뀜'이다.
  - **(§9.7 N3) 새 세션이 필요한 [다시 연결]도 그 탭의 장치를 잇는다.** 앱 안 브라우저 프로세스가 끝나면(`NeedsNewSession`) [다시 연결]은 같은 탭 자리에 새 세션을 만든다.
    - 여는 연결에 장치 링크가 없으면(링크 없는 저장 연결, [Google 원격 장치 목록]으로 연 빠른 세션) 새 세션은 그 탭이 보여 주던 장치로 열린다. `OpenInBrowser`와 같은 방식이다(세션의 `DeviceUrl`을 연결에 얹는다). 전에는 장치 목록으로 돌아가 장치를 다시 골라야 했다.
    - 링크가 있으면 지금처럼 그 링크로 연다(저장 연결이면 저장된 링크, 빠른 세션이면 열 때의 링크).
    - 그 탭이 장치 목록을 보여 주던 중이면 장치 목록이다.
- **(m4) 바깥 브라우저로 이끄는 안내를 고쳤다.** 링크 붙여넣기 자체(GR-04)는 그대로다.
  - 편집기 장치 링크 안내 `Editor_DeviceUrlHint`: "비워 두면 장치 목록이 열립니다. 빠른 연결의 [Google 원격 장치 목록]에서 장치를 연 뒤 [세션 작업] → '연결 저장'으로 링크까지 저장할 수 있습니다." → (§9.7 N5) 새 연결에만 쓴다. 편집·연결 저장에서는 "비워 두면 장치 목록이 열립니다."(`Editor_DeviceUrlHintExisting`)다.
  - 빠른 연결의 스킴 없는 링크 안내 `QuickConnect_DeviceLinkWithoutScheme`: "장치 링크는 `https://`로 시작합니다. 링크 전체를 그대로 붙여넣으세요."
- **(n1) 비상용은 이번 한 번만이다.** 같은 탭 자리를 새 설정으로 다시 여는 경우는 늘 앱 안이다. 비상용 브라우저 창 탭도 그렇다.
  - 설정이 바뀐 탭의 [다시 연결]·[다시 열기]
  - 오류 화면의 '연결 편집'으로 저장한 뒤의 자동 [다시 연결]
  - 설정이 그대로인 [다시 열기]는 지금처럼 브라우저 창을 다시 연다.
- **(n2)** `CreateBrowserWindow`를 부르는 곳은 `SessionWorkspace.OpenInBrowser` 하나다(n1 뒤로 확인). `IAppGoogleRemoteSessionFactory` 주석과 ARCHITECTURE §5A를 그렇게 고쳤다.
- **(n3) 낡은 주석**
  - App: `SessionViewModel`·`SessionActionsViewModel`의 '실행 방식(way of opening)'
  - Core(이번만, 주석만): `GoogleRemoteProblem.BrowserMissing`('고른 브라우저' → 자동으로 고르는데 Edge·Chrome이 둘 다 없음), `GoogleRemoteLaunch`·`BrowserPreference`·`AppSettings.GoogleRemoteDefaultLaunch`·`GoogleRemoteBrowser`·`GoogleRemoteSettings.Launch`(앱이 읽지 않는 저장값), `IGoogleRemoteSession.Launch`(세션이 실제로 연 방식)
  - 이 문서: §6 위험 표의 "설정에서 직접 고른다"
- **(n4) 앱 안 오류 화면의 [브라우저로 열기]를 없앴다**(로그인 차단·허용 밖 페이지·앱 안 브라우저 오류·런타임 없음 모두). 바깥 창은 세션 작업 모달의 '브라우저로 열기'로만 연다(그대로).
  - 계약: `SessionViewModel.ShowsOpenInBrowser`·`OpenInBrowserCommand`와 `ISessionActions.OpenInBrowser`를 없앴다. `SessionView.xaml`에서 `SessionStatus.OpenInBrowser` 버튼을 뺐다(첫 포커스 목록에서도). 공개 메서드 `SessionWorkspace.OpenInBrowser`와 `SessionAction.OpenInBrowser`는 세션 작업 경로로 남는다.
  - 오류 화면 문구도 브라우저를 말하지 않는다. 허용 밖 페이지 제목은 "앱 안에서 이 페이지로 이동하지 않았습니다"(전 "앱 안 브라우저가 …"), 앱 안 브라우저 오류 제목은 "앱 안 화면에 문제가 생겼습니다"(전 "앱 안 브라우저에 …")다. 보조 문구는 원래 브라우저를 말하지 않았다.
  - 버튼(굵게 = 주 버튼): 런타임 없음 **[구성 요소 확인]** [다시 연결] [닫기], 로그인 차단 **[다시 연결]** [연결 편집](저장 연결) [닫기], 허용 밖 페이지·앱 안 브라우저 오류·페이지를 열지 못함 **[다시 연결]** [닫기]. 버튼 순서는 [앱 안에서 다시 열기] [창으로 이동] [구성 요소 확인] [다시 연결|다시 열기] [편집|연결 편집] [닫기]다.
- **(n6)** `WebViewPolicy.RefusedHost`는 https 주소의 포트·사용자 이름을 뺀 같은 주소가 허용 목록 안이면 null이다. 앱이 여는 호스트인데 포트·사용자 이름 때문에 막힌 경우다(예: `https://remotedesktop.google.com:8443/…`, `https://user@accounts.google.com/…`). 이름을 보이면 앱이 그 호스트를 열지 않는다고 잘못 읽히므로 상태 화면은 일반 문구("앱 안에서는 Google 페이지만 엽니다. …")다. http는 지금처럼 `http://` + 호스트다.
- **(n7)** 저장값만 단언하던 테스트의 이름을 사실대로 고쳤다. 앱 안에서 열린다는 보장은 작업 공간 테스트(`SessionWorkspaceGoogleRemoteTests.QuickConnect_DeviceLinkAndDeviceList_OpenInTheApp`, `SavedAsBrowser_OpensInTheApp`)가 한다.
  - `QuickConnectViewModelTests`: `CreateConnection_CrdLink_IsAGoogleRemoteQuickConnection`(전 `…IsGoogleRemoteInTheApp`), `Connect_CrdLink_HandsTheWorkspaceAGoogleRemoteConnection`(전 `Connect_CrdLink_OpensInTheApp`), `DeviceList_HandsTheWorkspaceTheDeviceList_AndCloses`(전 `DeviceList_OpensInTheApp`)
  - `SettingsGoogleRemoteTests.StoredWayAndBrowser_AreNeitherShownNorChanged`의 주석
- **(n8) 탭 세션을 바꾼 뒤의 포커스**
  - 사용자가 있던 탭(활성 세션)을 같은 자리의 새 Google 원격 세션으로 바꾸면(`Recreate` — 상태 화면의 [앱 안에서 다시 열기]·[다시 연결], 세션 작업의 '브라우저로 열기'·'앱 안에서 다시 열기') 옛 뷰와 함께 키보드 포커스가 사라졌다.
  - 이제 작업 공간이 그 새 세션을 기억했다가, 상태 화면에 버튼 줄이 나오면(자리표시·끝남·오류) 포커스를 요청한다(`FocusRequested` → 첫 버튼, [닫기]는 받지 않음). 원격 화면(앱 안 페이지)이 나오면 지금처럼 `Ready` 규칙을 따른다.
  - 사용자가 포커스를 옮기거나(패널 클릭, 다른 포커스 요청) 세션이 닫히면 잊는다. 모달이 열려 있으면 모달이 닫힐 때 포커스를 돌려준다. 어느 세션의 원격 화면에 키보드 포커스가 있으면(사용자가 입력 중) 요청하지 않는다. 셸 컨트롤의 포커스는 막지 않는다(원격 화면이 처음 나타날 때의 `Ready` 규칙과 같다 — 세션 작업 모달이 닫힌 뒤 사이드바 버튼으로 돌아간 포커스도 새 화면으로 옮긴다). 앱 창이 활성이 아니면 `SessionFocusRestorer`가 아무것도 하지 않는다(외부 창의 활성을 빼앗지 않는다).
  - RDP 세션의 같은 자리 교체([다시 연결] — 설정이 바뀜)는 이번에 바꾸지 않았다(RDP 동작 그대로).
  - 첫 포커스 버튼 순서(`SessionView.FocusContent`)가 XAML 버튼 줄 순서([편집]·[닫기] 제외, 끝에 [취소])와 같은지 소스 테스트가 고정한다.
  - (§9.7 N1) 이 '기다리는 세션'에 페이지가 새 창으로 연 장치의 탭도 든다. 기다리는 세션은 가려진 탭의 포커스를 보지 않는다.
- **(그 밖)** 쓰는 곳이 없는 `Strings.ConnectionList_Connect`를 지웠다. n4로 쓰는 곳이 없어진 상태 화면용 `Strings.Session_OpenInBrowser`도 지웠다(세션 작업의 `SessionActions_OpenInBrowser`는 그대로). 앱 안 세션이 닫힐 때 남기는 버린 요청 수 로그는 기본 브라우저만이 아니므로 "…requests of the page to open something were dropped"로 바꿨다.
- 테스트: App 단위 테스트는 §3 행의 새 이름이다. UI 테스트는 새 계약으로 고치고 그때는 컴파일만 확인했다. 2026-12-24 Full에서 통과했다.
  - `WebViewHostTests` 로그인 차단: 브라우저 창은 세션 작업 경로로 연다. 상태 화면에 [브라우저로 열기]가 없다.
  - `WebViewHostTests` 런타임 없음: [브라우저로 열기]가 없다.
  - `GoogleRemoteSessionTests` 경합: 새 문구.

### 9.7 재리뷰의 남은 Minor·Nit (2026-12-24, rv-ui-dev — '항상 앱 안' 2회차 재리뷰)

App만 고쳤다. Core·Infrastructure·Rdp와 저장 형식은 그대로다. §9.6의 해당 줄(m1·m3·m4)도 함께 고쳤다.

- **(N1) 페이지가 새 창으로 연 장치의 새 탭이 키보드를 받는다.**
  - 문제: 새 탭이 같은 패널의 선택 탭이 되면 요청한 페이지(원본)는 접힌다. 그런데 원본이 여전히 키보드를 가진 것으로 보일 수 있다. `IWebSessionView.HasFocus`는 브라우저의 이벤트로 알고, 접힌 페이지에 Windows·WPF가 포커스를 되돌려 줄 수도 있다. 그러면 새 탭의 `Ready`가 '다른 세션에 입력 중'으로 보고 양보해, 새 탭에서 친 PIN이 보이지 않는 장치 목록으로 갈 수 있었다. 코드에서 찾은 문제이고 실제 CRD에서 일어나는지는 확인하지 않았다(QA-41 6a).
  - 작업 공간은 **'사용자가 기다리는 세션'** 하나를 기억한다(`SessionWorkspace._awaited`, n8의 `_focusWhenSettled`를 넓힌 것). 늘 Google 원격 세션이다.
    - 같은 탭 자리를 대신한 새 세션(n8 그대로)
    - 장치 요청으로 연 새 탭
    - 그 장치를 이미 보여 주는, 다른 창의 탭(아래 N2)
  - 기다리는 세션의 화면이 자리 잡을 때(페이지면 `Ready`, 상태 화면이면 버튼 줄이 나올 때) **가려진 탭의 포커스는 보지 않는다.** 가려진 탭은 자기 패널의 선택 탭이 아닌 세션이다. 화면에 보이는 다른 세션에 포커스가 있으면(사용자가 입력 중) 지금처럼 가져가지 않는다.
  - 새 탭의 페이지가 나올 때 사용자가 다른 앱에 가 있었으면 계속 기다린다. 돌아왔을 때 Windows가 가려진 원본에 포커스를 되돌려도 그 탭으로 바꾸지 않는다. 기다리던 세션이 보인 채 포커스를 받는다. 페이지 대신 상태 화면이 나온 경우는 n8 그대로다(그때 앱 창이 활성일 때만 첫 버튼에 준다).
  - 사용자가 포커스를 옮기거나(패널 클릭, 탭 전환), 세션이 닫히거나, 한 번 정해지면 잊는다.
  - 뷰
    - `PaneView`는 가려진 페이지의 `GotFocus`를 패널 클릭으로 보지 않는다(사용자가 누른 것이 아니다. 클릭으로 보면 기다림이 풀린다).
    - `SessionViewRegistry.FindFocusedSession`은 화면에 보이는 세션을 먼저 답한다. 가려진 페이지가 아직 포커스를 가진 것으로 보여도, 사용자가 실제로 입력하는 세션을 가리지 않는다.
  - **RDP는 그대로다.** 기다리는 세션은 늘 Google 원격이므로, RDP 세션(일괄 연결 포함)은 지금처럼 가려진 탭의 포커스도 존중한다. 그래서 더 일반적인 규칙('가려진 세션의 포커스는 늘 무시')은 쓰지 않았다. 테스트 `BatchConnect_AHiddenTabWithTheFocus_StillKeepsIt`이 이것을 고정한다.
- **(N2) 요청한 페이지가 있는 창에 연다.** 전에는 새 탭이 늘 메인 창의 활성 패널에 열렸다. 그래서 분리 창에서 장치를 Ctrl+클릭하면 뒤에 있는 메인 창에 열렸다.
  - 새 탭은 요청한 세션이 있는 패널(분리 창이면 그 창의 패널)의 끝에 열린다. 계약: `LayoutService.AddSession(sessionId, paneId = null)` — 패널을 주지 않으면 지금처럼 메인 활성 패널이고, 없는 패널이면 `MoveSession`처럼 `KeyNotFoundException`이다.
  - 그 장치를 이미 보여 주는 탭이 다른 창에 있으면 **그 창이 앞으로 나온다.**
    - 분리 창: 지금처럼 `FloatingWindowViewModel.ActivationRequested`
    - 메인 창: 새 이벤트 `SessionWorkspace.ActivationRequested`. 요청한 페이지가 분리 창에 있을 때만 낸다. 연결 목록에서 다시 열기(SS-02)와 일괄 연결은 바뀌지 않는다.
    - 그 창이 활성이 되면 그 탭이 포커스를 받는다(탭 전환과 같다). Windows가 그 창에서 마지막으로 쓰던 세션에 포커스를 되돌려도 그 세션으로 바꾸지 않는다.
- **(장치 요청과 비상용 브라우저 창)** 그 장치를 비상용 브라우저 창 탭이 보여 주고 있으면 탭만 보인다(`Reveal(byUser: false)`). 주 버튼은 [앱 안에서 다시 열기]다. 전에는 바깥 브라우저 창을 앞으로 끌어왔다. 앱은 바깥 창 쪽으로 이끌지 않는다(사용자 확정 사항). 그 창이 필요하면 자리표시의 [창으로 이동]을 누른다.
- **(CrdPage와 2초 차례)** 열지 않는 CRD 페이지 요청은 `_lastExternalOpen`을 갱신하지 않는다. 전에는 도움말 같은 CRD 페이지를 누른 뒤 2초 안에 고른 장치가 버려졌다. 로그가 넘치지 않게 자기 시각(`_lastCrdPageRefusal`)으로 2초에 한 줄까지만 남기고 그사이 것은 개수만 센다.
- **(N3)** 앱 안 브라우저가 끝난 뒤의 [다시 연결]이 탭의 장치를 잇는다 → §9.6 m3.
- **(저장 연결의 탭이 다른 장치를 보여 줄 때, 결정)** 요청한 장치를 빠른 세션으로 연다 → §9.6 m1.
  - 전에는 그 탭만 보였다. 저장 연결 "집 PC"의 탭에서 장치 목록으로 돌아가 집 PC를 Ctrl+클릭하면 아무 일도 일어나지 않았다.
  - 같은 링크의 저장 연결이 여럿이면 트리 순서로 첫 연결만 본다. 그 탭이 열려 있으면 둘째 연결을 열지 않고 빠른 세션이다(규칙을 하나로 둔다).
- **(N5) 편집 모드의 장치 링크 안내.** 이미 있는 연결을 편집하거나 세션을 저장할 때는 "비워 두면 장치 목록이 열립니다."만 보인다. 새 연결의 안내("빠른 연결 → … → '연결 저장'")를 편집할 때 따르면 두 번째 연결이 생기기 때문이다. 뷰 모델 `ConnectionEditorViewModel.DeviceUrlHint`가 고른다(`CanChangeProtocol`이면 새 연결).
- 테스트(App 단위 테스트, 이름은 실제 이름이다)
  - 새 클래스 `SessionWorkspaceDeviceRequestTests`: N1, N2, 비상용 브라우저 창, 저장 연결의 탭이 다른 장치, 종료 중·닫는 중, 같은 링크의 저장 연결 여럿
  - `SessionWorkspaceGoogleRemoteTests.Reconnect_InAppBrowserEnded_WithoutALinkOfItsOwn_KeepsTheTabsDevice`(N3)
  - `WebViewSessionTests.NewWindow_OtherCrdPage_TakesNoTurn_TheNextRequestStillOpens`(2초 차례)
  - `LayoutServiceFloatingTests.AddSession_IntoAGivenPane_OpensThere_AndMakesItActive`, `FocusedSessionTests`(N1의 뷰 쪽 고르기), `ConnectionEditorGoogleRemoteTests.DeviceUrlHint_ExistingConnection_IsShort`(N5)
  - UI 테스트는 고치지 않았다. 실제 페이지의 키보드 포커스와 창 활성은 QA-41 6a·6b로 본다.
- **리뷰에서 남은 Minor 셋**(2026-12-24, rv-reviewer 승인 — Blocker·Major 0). 모두 장치 목록에서 장치를 Ctrl+클릭하는 경로이고, 실제로 일어나는지는 QA-41 6a로 확인해야 한다. RDP와 일괄 연결은 해당하지 않는다.
  1. **기다림(`_awaited`)이 너무 쉽게 풀린다.** 새 탭의 "여는 중" 화면을 한 번 더 클릭하거나(습관적인 더블클릭), 새 탭이 열리는 동안 다른 창을 클릭했다가 돌아오면 기다림이 풀린다. 그러면 가려진 장치 목록이 키보드를 가진 것으로 보여 새 탭이 양보하고, PIN이 보이지 않는 장치 목록으로 갈 수 있다. 새 탭이 배경에서 실패했을 때도 돌아오면 장치 목록이 오류 화면을 덮을 수 있다.
     - 방향: '새 탭이 덮은 원본'을 따로 기억해, 새 탭이 보이고 원본이 가려진 동안에는 원본의 포커스를 없는 것으로 본다. QA-41 6a에 위 두 단계를 더한다.
  2. **메인 창을 앞으로 가져올 때 사용자가 아직 기다리는지 다시 보지 않는다**(`MainWindow.BringToFront`). UI 스레드가 잠깐 막힌 사이 장치를 Ctrl+클릭하고 바로 다른 탭에 입력하면, 늦게 실행된 요청이 메인 창을 앞으로 가져와 입력이 다른 세션으로 갈 수 있다.
     - 방향: 실행 직전에 활성 세션이 아직 메인 창에 있는지 본다. 요청한 창이 활성일 때만 창을 부른다.
  3. **보이는 앱 안 페이지는 Windows가 포커스를 되돌려도 클릭으로 처리된다**(`PaneView.OnSessionAreaGotFocus`). 메인 창에 다른 Google 원격 화면이 함께 보이면 그쪽이 포커스를 받아 기다림이 풀릴 수 있다. WebView2의 `GotFocus`는 클릭이 아니라 포커스를 얻을 때마다 난다.
     - 방향: 마우스 버튼이 눌린 상태가 아닌 `GotFocus`로는 기다림을 풀지 않는다.
