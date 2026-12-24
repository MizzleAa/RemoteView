# 테스트 전략

## 1. 계층

| 계층 | 프로젝트 | Trait | 실행 |
| --- | --- | --- | --- |
| 도메인 | RemoteView.Core.Tests | (없음) | `verify.ps1` (Fast) |
| 인프라 | RemoteView.Infrastructure.Tests | (없음) | Fast. 임시 폴더만 쓰고 실제 %APPDATA%는 건드리지 않는다 |
| RDP 매핑 | RemoteView.Rdp.Tests | (없음) | Fast. COM 없이 Mapper만 테스트한다 |
| 뷰모델·레이아웃 | RemoteView.App.Tests | (없음) | Fast. 가짜 `IRdpSession`을 쓴다 |
| UI 스모크·스냅샷 | RemoteView.UiTests | `Category=UI` | `verify.ps1 -Mode Full`. 잠기지 않은 데스크톱 세션이 필요하다 |
| UI 테스트의 입력 보호 장치 | RemoteView.UiTests(`GuardedInputTests`), RemoteView.App.Tests(`UiTestSafetyTests`) | (없음) | Fast. 가짜 데스크톱과 소스 검사만 쓴다(창·입력·캡처 없음, §3 '입력 보호 장치') |
| 실 RDP 통합 | RemoteView.Rdp.Tests(`RdpRealServerTests`), RemoteView.UiTests(`RealServerTests`, 앱 종단 간) | `Category=Integration` | 수동 실행(§4). 환경 변수가 없으면 Skip. `verify.ps1`은 돌리지 않는다 |

## 2. 규칙

- 테스트 이름은 `Method_Condition_Expected` 형식의 영어로 쓴다.
- 픽스처에 실제 호스트·계정·암호를 넣지 않는다. 암호 관련 테스트는 더미 문자열을 쓰고, "저장 파일에 그 문자열이 없다"를 단언한다.
- 실패하는 테스트를 Skip·삭제·약화해서 통과시키지 않는다. 불가피하면 PROGRESS.md에 사유를 적고 사용자에게 보고한다.
- 시간은 `TimeProvider`로 주입하고, 파일 시스템은 테스트마다 임시 폴더를 쓴다. 비결정적 테스트(시간이나 실행 순서에 의존)는 금지한다.
- UI 요소는 AutomationId로 찾는다 (`Sidebar.Connections`, `Modal.ConnectionEditor.Host` …).
- UI Automation의 `IsOffscreen`은 WPF에서 `IsVisible`만 따른다(기본 `IsOffscreenBehavior`). 숨김·접힘 확인에만 쓴다. ScrollViewer 밖으로 밀린 요소도 `false`라서 "스크롤 없이 보임"을 증명하지 못한다. 그것은 ScrollViewer의 ScrollPattern(`VerticallyScrollable = false`)과 사각형 비교로 단언한다(`AppSession.AssertFitsWithoutScrolling`, 2026-12-20).

## 3. UI 스냅샷 (디자인 검토 루프)

- **입력 보호 장치**(2026-12-24, `tests/RemoteView.UiTests/GuardedInput.cs`): UI 테스트는 PC 앞 사람과 데스크톱을 같이 쓴다. 그 사람은 원격 세션에서, 때로는 다른 RemoteView에서 일하고 있을 수 있다. 그래서 실제 키·마우스 버튼·화면 읽기는 이 도우미 하나로만 하고, 테스트가 띄운 앱의 프로세스(이름이나 창 제목이 아니라 프로세스 id)에만 보낸다.
  - **키**: SendInput을 부르기 직전마다 전경 창이 테스트 앱의 것인지 본다. 조합 키는 누름과 뗌을 한 번에 보낸다. 글자는 한 자씩 보내며 글자 사이에도 본다. 도중에 전경을 빼앗기면 나머지를 보내지 않고 실패한다.
  - **누르기·끌기**: 누를 점의 최상위 창이 테스트 앱의 것인지 `WindowFromPoint`로 본다(포인터를 옮긴 뒤 누르기 직전에 한 번 더). 끌기는 지나가는 길과 놓는 점도 앱이나 테스트의 창이어야 한다. 탭을 앱 창 밖으로 끌 때 옆에 있는 것은 테스트의 창(`DropCatcher`)이라 사람의 창은 끌기도 놓기도 받지 않는다.
  - **아니면**: 테스트 창을 앞으로 가져와 다시 본다. 누가 다른 앱에서 입력하는 중이면 2초 멈출 때까지(최대 30초) 기다린 뒤 가져온다 — 그 사람이 치던 글자가 앱에 들어가지 않게 하기 위해서다. 그래도 아니면 아무것도 보내지 않고 `DesktopInterferenceException`("[desktop interference] …")으로 실패한다. 메시지에는 프로세스 이름과 id만 쓰고 창 제목은 쓰지 않는다. UI Automation의 `Focus()`는 입력을 보내지 않지만 앱을 곧바로 앞으로 가져오므로 같은 확인을 거친다(`AppSession.Focus`).
  - **실패하면** 눌려 있는 키와 버튼을 뗀다. 끌던 버튼은 끌기를 시작한 자리(앱 위)로 돌아가 뗀다.
  - **화면**: 앱이 전경이고 그 영역 위에 다른 프로세스의 창이 없을 때만 읽고, 읽은 뒤 한 번 더 본다. 그사이 무엇이 겹쳤으면 그 그림은 버리고 다시 찍는다(최대 10초 — 알림은 저절로 사라진다). 실패 화면(`failure-*.png`)도 테스트 앱 창만, 겹친 것이 없을 때만 남긴다(전에는 주 모니터 전체를 찍었다).
  - **쓰는 법**: 입력은 `AppSession`의 `Press`·`Type`·`Click`·`RightClick`·`ClickAt`·`Hover`·`ParkPointer`·`Drag`·`Focus`, 화면은 `Capture`·`CaptureWindow`·`ReadScreen`만 쓴다. FlaUI의 `Keyboard`·`Mouse`·`Capture`와 입력을 보내는 요소 메서드(`Click()`, `AsTextBox().Text`, `AsComboBox()` …), 요소의 `Focus()`, Win32·WinForms를 직접 쓰면 `UiTestSafetyTests`가 실패한다. 도우미의 규칙은 `GuardedInputTests`가 가짜 데스크톱으로 확인한다.
  - **간섭과 결함 가르기**: 기다리다 실패한 메시지 끝에는 그때 앞에 있던 프로세스와, 테스트 밖에서 온 마지막 입력이 언제였는지(1분 안이면)가 나온다. 그 입력이 사람 것인지 다른 프로그램 것인지는 Windows가 알려 주지 않는다. 테스트 앱이 끝난 뒤 전경을 돌려받은 창이 스스로 만드는 입력은 세지 않는다(`GuardedInput.AppEnded` — 2026-12-24 측정: 전경이 다른 RemoteView로 돌아간 지 약 16ms 뒤에 사람 없이 입력이 하나 생겼다). `[desktop interference]`가 있으면 앱의 결함이 아니다. PC를 쓰지 않을 때 다시 돌린다.
  - **남는 틈**: 확인과 SendInput 호출 사이(1ms 미만). 그 순간 전경이 바뀌면 조합 키 하나나 글자 하나가 다른 창으로 갈 수 있다. `RdpRealServerTests`(§4, 손으로만 실행)의 캡처는 이 도우미를 거치지 않는다. 반대 방향은 다 막지 못한다: 앱은 시작할 때와 모달을 열고 닫을 때 스스로 앞으로 나오므로(UI Automation으로만 조작해도 그렇다, 2026-12-24 측정) 그때 사람이 다른 앱에서 치던 글자가 테스트 앱(임시 데이터)에 들어갈 수 있다.
- UiTests의 `Category=UI` 테스트가 앱을 실행해 주요 화면을 라이트/다크로 캡처한다. 대상은 빈 상태, 각 모달, 레이아웃 프리셋이며, 결과는 `artifacts/screenshots/<화면>-<테마>.png`에 저장된다.
  - 3단계 화면: `empty-state`, `connection-list`, `connection-list-search`, `connection-editor`(목록 위에 열린 편집), `connection-editor-display`, `connection-editor-new`('직접 입력'을 고르기 전), `connection-editor-new-direct`(같은 새 연결에서 '직접 입력'을 고른 뒤 — 기본 섹션이 가장 긴 모양, 2026-12-20 추가), `confirm-delete`, `quick-connect`, `settings`(라이트만), `settings-dark`(설정 모달에서 다크로 바꾼 직후), `settings-shortcuts`, `settings-about`
  - 4단계 화면: `sessions-tabs`(탭 2개, 오류 화면), `layout-modal`, `sessions-columns2`, `session-actions`(2분할 위), `sessions-grid2x2`(빈 패널 2개 포함). 세션은 빠른 연결 `rv-smoke.invalid`뿐이다(DNS 실패 → 오류 화면). 캡처 전에 마우스 포인터를 타이틀바 가운데로 옮겨 호버·툴팁이 찍히지 않게 한다.
  - 세션 UI 테스트(`SessionLayoutTests`): 빠른 연결 2개 → 한국어 오류 요약 → 프리셋 순환(숫자 키 포함) → Ctrl+Tab → 세션 작업 모달로 이동 → 빈 패널로 탭 드래그 → 다른 패널 클릭으로 활성 패널 변경 → 가운데 클릭 닫기 → 종료 확인. 모달이 닫힌 뒤 활성 세션(오류 화면의 [다시 연결])에 포커스가 가는지도 본다. 앱 로그의 "Rdp host handle created/destroyed" 수로 호스트가 재생성되지 않았음을 확인한다. **이 PC나 실제 컴퓨터로는 절대 연결하지 않는다**(`AppSession.QuickConnect`는 `rv-smoke.invalid` 외의 주소를 거부한다). 심어 둔 연결(`10.0.0.12` 등)은 열지 않는다.
  - 셸 키보드·모달 위치·탭 닫기(`ShellKeyboardAndTabTests.cs`, 테스트 단계 2026-12-18 추가): `SidebarKeyboardTests`(활성 사이드바 버튼 5개를 각각 포커스 + Enter → 딤 레이어 위 모달 → Esc로 닫힘, SH-01·02. 실제 키 입력), `ModalPlacementTests`(S·M·L 모달이 메인 창 가운데에 뜸, 허용 오차 8px, SH-02. UI Automation만 써서 잠금 상태에서도 실행), `SessionTabTests`(선택되지 않은 탭은 마우스를 올려야 ✕가 보이고 그 ✕는 그 탭만 닫음, SS-01. 실제 마우스 입력).
  - 분리 창(LY-07, 2026-12-19): 스냅샷 `floating-window`(분리 창, 오류 화면), `floating-session-actions`(분리 창의 ⋯로 연 세션 작업 — 분리 창만 어두워짐, '새 창으로 분리' 흐림), `layout-modal-floating`('분리된 창 1개 모두 합치기' 행). `CaptureWindow`가 분리 창 영역을 찍는다.
  - M4 5단계(자격 증명·폴더·백업, 2026-12-19): 스냅샷 `connection-editor-inherited`(db-01: '상위 설정 사용', 물려받는 값 "프로필 '운영 관리자' ← 운영"), `connection-editor-profile`(file-01: '프로필' + 계정 미리 보기), `folder-editor`(운영 폴더 '기본': 이름·정보 카드), `folder-editor-credentials`(같은 폴더의 '자격 증명'), `profile-editor`(프로필 편집, 저장된 암호 자리표시), `settings-profiles`(목록·사용 수), `settings-backups`(백업 목록). 심는 데이터(`TestData.Seed`)에 프로필 2개(운영 폴더가 하나를 씀)와 이전 저장 2번(백업 2개)이 있다. 손상 파일 흐름은 라이트로만 `startup-restore-offer`(시작 시 복원 안내)·`settings-backups-readonly`(안내 막대가 있는 '백업')를 남긴다.
  - 자격 증명·폴더·백업 흐름(`ProfilesFoldersBackupsTests`): 설정에서 새 프로필 만들기 → 연결 편집기에서 '프로필'로 지정(콤보 선택) → 폴더 편집에서 디스플레이 기본값 지정 → 하위 연결 편집기의 출처가 그 폴더 → 저장 파일에 프로필 참조·폴더 값이 있고 암호 평문이 없음 → 설정 '백업'에서 첫 백업 복원 → 프로필·폴더 값이 사라짐. 두 번째 테스트는 손상된 `connections.json`으로 시작해 복원 안내 → '백업' 섹션 → 복원 → 읽기 전용 해제('새 연결' 켜짐), `connections.unreadable-*.json` 보존을 확인한다(QA-31 자동화 부분).
  - M4 6a(연결 목록, 2026-12-19): 스냅샷 `connection-list-multi`(web-01에서 Shift+↓ 두 번 → 세 행 선택, 기본 버튼 "3개 연결", 푸터 "· 3개 선택됨"), `connection-list-menu`(그 선택의 한 행을 **실제 오른쪽 클릭** → 행 메뉴 "3개 연결", 한 행용 명령은 흐림. Esc는 메뉴만 닫고 선택은 남는다), `connection-list-more`(⋯ 메뉴), `connection-list-recent`(최근 보기: 심은 최근 연결 4개, 이름 뒤 폴더 경로). 일괄 연결 안내 막대는 `BatchConnectTests`가 `connection-list-batch-light|dark`로, 내보내기 완료 상태(푸터)는 `ConnectionListCommandTests`가 `connection-list-exported-light`로 남긴다.
  - 일괄 연결 흐름(`BatchConnectTests`, 세션은 `rv-smoke.invalid`뿐)
    1. 연결 3개 폴더: smoke-a에서 Shift+↓(실제 키) → "2개 연결" → 탭 2개, 앱 로그의 열린 시각 차이 900ms 이상 → 폴더 [폴더 연결] → smoke-c만 새로 열린다(호스트 생성 3, 대기열 로그 "2 connections queued"·"3 connections queued" 각 1).
    2. 연결 10개 폴더(확인 없이 여는 최대): [폴더 연결] → 첫 세션 → 연결 목록을 다시 열면 안내 막대 "남은 연결 n개를 1초 간격으로 여는 중입니다" → [중지] → 푸터 "일괄 연결을 멈췄습니다 · 열지 않은 연결 n개", 막대가 사라짐 → 2.5초 동안 더 열리지 않음(로그의 열린 수 = 탭 수 = 10 − n, "stopped by the user (n …)" 1줄) → 다크로 바꾸고 폴더를 다시 연결 → 막대(다크 스냅샷) → 끝까지 연다. 이미 열린 것은 다시 만들지 않는다(호스트 생성 10, 열린 순서 = 트리 순서).
  - 연결 목록 명령(`ConnectionListCommandTests`, 세션을 열지 않는다): 행 메뉴(실제 오른쪽 클릭, 선택 밖 행은 그 행만 고름) '복제' → "smoke-a (복사본)"이 원본 바로 아래에 선택된 채 생기고 저장된다 → 원본에서 Ctrl+D(실제 키) → "(복사본 2)" → 실제 마우스로 클릭 · Shift+클릭(범위 "3개 연결") · Ctrl+클릭(하나 빼기 "2개 연결") → 선택 안 행 오른쪽 클릭은 선택을 유지하고 메뉴가 "2개 연결" → smoke-b만 골라 행 메뉴 '.rdp 파일로 내보내기…' → 파일(UTF-16 LE BOM, `full address`, `password` 없음)과 푸터 완료 상태 → 다음 선택에서 요약("연결 4개")으로 돌아감. 호스트 생성 0.
  - 파일 대화 상자(M4 6단계): UI 테스트는 실제 공용 대화 상자 대신 `REMOTEVIEW_TEST_FILE_DIALOG`(Debug 빌드 전용 테스트 스위치, 앱이 시작할 때 Warning 로그)가 가리키는 답 파일에서 경로를 읽는다(대화 상자마다 한 줄씩 읽고 파일을 지운다, 없으면 취소). 공용 대화 상자는 Windows 버전·셸 확장·언어마다 UI 구조가 달라 UI Automation 조작이 불안정하고, 사용자의 파일 시스템 UI(최근 폴더, 즐겨찾기)를 건드리기 때문이다. 대화 상자가 경로를 돌려준 뒤의 앱 동작은 실제와 같다. 실제 대화 상자는 QA-30에서 확인한다.
  - M4 6b(가져오기, 2026-12-19): 스냅샷 `settings-import`(설정 '가져오기/내보내기' 카드 3개), `import-source`(⋯ → '가져오기…'의 원본 선택), `import-failed`(mRemoteNG 파일이 아닌 XML → "…이 아닙니다"), `import-password`(틀린 마스터 암호의 오류), `import-progress`(암호를 푸는 중: 막대와 "0 / 1"), `import-preview`(개수 카드·위치·건너뜀/경고 목록) — 모두 라이트/다크, `SnapshotTests`. 가져오기는 미리 보기에서 취소해 두 테마의 목록이 같다. 맨 마지막에만 끝까지 가져와 `import-done-dark`(새 폴더 'mRemoteNG 가져오기')를 남기고, 라이트 결과 `import-done-light`(최상위)와 첫 실행 빈 상태 `empty-state-first-run-light`는 `ImportExportTests`가 남긴다. 픽스처는 테스트가 데이터 폴더에 쓰는 합성 confCons.xml(ConfVersion 2.5, 구형 AES-CBC, 더미 마스터 암호, 폴더 1·RDP 3·SSH 1, 암호 1·256색 경고 1)이다(`MremoteNgFixture`).
  - 진행 단계 고정 스위치 `REMOTEVIEW_TEST_IMPORT_HOLD=<해제 파일>`(Debug 빌드 전용, 켜지면 시작 로그 Warning): mRemoteNG 가져오기가 첫 진행률 보고(암호 0/n) 직후 해제 파일이 생기거나 취소될 때까지(최대 2분) 멈춘다. 실제 파일은 몇 밀리초 만에 풀려서 이 단계를 캡처하거나 [취소]를 누를 수 없기 때문이다. 나머지(파일 읽기·잠금 해제·해독·매핑)는 실제 서비스다.
  - 가져오기 흐름(`ImportExportTests`, 세션을 열지 않는다): ① 첫 실행 → 빈 상태의 'mRemoteNG에서 가져오기' → 틀린 마스터 암호(오류, 입력란 비움) → 맞는 암호 → 미리 보기(가져올 연결 3·폴더 1개·암호 1·건너뜀 1·경고 1, 빈 목록이라 '최상위', 문제 목록의 한국어 이유) → 가져오기 → 결과 문구 → 목록에 'QA 서버'·qa-web·qa-jump(SSH 연결 없음) → 저장 파일에 `dpapi-user-v1`만 있고 더미 암호·마스터 암호 평문이 데이터 폴더 어디에도 없음 → 원본 해시 그대로. ② 진행 단계(스위치로 고정)에서 막대·"0 / 1"·[취소]만 → [취소] → 모달이 닫히고 로그 "mRemoteNG import cancelled; nothing changed" → 목록·`connections.json` 해시 그대로. ③ web-01을 ⋯로, 개발 폴더를 폴더로 .rdp 내보내기 → 설정의 '.rdp 파일 가져오기'로 두 파일 → 목록이 비어 있지 않아 새 폴더 '가져온 .rdp' → 연결 2개.
  - 분리 창 흐름(`DetachedWindowTests`): 빠른 연결 2개 → 세션 작업 '새 창으로 분리' → 분리 창에 탭과 오류 화면, 메인 창 제목은 메인 창의 세션 → 타이틀바 '메인 창으로 합치기'를 **실제 마우스로 클릭**(타이틀바가 클릭을 통과시키는지) → 다시 분리 → 창 닫기(✕) → 세션이 메인 탭 끝으로 돌아와 보임 → 메인 창에서 **보이지 않는** 탭을 창 밖으로 **드래그**해 놓은 곳에 그 탭의 분리 창이 열림(작업 영역 안. 끌기는 선택된 탭이 아니라 누른 탭을 가져간다) → 그 탭을 메인 탭 줄로 드래그해 복귀 → 분리 창을 연 채 종료(세션 2개 확인 질문, 종료 코드 0). 단계마다 로그의 "Rdp host handle created" 2·"destroyed" 0을 확인하고, 끝에 destroyed 2를 확인한다.
    - 실제 마우스 입력은 정확한 지점에 누른다: 누르기 전에 UI Automation으로 그 점에 대상(탭·버튼)이 있는지 보고, 포인터 이동과 누름을 SendInput 한 번으로 보낸다(`AppSession.Click`·`Drag`. Windows는 그 사이에 다른 입력을 끼우지 않는다). FlaUI의 `Mouse.Down`은 포인터를 옮기고 100ms 뒤에 따로 누르므로, 그 사이 PC 앞의 사람이 마우스를 움직이면 옆 탭이 눌린다. 2026-12-19 Full 실행에서 이렇게 옆 탭('(2)')이 분리되어 실패했다(PROGRESS 같은 날짜). 분리된 탭이 다르면 실패 메시지에 앱 로그의 분리·합치기 줄이 함께 나온다.
    - UI 테스트는 사용자의 데스크톱에서 창을 띄우고 포인터를 움직인다. 실행하는 동안에는 마우스·키보드를 쓰지 않는다. 쓰더라도 테스트의 입력이 사용자의 창으로 가지는 않는다(위 '입력 보호 장치' — 테스트가 실패할 뿐이다).
    - 드롭 지점(메인 창 옆 빈 곳)은 그 PC의 창 배치에 따라 다른 앱 위일 수 있다. 2026-12-19 M4 6a 검증 중에 이 PC의 드롭 지점이 최대화된 VS Code 위였고, VS Code가 끌기를 받아(효과 Move) 앱이 분리하지 않았다. 또 메인 창이 주 모니터 오른쪽 끝 가까이에 있어 새 창이 대부분 걸치는 옆 모니터로 옮겨져 드롭 지점을 덮지 않았다. 둘 다 앱 쪽을 고쳤다(앱 창 밖이면 받은 앱과 관계없이 분리, 놓은 점의 모니터 안으로 맞춤). 2026-12-24부터는 메인 창 옆에 테스트의 창(`DropCatcher`)을 두고 거기에 놓는다. 그 창이 VS Code처럼 끌기를 받으므로(효과 Move, 놓인 횟수 1을 단언) 이 상황을 책상 배치와 관계없이 늘 덮고, 사용자의 창은 끌기를 받지 않는다.
    - 이 테스트의 결과는 책상 배치(모니터·창 위치)에 따라 다를 수 있으므로, 두 결정은 단위 테스트가 배치와 관계없이 확인한다(2026-12-19 M4 리뷰 M2): `TabDragRulesTests`(Esc나 두 번째 마우스 버튼으로 취소된 끌기는 분리하지 않음, 취소되지 않았고 앱 창 밖이면 분리)와 `DetachPlacementTests`(오른쪽·아래·왼쪽·위 경계를 넘는 창은 놓은 점의 모니터 작업 영역 안으로 들어와 놓은 점을 덮고, 작업 영역보다 큰 창은 줄어든다).
  - 원격 화면 불투명성(`HostRenderingTests`, M0 V1, 2026-12-18 리뷰 수정 U7): 테스트 스위치 `REMOTEVIEW_TEST_HOST_PROBE=1`로 앱을 띄우면 세션이 **연결하지 않고**(Idle 유지) 상태 화면 대신 호스트 패널(단색 검정)을 보여 준다. 이 스위치는 Debug 빌드에서만 동작하고(Release는 무시한다), 켜져 있으면 앱이 시작할 때 Warning 로그를 남긴다(재리뷰 수정 m3, `TestSwitchTests`). 빠른 연결 하나를 열고, 접근성 이름 "원격 화면: rv-smoke.invalid"로 호스트를 찾아(U1 확인) 그 영역을 화면에서 캡처한다. 라이트·다크 모두 패널의 검정(채널 최댓값 12 이하)이어야 한다. 창 바탕(Mica)이 비쳐 보이면 실패한다. 이어서 세션을 분리 창으로 옮겨 분리 창의 호스트도 같은 기준으로 재고, 호스트 크기가 메인 창에서와 같은지(원격 해상도 유지) 본다(LY-07). 측정값은 `artifacts/logs/host-probe-<테마>.txt`, 창 전체는 `artifacts/screenshots/host-probe-<테마>.png`·`host-probe-floating-<테마>.png`에 남는다. 화면 캡처라 잠기지 않은 데스크톱이 필요하다. 로그에 'connecting to'가 없음(연결 시도 없음)도 확인한다.
  - Google 원격(M7, [plans/GR.md](plans/GR.md) §3·§9): UI 테스트는 **실제 브라우저를 띄우지 않고 Google 페이지도 열지 않는다.** Debug 빌드 전용 테스트 스위치를 쓴다(켜지면 시작 로그에 Warning). 2026-12-21('항상 앱 안')부터 모든 Google 원격 연결이 앱 안에서 열리므로, `AppSession.Launch`가 모든 UI 테스트에 기본으로 `REMOTEVIEW_TEST_GOOGLE_START=about:blank`를 넣는다(테스트가 필요하면 덮어쓴다). 어떤 UI 테스트가 Google 원격 연결을 열어도 Google에 가지 않는다. 앱 안 세션의 WebView2 데이터는 임시 데이터 폴더의 `WebView2`에 생기고(`REMOTEVIEW_DATA_DIR`), `AppSession.DeleteDirectory`는 WebView2 프로세스가 파일을 놓을 때까지 최대 10초 다시 지운다.
    - `REMOTEVIEW_TEST_BROWSER=fake|fake-nowindow|missing`(2a 구현): 비상용 브라우저 창 세션('브라우저로 열기')이 프로세스를 띄우지 않고 '창을 찾음 / 못 찾음 / 브라우저 없음'처럼 동작한다(`TestExternalWindows`: 가짜 창 핸들, [창으로 이동]·닫기는 로그 한 줄 "Test browser: window brought to the front|closed"). fake·fake-nowindow에서는 Microsoft Edge만 가짜 경로(실행하지 않음, 버전 100.0.0.0)로 있고 기본 브라우저다. missing이면 브라우저가 없다. 그 밖의 값도 missing으로 본다(어떤 값이든 브라우저를 띄우지 않는다).
    - `REMOTEVIEW_TEST_COMPONENTS=missing:<이름>,…`(2a 구현): 구성 요소 감지 결과를 덮어쓴다(`RemoteComponent` 이름, 대소문자 무시).
    - `REMOTEVIEW_TEST_CLIPBOARD=<텍스트>`(2b 구현): 앱이 그 텍스트로 시작하는 **자기 클립보드**를 쓴다(`TestClipboardText`, 쓰기는 메모리에만). UI 테스트가 PC 앞 사람의 시스템 클립보드를 읽거나 바꾸지 않게 한다. `SnapshotTests`는 장치 링크가 아닌 값으로 켜서 '클립보드의 링크 사용'이 사용자의 클립보드에 따라 찍히지 않게 한다.
    - `REMOTEVIEW_TEST_GOOGLE_START=about:blank|signin-blocked|navigation-failed|window-close|external-scheme`(3단계 구현): 앱 안 세션의 모든 열기([다시 연결] 포함)가 Google 대신 about:blank를 연다(그 밖의 값도 about:blank — 어떤 값으로도 Google에 가지 않는다). about:blank는 웹 클라이언트처럼 Connected다. `signin-blocked`·`navigation-failed`는 첫 about:blank 뒤에 시뮬레이션 컨트롤(`WebViewTestControl`, Debug 전용)이 가짜 최상위 탐색 **이벤트만** 세션에 보낸다(Google 거부 페이지 주소 / 장치 목록 주소 + 네트워크 끊김 실패). 아무 페이지도 불러오지 않는다. `window-close`(리뷰 반영 M2)는 첫 about:blank 뒤에 그 about:blank 페이지에서 `window.close()` 스크립트를 실행한다(Debug 전용 경로 `WebViewControl.RunTestScriptAsync`). `external-scheme`(재리뷰 2회차 m7)은 첫 about:blank 뒤에 그 페이지에 iframe을 만들어 지어낸 `mailto:rv-test@example.invalid`로 보낸다(최상위 탐색은 세션이 먼저 막으므로 iframe — 앱이 거부해 메일 앱도 묻는 창도 뜨지 않는다). 런타임 없음은 기존 `REMOTEVIEW_TEST_COMPONENTS=missing:WebView2Runtime`이 앱 안 세션에도 적용된다.
    - `REMOTEVIEW_TEST_WEBVIEW_HOLD=<해제 파일>`(재리뷰 2회차 m3): 앱 안 브라우저의 시작이 WebView2가 브라우저를 만든 **직후**(컨트롤은 아직 '시작 중') 해제 파일이 생길 때까지(최대 2분) 멈춘다(`WebViewControl`의 Debug 전용 코드, 로그 "…in-app browser holds until it is released"). 그동안 탭을 닫아 '시작 중 닫기'를 확정적으로 만든다. WebView2 자체의 생성은 멈출 수 없어 그 직후를 멈춘다.
    - `REMOTEVIEW_TEST_ASSEMBLY_LOG=1`(3단계 구현): 앱이 시작 전에 읽힌 WebView2 어셈블리 수("WebView2 assemblies loaded before the app started: 0")와 그 뒤의 모든 어셈블리 로드("Assembly loaded: {이름}")를 로그에 남긴다. 가벼움(D14) 확인용이다.
    - `REMOTEVIEW_TEST_DEVTOOLS=1`(3단계 구현): 앱 안 세션의 DevTools를 켠다(개발자 진단용, 테스트는 쓰지 않음). 리뷰 반영(테스터 Nit)으로 Debug 빌드에서는 페이지의 F12가 DevTools 창을 연다(브라우저 단축키가 꺼져 있어 앱이 연다). Release 빌드에서는 늘 꺼져 있고 그 코드도 없다.
    - `GoogleRemoteSessionTests`(2a, 2026-12-21 '항상 앱 안'으로 고침, 장치 링크는 지어낸 값): 각 테스트는 먼저 앱 로그에서 "Test switch REMOTEVIEW_TEST_GOOGLE_START is on"과 "Test switch REMOTEVIEW_TEST_BROWSER is on"을 기다리고, 없으면(Release 빌드는 스위치를 무시한다) Google 원격 동작 전에 멈춘다. 빠른 연결은 앱 안(about:blank)에서 열리고(브라우저 준비 줄을 기다린다), 브라우저 창은 [세션 작업] → [브라우저로 열기]로만 연다.
      1. fake: 빠른 연결에 장치 링크 → 앱 안("opens in the app" 1, 가짜 브라우저 시작 0) → [브라우저로 열기] → 같은 탭 "Google 원격 · {끝 8자}"가 자리표시(창을 찾음, "Microsoft Edge 창에서 쓰고 있습니다. 이 탭을 닫거나 앱 안에서 다시 열면 그 창은 닫힙니다.", [앱 안에서 다시 열기] 강조, `Session.Host` 없음) → 스냅샷 → [창으로 이동](로그 1줄) → 사이드바 전체 화면 흐림, 세션 작업에 종류 "Google 원격"·장치 행, '창으로 이동'·'앱 안에서 다시 열기'·'창 닫기' 켜짐, '브라우저로 열기'·Ctrl+Alt+Del·전체 화면 행 없음 → 상태 화면 [앱 안에서 다시 열기] → "reopening in the app" 1, 창 닫힘 로그 1줄, 브라우저 준비 2, 웹 호스트 보임, 탭 그대로 → [탭 닫기] → 빈 상태, 창 닫힘 로그 1줄 그대로, 로그에 장치 id 전체·`/access/session/` 없음. 라이트·다크.
      2. missing(두 브라우저 모두 없음) + `REMOTEVIEW_TEST_COMPONENTS=missing:ChromeRemoteDesktopHost`: 앱 안 → [브라우저로 열기] → 오류 화면 "Microsoft Edge나 Google Chrome을 찾지 못했습니다" + [앱 안에서 다시 열기](강조)·[구성 요소 확인]·[다시 열기]·[닫기], 오류 코드 없음, 브라우저 시작 0번 → 스냅샷 → [구성 요소 확인] → 모달(위에서 아래로 WebView2·Edge·Chrome·CRD 호스트, WebView2 설치됨·다운로드 링크 없음, Edge·Chrome 없음 + 다운로드 링크, CRD 호스트 없음 + 설정 페이지 링크, 푸터 "앱 안에서 열 수 있습니다") → 스냅샷 → [다시 확인]은 모달을 닫지 않음(로그 "Components checked again" 뒤 "in-app sessions can open: true; a browser window would open with no browser") → [닫기] → [앱 안에서 다시 열기] → 브라우저 준비 2, 웹 호스트. 라이트·다크.
      3. fake-nowindow: 앱 안 → [브라우저로 열기] → 자리표시 "브라우저 창에서 열었습니다"(찾는 중에도 [앱 안에서 다시 열기]) → 10초 뒤 [다시 열기](보조) → 누르면 두 번째 시작 → [닫기], 창 닫힘 로그 0줄.
      4. (재리뷰 반영 2026-12-20, 2026-12-21 고침) fake: 빠른 연결 둘(장치 링크 둘, 둘 다 앱 안) → 둘째 탭 [브라우저로 열기](창을 찾음) → 10초 안에 첫째 탭도 [브라우저로 열기] → 두 탭 모두 경합 자리표시("같은 브라우저로 여러 연결을 한꺼번에 열어 …", [다시 열기]·[창으로 이동] 없이 [앱 안에서 다시 열기]·[닫기], 먼저 창을 찾은 탭도 그 창을 놓음) → 스냅샷 `session-google-contested` → 찾기가 모두 끝나면(두 번째 시작 + 10초) '창을 못 찾음' + [다시 열기], 창 닫힘 로그 0줄. 라이트·다크.
    - 스냅샷(라이트/다크, 2a, 2026-12-21 고침): `session-google-external`(창을 찾은 자리표시, [앱 안에서 다시 열기] 강조 + [창으로 이동] [닫기]), `session-google-error`(브라우저 없음: [앱 안에서 다시 열기] 강조 + [구성 요소 확인] [다시 열기] [닫기]), `components-modal`(위 2의 모달: WebView2가 맨 위, 브라우저·호스트는 '선택'). 리뷰 반영(2026-12-20)으로 `quick-connect-google`(빠른 연결에 장치 링크: 주소 칸 `Globe16` 아이콘, Google 안내 문구, 사용자 이름 링크 없음)을 더했다(1의 빠른 연결). 3단계 스냅샷은 아래 `WebViewHostTests` 항목에 있다(`session-google-signin-blocked` 등).
    - `GoogleRemoteEditorTests`(2b, 2026-12-21 '항상 앱 안'으로 고침, `REMOTEVIEW_TEST_BROWSER=fake` + `REMOTEVIEW_TEST_CLIPBOARD=<지어낸 장치 링크>`, 두 스위치의 시작 로그를 먼저 기다린다. 1은 `REMOTEVIEW_TEST_COMPONENTS=missing:WebView2Runtime`도 켠다 — 편집기의 구성 요소 안내용. 2는 앱 안 세션을 열므로 `REMOTEVIEW_TEST_GOOGLE_START`(기본 about:blank)의 시작 로그도 기다린다)
      1. 심은 데이터: 폴더 '집'(집 PC = 장치 링크, 노트북 = 장치 목록, 둘 다 예전 기본값 '브라우저 창'으로 저장됨)·'회사'(web-01, db-01), 최근 = 집 PC·web-01·노트북. 빈 상태의 최근 연결 3개(Google 원격 행 포함) → 스냅샷 → 연결 목록에서 집 PC 선택 → ⋯의 '.rdp 파일로 내보내기…' 흐림 → 스냅샷 → [편집] → 종류 읽기 전용 "Google 원격", 저장된 링크, 실행 방식 컨트롤 없음(`Modal.ConnectionEditor.Launch.*` 없음), 호스트·자격 증명·탐색 없음, 구성 요소 안내(WebView2 없음) 보임, '클립보드의 링크 사용' 보임, 폼 전체가 스크롤 없이 들어감(기본 섹션 ScrollViewer가 스크롤되지 않고 필드가 모두 그 안, §2) → 스냅샷 → 취소 → [+ 새 연결] → 'RDP' 선택됨 → 'Google 원격' → 이름 → '클립보드의 링크 사용' → 칸에 클립보드 링크, 제안 사라짐 → 스냅샷 → 구성 요소 안내가 있는 가장 긴 Google 원격 폼도 스크롤 없이 들어감 → 저장 → 목록에 새 행, `connections.json`에 그 링크와 `"launch": "inApp"` → 설정 'Google 원격': 실행 방식·브라우저 컨트롤 없음(`Modal.Settings.GoogleRemote.Launch.*`·`Browser.*` 없음), [구성 요소 점검…]·[로그인 정보 지우기](켜짐) → 스냅샷 → [구성 요소 점검…] → 모달: WebView2 행이 Edge 행 위, WebView2 "없음" + 다운로드 링크, Edge 100.0.0.0, Chrome 없음, 푸터 "앱 안에서 열 수 없습니다" → 닫기. 로그에 지어낸 장치 id 전체 없음. 라이트·다크.
      2. 빠른 연결: '클립보드의 링크 사용' 보임 → [Google 원격 장치 목록] → 탭 "Google 원격"이 앱 안(브라우저 준비 1, 웹 호스트) → 다시 빠른 연결 → '클립보드의 링크 사용' → 주소 = 클립보드 링크, 사용자 이름 링크 없음 → [연결] → 탭 "Google 원격 · {끝 8자}"도 앱 안(브라우저 준비 2) → "opens in the app" 2줄, 가짜 브라우저 시작 0번, 로그에 장치 id 전체·`/access/session/` 없음.
    - 스냅샷(라이트/다크, 2b, 2026-12-21 고침): `empty-state-google`(최근 연결에 Google 원격 행), `connection-list-google`(Google 원격 행: `Globe16` 아이콘, "Google 원격"), `connection-editor-google`(편집: 읽기 전용 종류 줄, 장치 링크, 클립보드 제안, WebView2 구성 요소 안내 — 실행 방식 없음), `connection-editor-google-new`(새 연결: 종류 선택 막대에서 Google 원격, 클립보드 링크를 넣은 뒤), `settings-google`(설정 'Google 원격': [구성 요소 점검…]과 앱 안 로그인만). 기존 `connection-editor-new`(RDP 새 연결)에는 종류 선택 막대가, `quick-connect`에는 [Google 원격 장치 목록] 링크가 보인다.
    - `WebViewHostTests`(3단계, 각 테스트는 두 스위치의 시작 Warning을 먼저 기다린다 — Release 빌드는 스위치를 무시하므로 그 전에 멈춘다. 심은 연결은 '앱 안 PC' 하나, 장치 링크는 지어낸 값. 2026-12-21부터 예전 빌드의 기본값처럼 '브라우저 창'(`"launch": "browser"`)으로 심는다 — 모든 테스트가 그래도 앱 안에서 열림을 함께 본다(QA-41 0))
      1. 가벼움과 세션 보존(라이트·다크): RDP 빠른 연결 둘(`rv-smoke.invalid`, `rv-smoke.invalid (2)` — 2026-12-21부터 브라우저 창 세션 대신. 좌우 프리셋에서 앱 안 탭이 RDP 탭 하나와 한 패널을 써 4의 Ctrl+Tab이 의미 있다) 뒤 로그에 `Assembly loaded: Microsoft.Web.WebView2` 0줄 → 연결 목록에서 앱 안 연결 → "WebView2 control created" 1, 웹 호스트 보임(접근성 이름 "원격 화면: 앱 안 PC"), Core·Wpf 어셈블리 로드 줄 → 호스트 영역이 한 색이고 앱의 층(Background·SurfaceSubtle)이 비치지 않음 → 탭 전환(다른 탭이면 웹 호스트가 숨음) → 좌우 프리셋에서 **실제 마우스**로 다른 패널을 누른 뒤 웹 페이지를 누르면 그 패널이 활성(창 제목) → **실제 키** Ctrl+Alt+← → 사이드바 첫 버튼에 포커스 → 2×2 → 좌우 → 세션 작업(종류 "Google 원격", '앱 안에서 다시 열기' 행 없음)으로 다른 패널로 이동 → 탭 → 분리(분리 창의 호스트도 불투명) → 합치기. 단계마다 "WebView2 control created" 1·"Web host handle created" 1·"destroyed" 0·"WebView2 control disposed" 0. 탭 닫기 → disposed 1·destroyed 1, 종료 코드 0, 로그에 지어낸 장치 id·`/access/session/` 없음. 측정값은 `artifacts/logs/webview-host-<테마>.txt`.
      2. 로그인 차단(라이트·다크, `signin-blocked`): 상태 화면 "Google이 앱 안 로그인을 허용하지 않았습니다" + [다시 연결](강조)·[연결 편집]·[닫기](사용자 결정 2026-12-21. 2026-12-21 리뷰 반영 n4로 [브라우저로 열기]는 상태 화면에 없다 — `SessionStatus.OpenInBrowser` 0개), 웹 호스트 숨김 → 스냅샷 → 설정 'Google 원격'의 [로그인 정보 지우기] 흐림 + "앱 안 세션을 모두 닫은 뒤 지울 수 있습니다.", 실행 방식 컨트롤 없음 → 스냅샷 → [세션 작업] → '브라우저로 열기'(비상용 경로는 여기뿐) → 같은 탭이 브라우저 창 자리표시([앱 안에서 다시 열기] 강조, 가짜 브라우저 시작 1), 앱 안 컨트롤 disposed → 설정에서 [로그인 정보 지우기] → 확인 모달 → 푸터에 "앱 안 로그인 정보를 지웠습니다"(폴더 없음) 또는 "…다음에 시작할 때 지웁니다"(`.delete-pending` 표시) → 스냅샷.
      3. 런타임 없음(라이트·다크, `REMOTEVIEW_TEST_COMPONENTS=missing:WebView2Runtime`): "앱 안에서 열려면 WebView2 런타임이 필요합니다" + [구성 요소 확인]·[다시 연결](리뷰 반영 n7)·[닫기]([브라우저로 열기] 없음 — 2026-12-21 리뷰 반영 n4) → 스냅샷 → [다시 연결]은 런타임을 다시 찾고 같은 화면 → 구성 요소 모달의 WebView2 행 "없음" + [다운로드 페이지], 푸터 "앱 안에서 열 수 없습니다" → 스냅샷.
      4. (리뷰 반영 B1, 1에 포함) 좌우 프리셋에서 웹 페이지를 누른 뒤 **실제 키** Ctrl+W·Ctrl+Tab·Ctrl+K → 탭 목록·창 제목 그대로, 연결 목록 모달 없음 → Ctrl+Alt+← → 사이드바 첫 버튼. 수정을 되돌리면 이 단계가 실패함을 확인했다(2026-12-20). 1에서 시작 창 로그 "The in-app browsers' start window is ready (cloaked: true)" 1줄과 데이터 폴더의 `WebView2\remoteview.owner`(리뷰 반영 m5)도 본다.
      5. (리뷰 반영 M1) `SessionRecreatedInADetachedWindow_SurvivesThatWindowClosing`(라이트): 앱 안 세션 분리 → 분리 창 ⋯ '연결 편집'에서 지어낸 다른 장치 링크로 저장 → ⋯ '연결 끊기' → 분리 창 상태 화면 [다시 연결] → 그 창에 새 세션("starting a new session in its place" 1, 브라우저 준비 2, 시작 창 1개) → 합치기 → 1초 뒤에도 '연결됨', "was shut down with the window it started in"·"WPF shut the browser down"·"the in-app browser failed" 0줄, 호스트 생성 2·파괴 1, 종료 코드 0.
      6. (리뷰 반영 M2) `PageCallsWindowClose_NothingCloses`(라이트, `window-close`): 로그 "the page asked to close its window; nothing closes" 1·"start window was asked to close; it stays open" 1 → 앱이 살아 있고 종료 확인 모달 없음, 탭·'연결됨'·웹 호스트 그대로 → 종료 코드 0. (재리뷰 2회차 Nit) 종료 뒤에도 "it stays open"은 1줄 그대로다(앱 종료로 닫힐 때는 그 줄을 남기지 않는다).
      7. (재리뷰 2회차 m7) `AFrameAsksToOpenAnotherApp_ItIsRefused`(라이트, `external-scheme`): 거부 로그 "a page asked to open another app (mailto:); refused" 정확히 1줄, "cannot refuse external app launches"·"could not be refused" 0줄, 탭·'연결됨'·웹 호스트 그대로, 종료 코드 0, 로그에 지어낸 주소(`rv-test@example.invalid`) 없음.
      8. (재리뷰 2회차 m3) `ClosedWhileItsBrowserStarts_LeavesNoBrowser_AndTheSignInCanBeCleared`(라이트, `REMOTEVIEW_TEST_WEBVIEW_HOLD`): 연결 목록에서 앱 안 연결 → 시작이 멈춘 동안 연결 중 화면의 버튼은 [취소] 하나이고 문구 아래 가운데에 있음(±2px, M8 리뷰 n10 — RDP 연결 중 화면도 같은 뷰다) → 스냅샷 `session-google-connecting-light`(2026-12-24 추가) → [세션 작업] → [탭 닫기] → "is still starting; its control is disposed once it started" 1, 탭 없음, "WebView2 control disposed" 0 → 해제 파일을 쓰면 disposed 1, "The in-app browser process exited" 1, "WebView2 browser ready" 0 → 설정 'Google 원격'의 [로그인 정보 지우기]가 켜짐 → 확인 → 푸터 "지웠습니다"(폴더 없음) 또는 "…다음에 시작할 때 지웁니다"(`.delete-pending`) → 종료 코드 0, "Unhandled exception"·"Unobserved task exception" 없음.
      - (재리뷰 2회차 m3) 1·5에서 시작 창이 세션의 창 위로 옮겨졌는지도 본다: 1은 "start window is over the MainWindow" 1줄, 5는 MainWindow 1줄·FloatingSessionWindow 1줄(분리 창에서 다시 만든 세션은 그 창 위에서 시작). 이 PC는 두 모니터 모두 100%라 배율 차이는 QA-41 5c·QA-17 5로 본다.
    - 스냅샷(라이트/다크, 3단계): `session-google-signin-blocked`, `session-google-inapp-error`(런타임 없음, 버튼 셋 — 2026-12-21 리뷰 반영 n4 전에는 넷), `components-modal-webview2`(WebView2 행이 없음 상태), `settings-google-signin-busy`(앱 안 세션이 열려 있어 흐림), `settings-google-signin`(지운 뒤 푸터 완료 상태), `session-google-inapp-floating`(분리 창의 웹 호스트, about:blank). 2a의 `components-modal`에도 WebView2 행이 있다(2026-12-21부터 맨 위). 2026-12-21부터 `settings-google`·`connection-editor-google(-new)`에 실행 방식('앱 안 (실험)')이 없다. 재리뷰 반영으로 `session-google-contested`(경합 자리표시)를 더했다.
    - 실제 Google 로그인과 CRD 장치는 수동 QA-40–44로만 확인한다. 이 PC로는 연결하지 않는다(지금 쓰는 콘솔 세션이 끊길 수 있다).
    - **리뷰 반영 (2026-12-20)**
      - 클립보드(2b m1): `AppSession.Launch`가 모든 UI 테스트에 기본으로 `REMOTEVIEW_TEST_CLIPBOARD=rv-ui: no device link`(장치 링크가 아닌 값)를 넣는다. 테스트가 필요하면 덮어쓴다(`GoogleRemoteEditorTests`는 지어낸 장치 링크). 그래서 어떤 UI 테스트도 PC 앞 사람의 클립보드를 읽지 않는다. `SnapshotTests`는 모달을 열기 전에 그 스위치의 시작 로그를 기다린다(`AppSession.WaitForOwnClipboard`).
      - `SnapshotTests`(2b m3): RDP 새 연결에서 '직접 입력'을 고른 뒤 이름·호스트·포트·폴더·설명·자격 증명 선택·사용자 이름·도메인·암호가 스크롤 없이 들어감을 단언한다(종류 선택 막대 때문에 여유가 약 11px). 변경이 생겼으므로 [취소] → 버리기 확인으로 닫는다.
      - **고침 (2026-12-20, rv-tester — 재리뷰 지적)**: 위 단언과 web-01 편집(`SnapshotTests`)·집 PC 편집(`GoogleRemoteEditorTests`)의 "스크롤 없이 보임"은 `IsOffscreen == false`로 보았는데, WPF의 `IsOffscreen`은 `IsVisible`만 따르므로 ScrollViewer 밖으로 밀린 필드도 `false`다(효력 없음). 이제 기본 섹션 ScrollViewer(AutomationId `Modal.ConnectionEditor.BasicScroll`, App XAML에 이 한 줄만 더함)의 ScrollPattern `VerticallyScrollable == false`, ScrollViewer가 모달 안에 있음, 필드 사각형이 모두 ScrollViewer 안(1px 반올림 허용)에 있음을 단언한다(`AppSession.AssertFitsWithoutScrolling`. 새로 보인 필드는 배치가 끝나 사각형이 생길 때까지 기다린 뒤 한 번 본다). '직접 입력'을 고른 상태도 `connection-editor-new-direct`로 찍는다. 같은 날 이 PC(100%)에서 잰 값: 기본 섹션 ScrollViewer 높이 433px, `VerticalViewSize` 100%. 참고로 '로컬 리소스'에서 '상위 설정 사용'을 끈 폼도 스크롤 없이 들어가지만 마지막 행 아래 여유가 3px뿐이다(UI Automation 패턴만 읽는 저장소 밖 확인).
      - 처음 실행에서 고친 것(2a·2b UI 테스트는 데스크톱 잠금으로 이번에 처음 돌았다): 세션을 모두 닫은 뒤 저장된 연결이 없으면 빈 상태는 첫 실행 모양이다(`EmptyState.FirstRunTitle`). 쓰고 나서 접힌(Collapsed) 제안 버튼은 UI Automation 트리에서 빠지므로 `IsOffscreen`이 아니라 `Visible(...)`가 비었는지로 본다. 제안을 쓰면 키보드 포커스가 입력 칸으로 간다(2b m2, `WaitForFocus`).
      - `DetachedWindowTests`: 첫 드롭 지점의 앱(이 PC에서는 최대화된 VS Code)이 드롭을 받고 앞으로 나와 메인 창을 덮을 수 있다(2026-12-24부터 드롭은 테스트의 창이 받는다). 분리 창의 탭을 메인 탭 줄로 끌기 전에 메인 창을 다시 앞으로 가져온다(`BringToFront(app.Main)`). `AppSession.FloatingWindows`는 읽는 동안 닫힌 창(UI Automation이 COMException을 던짐)을 빼고 센다.
  - 외부 접속(M8 — 1a·1b단계 Core·Infrastructure, 2a–2c단계 App 구현, [plans/VPN.md](plans/VPN.md) §3·§5.5A·§5.7): 자동 테스트는 **실제 Tailscale을 쓰지 않는다**(프로세스를 띄우지 않고 이 PC의 Tailscale 상태를 읽지 않는다). Tailscale 주소로 연결하지도 않는다.
    - 단위 테스트
      - 파서는 지어낸 JSON 픽스처(`tests/RemoteView.Core.Tests/Tailscale/*.json` — 기기 `rv-test-*`, tailnet `tailnet-test.ts.net`, 주소 `100.64.0.x`)를 쓴다.
      - `LocalTailscale`은 가짜 레지스트리·파일·서비스·실행기를 쓴다.
      - 실제 실행기(`WindowsProcessRunnerTests`)는 `cmd.exe`만 띄운다.
      - App(2단계)은 가짜 창구(`FakeTailscaleStatus`)·가짜 RDP 받기 감지(`FakeRemoteDesktopHostProbe`)·가짜 실행기(`FakeSystemLauncher`)를 쓴다. 기기는 `TailscaleSamples`(지어낸 `rv-test-*`, `100.64.0.x`)다.
        - 캐시 `TailscaleStatusCacheTests`: 동시 요청을 확인 하나로 묶기, 최대 나이(단조 시계 — 벽시계가 바뀌어도 그대로, 2026-12-21 리뷰 반영 n1), 취소는 그 요청의 기다림만, [Tailscale 열기] 뒤 결과 버림
        - 설정 `RemoteAccessSettingsViewModelTests`: 섹션을 열 때만 확인, 상태별 행, [다운로드 페이지]와 열지 못할 때의 [주소 복사](사용자 결정 2026-12-21), 고정 링크, 준비 순서 일곱 단계, 보안 수칙 네 문구와 공식 안내 링크, Windows 설정을 열지 못할 때 가는 길, 창구가 실패하면 '읽지 못함'(리뷰 반영 m3), MagicDNS가 꺼지면 이 PC의 주소(n7)
        - 기기 모달 `TailscaleDevicesViewModelTests`·`TailscaleTextTests`: 정렬(이 PC·공유 기기 제외), 주소 종류, 원인 화면과 버튼, Tailscale 없음의 [다운로드 페이지]·[외부 접속 준비], 마지막 연결 형식, 창구가 실패하면 '읽지 못함'(m3), [다시 확인]이 고른 종류·기기를 유지(n6), 행의 `ToString()`에 이름·IP 없음(n2)
        - 편집기·빠른 연결 `ConnectionEditorTailscaleTests`·`QuickConnectTailscaleTests`: 설치 여부와 관계없이 늘 보임(편집기는 RDP만, 감지 없음 — 리뷰 반영 m4), Tailscale이 없으면 기기 모달이 설치 안내, 고르면 칸만 채움(연결·저장 없음), 취소하면 그대로
        - 상태 화면 `TailscaleSessionHintsTests`·`SessionViewModelTailscaleTests`·`SessionWorkspaceTailscaleTests`: 확인 시점(Connecting, Network·Unknown 오류), Connect를 늦추지 않음(캐시된 결과도 UI 컨텍스트의 다음 차례 — 리뷰 반영 m1, `QueuedSynchronizationContext`), 늦게 온 결과 버림, 100.64.0.0/10 규칙, 연결 중 원인이 이 PC였고 이제 켜졌으면 '이제 켜짐'(m2, Core `TailscaleDiagnosisTests`도), 안내별 문구와 버튼(주 버튼 하나, 넷 이하), [Tailscale 받기]의 다운로드 페이지와 [주소 복사], 모달이 그 세션의 창 위, 로그에 기기 이름·주소 없음
        - 스위치 `TestTailscaleTests`(Debug), `TestSwitchTests.TailscaleSwitches_AreDebugOnly_StartNoProcess_AndAreLoggedAsWarnings`, 버튼 순서·첫 포커스 `SessionStatusButtonTests`
    - `AppSession.Launch`가 모든 UI 테스트에 기본으로 `REMOTEVIEW_TEST_TAILSCALE=missing`과 `REMOTEVIEW_TEST_RDP_HOST=on`을 넣는다(테스트가 덮어쓴다). 그래서 이 PC에 Tailscale이 설치돼 있어도(VP-S0 뒤) 기존 화면·스냅샷이 바뀌지 않고 실제 CLI가 돌지 않는다.
    - `REMOTEVIEW_TEST_TAILSCALE=missing|service-stopped|stopped|needs-login|needs-approval|unreadable|<JSON 파일>`(Debug 전용, 시작 로그 Warning)
      - `ITailscale`을 `TestTailscale`로 바꾼다(프로세스 없음). `<JSON 파일>`은 설치·서비스 실행 중이고, 파일 내용이 실제 파서를 거친다. 그 밖의 값은 `unreadable`이다.
      - [Tailscale 열기]는 로그 "Test Tailscale: the app would open" 한 줄만 남긴다.
      - 켜져 있고 `missing`이 아니면 `.invalid`로 끝나는 호스트도 Tailscale 주소로 본다(2단계 구현 확정 — 기본값 `missing`인 다른 UI 테스트의 오류 화면은 그대로다). 그래서 `rv-smoke.invalid` 빠른 연결로 안내 화면을 만든다(실제 `ts.net` 이름 조회 없음). 같은 이유로 Tailscale 없음의 상태 화면([Tailscale 받기])은 UI 테스트로 만들지 않고 단위 테스트(`SessionViewModelTailscaleTests`·`SessionWorkspaceTailscaleTests`)가 본다.
      - UI 테스트는 JSON 파일을 임시 데이터 폴더에 쓴다(`TailscaleFixture`). 기기 하나는 DNS 이름이 `rv-smoke.invalid`이고 오프라인이다.
    - `REMOTEVIEW_TEST_RDP_HOST=on|off|home|unknown`(Debug 전용): '원격 데스크톱 받기' 행을 고정한다(스냅샷이 PC마다 달라지지 않게).
    - UI 테스트(2a–2c, 세 클래스 15개 사례) — 2026-12-21에 작성했고 **2026-12-24에 처음 돌려 모두 통과했다**. 처음 실행에서 테스트 쪽 한 곳을 고쳤다: 앱 로그는 열거형 값을 따옴표로 쓴다(`Tailscale hint "Stopped"`). 각 테스트는 두 스위치의 시작 Warning을 먼저 기다린다(`RemoteAccessTests.WaitForSwitches` — Release 빌드는 스위치를 무시하므로 그 전에 멈춘다). 링크는 누르지 않는다(브라우저·Windows 설정이 열린다). [Tailscale 열기]만 누른다(스위치는 로그만 남긴다).
      - `RemoteAccessTests`
        1. `Settings_ShowsThisPcAndTheGuide`(라이트·다크, 픽스처 `Running`): 시작 뒤와 설정 모달을 연 뒤 "Tailscale checked" 0줄 → 섹션을 연 뒤 1줄. 연결됨 행(이 PC 이름, `1.0.0.0`, "같은 계정의 기기 3대(온라인 2대)"), [Tailscale 열기] 있음·[다운로드 페이지] 없음, RDP 켜짐(포트 3389). 링크 넷이 있고 보안 수칙 네 문구가 보인다 → 스냅샷 → 섹션을 끝까지 내려 준비 순서와 보안 수칙 → 스냅샷 `settings-remote-access-guide`(2026-12-24 추가) → [Tailscale 열기](로그 1줄) → [다시 확인](확인 2줄) → 로그에 기기 이름·`100.64.0`·tailnet 없음.
        2. `Settings_TailscaleStopped_OffersToOpenIt`(라이트·다크, `stopped` + RDP `off`): "꺼져 있음 · Tailscale 앱에서 켜세요.", [Tailscale 열기], RDP 꺼짐과 [원격 데스크톱 설정 열기] → 스냅샷.
        3. `Settings_NoTailscale_HomeEdition`(라이트·다크, `missing` + RDP `home`): "없음 · 두 PC 모두에 필요합니다.", 버전 "없음", [다운로드 페이지], Home 문구 → 스냅샷 → ~~빠른 연결·새 연결에 [Tailscale 기기] 없음~~ 2026-12-21 리뷰 반영(m4): 새 연결에 [Tailscale 기기]가 있다 → 빠른 연결의 [Tailscale 기기] → 기기 모달 "이 PC에 Tailscale이 없습니다", [다운로드 페이지]·[외부 접속 준비] 있음(누르지 않음), [다시 확인]·목록 없음, [선택] 흐림 → 스냅샷 `tailscale-devices-missing` → [외부 접속 준비] → 설정이 '외부 접속'으로 기기 모달 위에 열림 → 설정·기기 모달·빠른 연결을 차례로 닫음.
      - `TailscaleDevicesTests`
        1. `Editor_PicksADevice_FillsHostAndName`(라이트·다크): 새 연결의 [Tailscale 기기] → 스냅샷 → 모달(온라인·Windows·이름 순 세 기기, 미리보기 FQDN, 푸터 "기기 3대") → 스냅샷 → [선택] → 호스트 FQDN, 이름 `rv-test-home`, 포트 3389 그대로, 호스트 칸에 포커스 → 취소·버리기, 저장되지 않음.
        2. `QuickConnect_PicksADevice_FillsTheAddress`(라이트): 'IP 주소' → `100.64.0.11` → 주소 칸만 채워지고 포커스가 그 칸, 연결 없음("connecting to" 0줄).
        3. `Picker_Stopped_ShowsTheCause`(라이트·다크, `stopped`): "Tailscale이 꺼져 있습니다", [Tailscale 열기]·[다시 확인], 목록·[다운로드 페이지] 없음, [선택] 흐림 → 스냅샷 → [Tailscale 열기](로그 1줄).
      - `TailscaleHintTests`
        1. `QuickConnect_TailscaleStopped_ErrorScreenOffersToOpenIt`(라이트·다크, `stopped` + 빠른 연결 `rv-smoke.invalid`): 오류 화면 안내 "이 PC의 Tailscale이 꺼져 있습니다. …", [Tailscale 열기](주)·[다시 연결], [Tailscale 받기]·[외부 접속 준비] 없음, "오류 코드 260" → 빠른 연결 모달을 열었다 닫으면(포커스를 돌려줌) [Tailscale 열기]에 포커스 → 스냅샷 → [Tailscale 열기](로그 1줄), 로그 `Tailscale hint "Stopped"`, "connecting to" 1줄(연결은 그대로 시작했다).
        2. `PeerOffline_ErrorScreenSaysSo_AndOpensTheGuide`(라이트·다크, 픽스처 `SmokeHostOffline`): "상대 PC(rv-smoke)가 Tailscale에 연결되어 있지 않습니다(마지막 연결 …", [다시 연결](주)·[외부 접속 준비] → 모달을 열었다 닫으면 [다시 연결]에 포커스 → 스냅샷 → [외부 접속 준비] → 설정이 '외부 접속'으로 열림 → 로그 `Tailscale hint "PeerOffline"`, 픽스처의 기기 이름·주소·tailnet 없음(`RemoteAccessTests.AssertNoDeviceInTheLog` — 기기 모달의 두 흐름도 2026-12-24부터 본다).
      - 기존 `SnapshotTests`의 RDP '직접 입력'이 스크롤 없이 들어가는지 단언은 그대로 통과해야 한다([Tailscale 기기]는 레이블 줄에 있어 폼 높이가 늘지 않는다). 2026-12-21 리뷰 반영(m4) 뒤로 링크가 늘 보이므로 두 맞춤 단언(web-01 편집, 새 연결 '직접 입력')의 필드 목록에 `PickTailscaleDevice`를 더했다 — 링크도 보이는 영역 안에 있어야 한다. 그래서 기존 `connection-editor-*`·`quick-connect-*` 스냅샷에도 링크가 보인다. 2026-12-24(M8 리뷰 n10): 링크가 있어도 호스트 칸과 포트 칸이 같은 줄에 있음(위·아래 1px 안)을 같은 두 화면에서 단언한다.
    - 스냅샷(라이트/다크, 2a–2c — 2026-12-24에 처음 찍고 검토했다): `settings-remote-access`, `settings-remote-access-guide`(같은 섹션을 끝까지 내린 화면, 2026-12-24 추가), `settings-remote-access-stopped`, `settings-remote-access-missing`(Home 포함), `tailscale-devices`, `tailscale-devices-stopped`, `tailscale-devices-missing`(리뷰 반영 m4), `connection-editor-tailscale`([Tailscale 기기]가 보이는 RDP 새 연결), `session-tailscale-stopped`, `session-tailscale-offline`. 이름 끝에 `-light`·`-dark`가 붙는다.
    - 실제 두 집 PC·Tailscale 계정·실제 RDP는 수동 QA-50–54로만 확인한다.
  - 앱은 `REMOTEVIEW_DATA_DIR=%TEMP%\RemoteView.UiTests\<guid>`로 실행하고 더미 데이터(`.test`/`.invalid` 호스트)를 심는다. 실제 %APPDATA%는 쓰지 않으며, 테스트가 띄운 프로세스는 테스트가 끝날 때 닫는다(응답이 없을 때만 그 프로세스를 종료).
  - 잠긴 데스크톱은 화면이 검게 캡처된다. 스냅샷 테스트는 단색 캡처를 실패로 보고한다(UI 조작 테스트는 잠금 상태에서도 동작하지만 키보드 흐름 테스트는 잠금 해제가 필요하다).
  - UI 테스트 프로젝트들은 데스크톱을 공유하므로 verify.ps1 Full은 프로젝트를 하나씩(`-m:1`) 실행한다.
- rv-ui-dev와 rv-reviewer는 Read 도구로 PNG를 직접 열어 보고 DESIGN-SYSTEM §7 점검표로 평가한다.
- 디자인 스냅샷(`artifacts/screenshots`)에는 실 세션 화면을 넣지 않는다(개인정보). 실 서버 통합 테스트(§4)의 원격 화면 캡처는 `artifacts/integration`에만 남는다(커밋하지 않음, 검토 뒤 지운다).

## 4. 실 서버 자동 테스트 (Integration)

### 4.1 환경 변수 (커밋 금지)

`RV_TEST_RDP_HOST`, `RV_TEST_RDP_PORT`(선택), `RV_TEST_RDP_USER`, `RV_TEST_RDP_PASSWORD`, `RV_TEST_RDP_DOMAIN`(선택)

- 변수가 없으면 Integration 테스트는 Skip되며 사유를 표시한다.
- 값은 실행하는 셸에만 둔다. 파일·스크립트·문서·커밋에 적지 않는다. 서버는 §5.1-1과 같다(이 PC로는 연결하지 않는다).
- 테스트는 암호를 환경 변수에서 읽어 앱의 암호 입력란(또는 Rdp 계층의 보호된 값)에만 넣는다. 테스트 출력·실패 메시지는 암호(와 호스트·사용자 이름)를 가리고, 앱이 쓴 파일(로그 전체, connections.json, settings.json)에 암호가 있으면 실패한다.

### 4.2 실행

빌드한 뒤 잠기지 않은 데스크톱에서 실행한다. 앱 창이 떠서 화면을 캡처하므로 실행하는 동안 마우스·키보드를 쓰지 않는다.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1 -Mode Build
$env:RV_TEST_RDP_HOST = '<서버>'; $env:RV_TEST_RDP_USER = '<사용자>'; $env:RV_TEST_RDP_PASSWORD = '<암호>'
# 선택: $env:RV_TEST_RDP_PORT = '<포트>'; $env:RV_TEST_RDP_DOMAIN = '<도메인>'
dotnet test tests/RemoteView.UiTests --no-build --filter "FullyQualifiedName~RealServer" --logger "console;verbosity=detailed"   # 앱 종단 간
dotnet test tests/RemoteView.Rdp.Tests --no-build --filter "FullyQualifiedName~RealServer" --logger "console;verbosity=detailed"  # Rdp 계층
Remove-Item Env:RV_TEST_RDP_*
```

### 4.3 앱 종단 간 테스트 (`RealServerTests`, LY-07 마무리 2026-12-19)

- 준비: `REMOTEVIEW_DATA_DIR`를 임시 폴더로 두고 앱을 띄운다. 연결 편집에서 저장 연결 `rv-real-server`를 만든다(자격 증명 '직접 입력', 암호 입력란에 암호, 보안 '상위 설정 사용' 끔 → 서버 인증 '연결' — 인증서 경고 창이 테스트를 막지 않게. 경고 자체는 QA-14). 연결 목록에서 연다. 탭 상태가 '연결됨'이 될 때까지 최대 90초 기다린다(오류·끊김이면 그 자리에서 실패하고 상태 화면 요약과 로그의 상태 줄을 보여 준다).
- 연결된 채로 진행: 프리셋 탭 → 좌우 → 2 × 2 → 1 + 2 → 탭 → 좌우에서 세션 작업 '다른 패널로 이동'(패널이 둘 있어야 한다) → 연결 목록·설정 모달 열고 닫기 → '새 창으로 분리' → '메인 창으로 합치기' → 다시 분리 → 분리 창 닫기 → 탭 → 메인 창 240 × 120px 줄이기 → 종료 → 종료 확인.
- 단계마다 확인: 탭이 '연결됨', 로그에 끊김·자동 재연결·Error·Disconnected 전이·치명적 오류 줄이 없음, "Rdp host handle created" 1·"destroyed" 0, 원격 화면 캡처가 단색·투명이 아님(8px 격자 표본의 색 12가지 이상, 가장 흔한 색 97% 이하. 로그인 직후 첫 화면은 60초까지 기다린다). 캡처는 `artifacts/integration/app-real-<단계>.png`.
- 창 크기(SS-06): 줄인 뒤 20초 안에 로그에 새 "remote desktop {W}x{H}" 줄이 나오고, 그 크기가 호스트의 물리 크기(가로는 짝수)와 4px 안에서 같아야 한다.
- 종료: 확인 질문 "활성 세션 1개를 닫고 종료할까요?" → 로그의 끊김이 종료 한 번뿐이고 사유가 LocalUser, "destroyed" 1, "RemoteView stopped (exit code 0)", 처리되지 않은 예외 없음.
- 출력: 단계별 한 줄(상태, 호스트 핸들 수, 원격 해상도, 캡처 통계와 파일 이름. 동적 해상도가 Reconnect(w, h)·SmartSizing으로 대체되었으면 그 횟수). 접속 정보는 출력하지 않는다.
- 수동 QA 가운데 이 테스트가 자동으로 덮는 부분: QA-11의 프리셋·패널 이동·모달(각 1회), QA-33의 연결된 세션 분리·합치기·창 닫기(1회), QA-10의 창 크기, QA-18의 세션 1개 종료. 반복 횟수(10회), 원격 입력, 세션 여러 개, 다중 모니터·배율, 전체 화면은 그 항목의 수동 QA로 확인한다.
- 로컬 확인(2026-12-19): 변수 없이 Skip. 흐름만 보려고 `rv-smoke.invalid`와 더미 값으로 실행하면 연결 단계에서 의도대로 실패한다(DNS 오류 260, 편집기·목록 조작은 통과).

## 5. 수동 QA 체크리스트 (실 서버)

로그인된 실제 세션이 있어야 확인할 수 있는 것을 모두 여기에 둔다. 로컬에서 확인할 수 있는 부분(설정 매핑, 상태 머신, 레이아웃, `rv-smoke.invalid` 연결)은 자동 테스트가 맡는다.
결과는 PROGRESS.md 작업 로그에 날짜, 서버 OS, 클라이언트 OS·배율과 함께 항목별 ✔/✘로 적는다. ✘이면 증상과 §5.1-6의 로그 줄을 함께 적는다. 원격 화면 캡처는 개인정보가 없을 때만 남긴다.

### 5.1 공통 준비

1. **서버**: 원격 데스크톱을 켠 Windows Server 2016 이상 또는 Windows 10/11 Pro를 쓴다. **이 PC(localhost, 127.x.x.x, 이 PC 이름)로는 연결하지 않는다.** 지금 쓰고 있는 콘솔 세션이 끊길 수 있다.
2. **세션이 2–3개 필요한 항목**(QA-11, 18, 19, 22)은 서로 다른 서버를 쓰거나, Windows Server에서 서로 다른 계정을 쓴다. 같은 계정으로 같은 서버에 두 번 연결하면 서버가 앞 세션을 끊는다(다른 연결로 대체됨). Windows 10/11은 원격 세션을 하나만 허용한다.
3. **앱 실행**: 평소 연결 목록과 섞이지 않게 QA용 데이터 폴더를 쓴다.

   ```powershell
   $env:REMOTEVIEW_DATA_DIR = "$env:TEMP\RemoteView.QA"
   dotnet run --project src/RemoteView.App
   ```

   로그는 `%TEMP%\RemoteView.QA\logs\remoteview-<날짜>.log`에 남는다. 데이터 폴더를 지정하지 않으면 `%LOCALAPPDATA%\RemoteView\logs`에 남는다.
4. **연결 만들기**: 사이드바 [새 연결](Ctrl+N)에서 이름·호스트(·포트)를 넣고, 자격 증명 '직접 입력'에 사용자 이름·암호를 넣어 [저장]한다. [연결 목록](Ctrl+K)에서 더블클릭하거나 Enter를 누르면 연결된다. 옵션은 같은 편집 창의 '디스플레이'·'로컬 리소스'·'보안'에서 '상위 설정 사용'을 끈 뒤 바꾼다. **열려 있는 세션은 [다시 연결]해야 바꾼 설정이 적용된다.**
5. **원격 화면에 포커스가 있으면 앱 단축키(Ctrl+K, Ctrl+L …)는 원격으로 간다.** 사이드바 버튼을 마우스로 누르거나 Ctrl+Alt+←로 포커스를 뺀 뒤 쓴다.
6. **로그 확인**(PowerShell):

   ```powershell
   $log = "$env:TEMP\RemoteView.QA\logs\*.log"
   Select-String $log -Pattern 'Rdp host handle (created|destroyed)'  # 세션마다 created 1줄. 탭을 닫기 전에는 destroyed 0줄
   Select-String $log -Pattern 'Session \S+: \w+ -> \w+'               # 세션 상태 전이 (예: Connected -> Reconnecting)
   Select-String $log -Pattern 'disconnected: reason'                  # 끊김 사유 코드(reason, extended)
   Select-String $log -Pattern 'remote desktop \d+x\d+'                # 원격 해상도가 바뀔 때마다 한 줄(SS-06)
   Select-String $log -Pattern 'falling back|not applied|failed'       # 동적 해상도 대체, 설정·호출 실패
   ```

7. **원격 해상도 확인**: 사이드바 [세션 작업](Ctrl+.)의 정보 카드 '해상도'를 본다. 전체 화면에서는 원격 PowerShell에서 `Add-Type -AssemblyName System.Windows.Forms; [System.Windows.Forms.Screen]::PrimaryScreen.Bounds`를 실행한다.
8. **서버 쪽 끊김·재연결 기록**: 서버 이벤트 뷰어의 응용 프로그램 및 서비스 로그 → Microsoft → Windows → TerminalServices-LocalSessionManager → Operational을 본다. 테스트 중에 이벤트 24(세션 연결 끊김)나 25(세션 다시 연결됨)가 생겼다면 세션이 끊겼다가 다시 이어진 것이다.

### 5.2 항목 목록

'단계'가 M3이면 MVP 범위다. ROADMAP M3의 수동 QA 목록(QA-01–08, 10–14, 18)에 테스트 단계에서 QA-17, 19–27을, 리뷰 수정(2026-12-18)에서 QA-28을 더했다. Google 원격(M7)은 QA-40–49를 쓴다(그 앞 번호는 다른 단계용으로 남긴다). 외부 접속(M8)은 QA-50–59를 쓴다.

| ID | 관련 | 항목 | 단계 |
| --- | --- | --- | --- |
| QA-01 | RD-01 | 클립보드 텍스트 양방향 | M3 |
| QA-02 | RD-01 | 클립보드 이미지 양방향 | M3 |
| QA-03 | RD-01 | 클립보드 파일 양방향 | M3 |
| QA-04 | RD-03 | 드라이브 리디렉션(모든 드라이브 + 나중에 연결한 드라이브) | M3 |
| QA-05 | RD-03 | 프린터 리디렉션 | M3 |
| QA-06 | RD-03 | 오디오 재생 3가지, 마이크 | M3 |
| QA-07 | SS-10, RD-R13 | Windows 키 조합 3가지(Win 키, Alt+Tab) | M3 |
| QA-08 | SS-08, RD-B01 | 전체 화면 진입·복귀, 연결 바(고정·최소화·복원) | M3 |
| QA-09 | SS-09 | 다중 모니터 전체 화면 | M5 (MVP 밖) |
| QA-10 | SS-06, RD-B07 | 동적 해상도(창 크기·프리셋·분할선·숨은 탭) | M3 |
| QA-11 | LY-04, SH-02 | 연결된 세션 보존(탭 전환·패널 이동·프리셋·모달 각 10회) | M3 |
| QA-12 | SS-04, RD-B05 | 끊김 사유, 정상 종료와 오류 구분, [다시 연결] | M3 |
| QA-13 | SS-05, RD-E04, RD-B06 | 자동 재연결과 재연결 중 표시 | M3 |
| QA-14 | RD-05, RD-S01 | 서버 인증(인증서 경고) 3가지 | M3 |
| QA-15 | RD-06 | RD 게이트웨이 | M5 (MVP 밖) |
| QA-16 | RD-08, RD-C05 | 관리 세션(/admin) | M5 (편집 UI는 있음) |
| QA-17 | NFR-05, RD-D04 | 150% 배율, 배율이 다른 모니터로 이동 (4단계: M4·M7 화면, 5단계: 다른 배율 모니터에서 새로 연 앱 안 세션 — 둘 다 서버 불필요) | M3 (4·5단계 M4·M7) |
| QA-18 | SS-11, SS-01, RD-B04 | 연결된 탭 닫기, 세션 3개 연결 상태에서 종료 | M3 |
| QA-19 | NFR-01 | 시작 시간, 유휴 메모리, 세션당 메모리 | M3 (측정·기록) |
| QA-20 | SS-10, RD-B02 | Ctrl+Alt+←/→ 포커스 해제 | M3 |
| QA-21 | SS-07, RD-B03 | Ctrl+Alt+Del 전달 | M3 |
| QA-22 | LY-02, SH-04 | 원격 화면 클릭으로 패널 활성화 | M3 |
| QA-23 | RD-05, RD-S02 | NLA 없는 연결의 원격 로그온 화면 | M3 |
| QA-24 | SH-02 | 모달·탭 전환 뒤 원격 세션으로 포커스 복귀 | M3 |
| QA-25 | CM-06 | 빠른 연결의 Windows 자격 증명 창, '연결 저장' | M3 |
| QA-26 | CM-01, RD-C03 | 저장한 암호로 자동 로그인, 복호화 실패 시 Windows가 묻기 | M3 |
| QA-27 | RD-02 | 고정 크기·확대/축소·그대로 두기·색 깊이 | M3 |
| QA-28 | M0 V1, SH-04 | 원격 화면이 반투명하게 비치지 않는다(라이트·다크, 창 활성·비활성) | M3 |
| QA-29 | CM-09 | mRemoteNG 실제 confCons.xml 가져오기: 요약 숫자, 상속·옵션 값, 마스터 암호, 저장한 암호로 연결, 원본 무변경 | M4 (6b, 가져오기 UI 완료) |
| QA-30 | CM-10 | .rdp 내보내기·가져오기: 실제 저장·폴더·열기 대화 상자, mstsc로 열기와 mstsc가 저장한 파일 가져오기(서버 불필요), 내보낸 파일로 연결(서버 필요) | M4 (6a 내보내기, 6b 가져오기) |
| QA-31 | CM-11 | 백업 목록·복원, 손상·새 버전 파일의 복원 안내와 보존, 잠긴 파일 (서버 불필요) | M4 (5단계) |
| QA-32 | CM-07, CM-05 | 프로필 변경·삭제가 그 프로필을 쓰는 연결(폴더를 거친 연결 포함)에 반영, 일괄 연결 (실 서버) | M4 (5단계, 일괄 연결은 6단계 이후) |
| QA-33 | LY-07 | 분리 창: 다른 모니터·배율이 다른 모니터·최대화·전체 화면, 연결된 세션 분리·복귀 10회 유지 | M3 (LY-07) |
| QA-40 | GR-02, GR-01 | Google 원격 브라우저 창(비상용, 2026-12-21): 세션 작업 '브라우저로 열기', [창으로 이동], 창 닫힘 감지, [앱 안에서 다시 열기], 탭 닫기·앱 종료 때 그 창만 닫기 — GR-S0 S0-2·S0-5를 앱으로 확인 (Google 계정과 이 PC가 아닌 PC의 CRD 호스트 필요) | M7 |
| QA-41 | GR-03, GR-04, GR-05 | Google 원격 앱 안(WebView2, 주 경로 — 2026-12-21부터 항상 앱 안): '브라우저 창'으로 저장된 연결도 앱 안, 로그인 또는 차단 안내, 입력·클립보드, 탭 전환·패널 이동·분리 동안 유지, 포커스 해제, 빠른 연결·장치 목록, 장치 링크 잡기, 새 창으로 연 장치(앱 안 새 탭, 2026-12-21 리뷰 반영. 요청한 창에 열리고 마우스 없이 바로 입력, 2026-12-24 재리뷰), 로그인 정보 지우기 — GR-S0 S0-1·S0-3·S0-4를 앱으로 확인 | M7 |
| QA-42 | GR-06, GR-07 | 필요한 구성 요소 점검(WebView2 런타임 필수, 브라우저·CRD 호스트 선택)과 공식 다운로드 페이지, 설정 'Google 원격'(실행 방식·브라우저 선택 없음) (서버 불필요) | M7 |
| QA-43 | GR-04 | 장치 링크 붙여넣기와 클립보드 제안 (서버 불필요) | M7 |
| QA-44 | GR-08 | 비밀 정보(암호·PIN 미저장, 로그), 앱 안 탐색 제한, 로그인 정보 지우기 | M7 |
| QA-50 | VP-02, VP-04 | 외부 접속 종단: 두 집 PC를 Tailscale로 묶고 [Tailscale 기기]로 만든 연결로 RDP(이름·IP, 밖의 네트워크), 클립보드·해상도, 빠른 연결 — VP-S0 S0-2를 앱으로 확인 (두 집 PC와 Tailscale 계정 필요) | M8 |
| QA-51 | VP-03 | 연결 중·실패 안내: 이 PC의 Tailscale 꺼짐·로그아웃, 상대 PC 절전·종료·원격 데스크톱 꺼짐, 연결 중 상대 절전, [Tailscale 열기]·[외부 접속 준비], 인증 오류에는 안내 없음 — VP-S0 S0-5·S0-7 | M8 |
| QA-52 | VP-01, VP-04 | 설정 '외부 접속': Tailscale 없음·꺼짐·로그아웃·연결됨, Pro·Home·원격 데스크톱 꺼짐, 링크 4개(다운로드·공식 안내·원격 데스크톱 설정·전원 설정), 보안 수칙 넷, 다운로드 링크 세 곳(설정·기기 모달·상태 화면 [Tailscale 받기], 사용자 결정 2026-12-21) (서버 불필요) | M8 |
| QA-53 | VP-04 | 접속받을 PC: 무인 실행 켬·끔으로 재부팅 뒤 로그인 전 접속, 절전, 방화벽 규칙·Tailscale 네트워크 프로필 — VP-S0 S0-4·S0-6 | M8 |
| QA-54 | VP 공통 | 비밀 정보와 로그: Tailscale 쪽 로그에 기기 이름·IP·tailnet·계정·로그인 링크 없음, 앱이 상태를 바꾸는 Tailscale 명령을 실행하지 않음 | M8 |

### 5.3 항목별 절차

각 항목은 준비 → 단계 → 기대 순서로 적었다. 기대와 다르면 ✘로 기록한다.

#### QA-01 클립보드 텍스트 — RD-01

- 준비: 로컬 리소스의 '클립보드'를 켠다(기본값).
- 단계:
  1. 로컬 메모장에 `RV QA-01 한글 ✓`를 쓰고 Ctrl+C를 누른다. 원격 메모장에서 Ctrl+V를 누른다.
  2. 원격 메모장에 다른 문장을 쓰고 복사한 뒤, 로컬 메모장에 붙여넣는다.
  3. '클립보드'를 끄고 [다시 연결]한 뒤 1을 반복한다.
- 기대: 1·2에서 한글·기호까지 같은 글자가 붙는다. 3에서는 붙지 않는다.

#### QA-02 클립보드 이미지 — RD-01

- 단계:
  1. 로컬에서 Win+Shift+S로 화면 일부를 캡처하고 원격 그림판에서 Ctrl+V를 누른다.
  2. 원격 그림판에서 그림을 선택해 복사하고 로컬 그림판에서 Ctrl+V를 누른다.
- 기대: 양방향 모두 같은 그림이 붙는다.

#### QA-03 클립보드 파일 — RD-01

- 단계:
  1. 로컬 탐색기에서 수 MB 파일 하나를 복사하고 원격 바탕 화면에서 Ctrl+V를 누른다.
  2. 원격 탐색기에서 파일을 복사해 로컬 바탕 화면에 붙여넣는다.
- 기대: 양방향 모두 파일이 전송되고 열린다.

#### QA-04 드라이브 리디렉션 — RD-03

- 단계:
  1. 로컬 리소스의 '로컬 드라이브'를 켜고 [다시 연결]한다.
  2. 원격 탐색기 '내 PC'를 연다. 주소 창에 `\\tsclient\C`를 입력한다.
  3. 연결된 상태에서 로컬에 USB 메모리를 꽂는다.
  4. '로컬 드라이브'를 끄고 [다시 연결]한다.
- 기대: 2에서 'C(<이 PC 이름>)' 같은 리디렉션 드라이브가 보이고 파일을 읽고 쓸 수 있다. 3에서는 잠시 뒤 USB 드라이브도 원격에 나타난다(나중에 연결한 드라이브). 4에서는 리디렉션 드라이브가 없다.

#### QA-05 프린터 리디렉션 — RD-03

- 단계:
  1. 로컬 리소스의 '프린터'를 켜고(기본값) 연결한다. 원격 '설정 → 프린터 및 스캐너'를 연다(또는 원격 PowerShell `Get-Printer`).
  2. 원격 메모장에서 'Microsoft Print to PDF (리디렉션됨 …)'를 골라 인쇄한다.
  3. '프린터'를 끄고 [다시 연결]한다.
- 기대: 1에서 로컬 프린터가 '(리디렉션됨 n)'으로 보인다. 2에서 로컬 PC에 PDF 저장 창이 뜬다. 3에서는 리디렉션된 프린터가 없다.

#### QA-06 오디오 재생·마이크 — RD-03

- 준비: Windows Server는 'Windows Audio' 서비스를 켜야 할 수 있다.
- 단계: '원격 오디오'를 바꿀 때마다 [다시 연결]한 뒤 원격에서 소리를 낸다(예: `C:\Windows\Media`의 .wav 파일 더블클릭).
  1. '이 컴퓨터에서 재생'(기본값)
  2. '원격 컴퓨터에서 재생'
  3. '재생 안 함'
  4. '마이크'를 켜고 원격 '음성 녹음기'로 몇 초 녹음해 재생한다. 그다음 끄고 [다시 연결]한다.
- 기대: 1은 로컬 스피커로 들린다. 2·3은 로컬에서 들리지 않는다. 4에서 켰을 때는 원격 '설정 → 소리 → 입력'에 '원격 오디오'가 있고 녹음에 로컬 마이크 소리가 담긴다. 껐을 때는 입력 장치가 없다.

#### QA-07 Windows 키 조합 — SS-10, RD-R13

- 단계: 로컬 리소스의 'Windows 키 조합 적용'을 바꿀 때마다 [다시 연결]한다. 원격 화면을 클릭한 뒤 Win 키와 Alt+Tab을 누른다.
  1. '이 컴퓨터'
  2. '원격 컴퓨터'
  3. '전체 화면일 때만'(기본값): 창 모드에서 한 번, 전체 화면(QA-08)에서 한 번
- 기대: 1은 로컬 시작 메뉴와 로컬 창 전환이 나온다. 2는 창 모드에서도 원격 시작 메뉴와 원격 창 전환이 나온다. 3은 창 모드에서 로컬, 전체 화면에서 원격으로 간다.

#### QA-08 전체 화면과 연결 바 — SS-08, RD-B01

- 단계:
  1. 연결된 세션에서 사이드바 [전체 화면]을 누른다. 같은 동작: 세션 밖 포커스에서 F11, 세션 안에서 Ctrl+Alt+Break, [세션 작업] → [전체 화면].
  2. 연결 바의 핀을 눌러 고정을 푼다. 마우스를 화면 위쪽 끝으로 가져간다.
  3. 연결 바의 [최소화]를 누른다. 작업 표시줄에서 RemoteView를 누른다.
  4. 연결 바의 [복원](또는 Ctrl+Alt+Break)을 누르고 바로 키를 입력한다.
  5. 레이아웃 '좌우'에서 오른쪽 세션으로 1–4를 반복한다.
  6. 전체 화면에서 연결 바의 [닫기]를 누른다.
- 기대:
  - 1: 원격 화면이 현재 모니터 전체를 덮고, 위쪽 가운데에 연결 바(핀·이름·최소화·복원·닫기)가 보인다. 1초 안에 원격 해상도가 모니터 해상도와 같아지고(검은 여백·스크롤 없음, §5.1-7) 원격 배율이 그 모니터 배율과 같다(150% 모니터면 150%). 해상도가 패널 크기 그대로면 ✘로 기록한다. 진입할 때 동적 해상도면 `Screen.FromControl`과 모니터 DPI로 맞추도록 구현했다(2026-12-18 리뷰 수정, 실 서버 미확인). 모니터가 둘이면 창이 있는 모니터에서 전체 화면이 되는지도 본다.
  - 2: 연결 바가 위로 숨고, 위쪽 끝에 마우스를 대면 다시 나온다.
  - 3: RemoteView 창 전체가 작업 표시줄로 내려가고, 다시 누르면 전체 화면 세션으로 돌아온다.
  - 4·5: 원래 패널, 같은 탭 위치로 돌아온다. 1초 안에 원격 해상도가 패널 크기로 돌아오고, 입력이 바로 원격으로 간다.
  - 6: 앱은 계속 실행된다. 그 탭에 '연결이 끊어졌습니다' 화면이 나오는지 실제 동작을 기록한다.

#### QA-09 다중 모니터 전체 화면 — SS-09 (M5, MVP 밖)

- MVP의 전체 화면은 현재 모니터 하나만 쓴다. M5에서 `UseMultimon`을 구현한 뒤 확인한다.

#### QA-10 동적 해상도 — SS-06, RD-B07

- 준비: 디스플레이는 기본값('창에 맞춤' + '창 크기가 바뀌면: 해상도 맞춤')으로 둔다.
- 단계: 아래 동작마다 손을 뗀 뒤 원격 화면과 [세션 작업]의 해상도를 본다.
  1. 창 가장자리를 끌어 몇 번 줄이고 늘린다. 최대화했다가 복원한다.
  2. 사이드바 [레이아웃]에서 탭 → 좌우 → 2 × 2 → 1 + 2 → 탭 순서로 바꾼다.
  3. '좌우'에서 가운데 분할선을 끌고, 분할선을 더블클릭한다(균등).
  4. '좌우'에서 한 패널에 탭 2개를 둔다. 숨은 탭이 있는 상태에서 창 크기를 바꾼 뒤 그 탭을 누른다.
  5. (선택) 동적 해상도를 지원하지 않는 서버(Windows Server 2012 이하)에서 1을 한다.
- 기대:
  - 1–4: 손을 뗀 뒤 1초 안에 원격 화면이 패널을 꽉 채운다(검은 여백·스크롤 막대·잘림 없음). 해상도가 그 패널의 물리 픽셀 크기와 같고 너비는 짝수다. 연결이 끊기거나 재연결 화면이 나오지 않는다. 로그에 'falling back'이 없다.
  - 5: 잠깐 다시 연결되며 크기가 맞춰지거나(로그 'falling back to Reconnect(w, h)'), 화면이 확대/축소되어 패널에 맞는다('falling back to smart sizing'). 세션이 끊기지는 않는다.

#### QA-11 연결된 세션 보존 — LY-04, SH-02

- 준비: 세션 A·B를 서로 다른 서버에 연결한다(§5.1-2). 두 원격 모두 메모장을 열고 글자를 조금 쓴다. 로그에 'Rdp host handle created'가 2줄, 'destroyed'가 0줄인지 확인한다.
- 단계: 아래 동작마다 두 원격 메모장에 한 글자씩 입력해 본다.
  1. 탭 전환 10회: 레이아웃 '탭'에서 A·B 탭을 번갈아 10번 누른다.
  2. 패널 이동 10회: 레이아웃 '좌우'에서 B 탭을 다른 패널의 탭 줄(또는 빈 패널)로 끌어 놓기를 5번 왕복한다. 그중 절반은 [세션 작업] → '다른 패널로 이동'으로 한다.
  3. 프리셋 변경 10회: 사이드바 [레이아웃]에서 1–5를 두 바퀴 고른다(숫자 키 또는 클릭).
  4. 모달 10회: [연결 목록]·[설정]·[세션 작업]·[레이아웃]·[새 연결]을 열었다가 Esc나 [닫기]로 닫기를 10번 한다.
- 기대:
  - 어느 단계에서도 재연결 표시, 끊김·오류 화면이 나오지 않는다. 탭과 연결 목록의 상태 점은 계속 초록(연결됨)이다.
  - 원격 메모장 내용이 그대로이고 입력이 계속 된다. 화면이 검게 남거나 잔상이 생기지 않는다.
  - 로그의 'Rdp host handle created'는 2줄, 'destroyed'는 0줄 그대로다. 세션 상태 전이(§5.1-6)는 세션마다 처음의 'Idle -> Connecting', 'Connecting -> LoggingOn', 'LoggingOn -> Connected'뿐이다('Layout … -> …' 줄은 프리셋 변경 기록이라 상관없다). LoggingOn은 2026-12-18 리뷰 수정으로 생긴 로그인 단계다.
  - 서버에 이벤트 24·25가 생기지 않는다(§5.1-8).

#### QA-12 끊김 사유와 정상 종료 구분 — SS-04, RD-B05

- 단계:
  1. 없는 호스트: [빠른 연결]에 `qa-nothing.invalid`를 넣는다.
  2. 연결할 수 없는 서버: 서버를 끄거나 서버 방화벽의 '원격 데스크톱' 규칙을 끈 뒤 연결한다.
  3. 잘못된 암호(NLA 켬): 저장한 암호를 틀리게 바꿔 연결한다.
  4. 로그인한 뒤 정상 종료 네 가지를 차례로 한다.
     - a. [세션 작업] → [연결 끊기]
     - b. 원격 시작 메뉴 → 로그아웃
     - c. 원격 시작 메뉴 → 사용자 → 연결 끊기(Windows Server)
     - d. 서버 관리자가 `query session`으로 세션 ID를 찾아 `logoff <ID>`를 실행한다(또는 다른 PC에서 같은 계정으로 연결한다).
  5. 각 화면에서 [다시 연결]을 누른다.
- 기대:
  - 1: '원격 컴퓨터에 연결할 수 없습니다' + Windows 설명 + '오류 코드 260'
  - 2: '원격 컴퓨터에 연결할 수 없습니다' + 오류 코드(516·264 등)
  - 3: Windows가 자격 증명을 다시 묻거나(다시 입력하면 로그인된다) '로그인하지 못했습니다' + 오류 코드
  - 4a: '연결이 끊어졌습니다'(오류 아이콘·오류 코드 없음). 4b·4c: '원격 컴퓨터에서 세션을 끝냈습니다'. 4d: '서버가 연결을 끊었습니다'
  - 5: 같은 탭에서 다시 연결되어 로그인 후 원격 화면이 나온다.
  - 어느 경우에도 앱과 다른 세션은 정상이다.
- 기록: 경우마다 로그의 'disconnected: reason …, extended …' 값을 PROGRESS.md에 적는다(끊김 분류표 검증, M0 결과 §4).

#### QA-13 자동 재연결 — SS-05, RD-E04, RD-B06

- 준비: 세션 하나를 연결하고 원격 메모장에 글자를 쓴다. 서버가 VM이면 하이퍼바이저에서 VM 네트워크를 끊는 것이 가장 쉽다.
- 단계:
  1. 네트워크를 10초 끊었다가 다시 잇는다(서버 VM 네트워크 연결 끊기, 또는 클라이언트 Wi-Fi 끄기·랜선 뽑기. 이 PC로 다른 원격 작업 중이면 하지 않는다).
  2. 네트워크를 3분 넘게 끊는다(재시도 20회 초과). 네트워크가 돌아오면 [다시 연결]을 누른다.
- 기대:
  - 1: 몇 초 안에 원격 화면 위에 ActiveX의 '다시 연결하는 중'(시도 횟수) 표시가 나온다. 탭과 [연결 목록]의 상태 점이 연결 중 색(주황/노랑)이고, 탭 툴팁의 상태가 '다시 연결하는 중'이다. 네트워크가 돌아오면 다시 로그인하지 않고 이어진다. 메모장 내용이 그대로이고, 상태 점은 초록, 툴팁의 연결 시간은 처음부터 이어진다. 로그에 'auto-reconnecting … attempt'와 'auto-reconnected'가 있다.
  - 2: '원격 컴퓨터에 연결할 수 없습니다' 오류 화면이 나오고 앱은 정상이다. [다시 연결]로 이어진다.

#### QA-14 서버 인증(인증서 경고) — RD-05, RD-S01

- 준비: 서버의 기본(자체 서명) 인증서를 그대로 둔다. 전에 이 서버에 '다시 묻지 않음'으로 연결했다면 `HKCU\Software\Microsoft\Terminal Server Client\Servers\<서버>`의 `CertHash` 값을 지운다.
- 단계:
  1. 보안 → '서버 인증에 실패하면' = '경고 표시'(기본값)로 연결한다. 경고 창에서 [아니요]를 누른 뒤, [다시 연결]해서 이번에는 [예]를 누른다.
  2. '연결하지 않음'으로 바꿔 [다시 연결]한다.
  3. '경고 없이 연결'로 바꿔 [다시 연결]한다.
- 기대: 1에서 "원격 컴퓨터의 ID를 확인할 수 없습니다" 창이 뜬다. [아니요]면 연결되지 않고 앱은 정상이며, [예]면 연결된다. 2는 경고 없이 연결이 거부되고 오류 화면에 사유가 나온다. 3은 경고 없이 연결된다.

#### QA-15 RD 게이트웨이 — RD-06 (M5, MVP 밖)

- 게이트웨이 편집 UI는 M5다(지금은 모델·매퍼만 있다). M5에서 게이트웨이를 거쳐 연결해 확인한다.

#### QA-16 관리 세션 — RD-08, RD-C05 (M5, 편집 UI는 있음)

- 단계: 보안 → '관리 세션 (/admin)'을 켜고 RD 세션 호스트(RDS 역할) 서버에 연결한다.
- 기대: RDS 라이선스와 관계없이 관리 세션으로 연결된다. 일반 서버에서는 연결만 확인한다.

#### QA-17 150% 배율, 배율이 다른 모니터 — NFR-05, RD-D04

- 단계:
  1. 로컬 '설정 → 디스플레이 → 배율'을 150%로 두고 RemoteView를 실행해 사이드바, 탭, 모달(연결 편집·설정)을 연다.
  2. 같은 상태에서 연결하고 [세션 작업]의 해상도와 원격 '설정 → 디스플레이 → 배율'을 본다.
  3. 모니터가 둘이면 배율이 다른 모니터(100% ↔ 150%)로 창을 끌어 옮긴다. 하나뿐이면 연결된 상태에서 로컬 배율을 100%로 바꾼다.
  4. (M4·M7 화면, 2026-12-20 추가, 서버 불필요) 같은 150% 상태에서 아래 화면을 차례로 연다. 연결은 2–3개 만들어 두면 된다(호스트는 아무 이름, 연결하지 않음).
     - [새 연결](Ctrl+N): 'RDP'에서 자격 증명 '직접 입력'을 고른 '기본' 섹션, 종류 'Google 원격'을 고른 폼(WebView2 런타임이 없으면 구성 요소 안내까지. 2026-12-21부터 실행 방식은 없다)
     - [연결 목록](Ctrl+K): Ctrl+클릭으로 두 행 선택, ⋯ 메뉴, 행을 오른쪽 클릭한 메뉴, '최근' 보기, 폴더 행의 [편집](폴더 편집 모달의 '기본'·'자격 증명')
     - [설정](Ctrl+,): '자격 증명 프로필'(→ [새 프로필]), '가져오기/내보내기', '백업', 'Google 원격'(→ [구성 요소 점검…])
     - '가져오기/내보내기' → '.rdp 파일 가져오기'의 [파일 선택…]로 .rdp 파일 하나를 골라 가져오기 모달의 미리 보기까지 연 뒤 [취소]
     - [빠른 연결](Ctrl+Q)에 `https://remotedesktop.google.com/access/session/abc`를 넣은 상태(연결하지 않는다)
  5. (M7 앱 안 세션, 2026-12-20 재리뷰 2회차 m3 추가, 서버·Google 계정 불필요 — 앱 안 세션의 장치 목록·로그인 페이지까지만 본다. 로그인하지 않아도 된다) 배율이 다른 모니터가 둘(100%·150%)이면: 메인 창을 100% 모니터에 두고 앱 안 연결을 하나 연 뒤 닫는다. **메인 창을 150% 모니터로 옮긴 뒤** 앱 안 연결을 새로 연다. 이어서 그 탭을 [새 창으로 분리]해 분리 창을 100% 모니터로 옮기고, 분리 창의 ⋯ [연결 끊기] → [다시 연결]이 새 세션을 만들면(장치 링크를 바꾼 경우, QA-41 5a) 그 세션도 본다. 로그에서 `Select-String $log -Pattern 'start window is over'`를 본다.
- 기대:
  - 1: 아이콘과 글자가 흐리지 않고, 잘리거나 겹치는 곳이 없다(DESIGN-SYSTEM §7).
  - 2: 해상도가 패널의 물리 픽셀 크기(논리 크기 × 1.5)와 같고, 원격 배율이 150%라 원격 글자 크기가 로컬과 비슷하다.
  - 3: 1초 안에 원격 해상도와 배율이 새 모니터에 맞게 바뀌고, UI는 선명하며 세션은 끊기지 않는다.
  - 4: 1과 같다. 연결 편집의 '기본' 섹션은 두 경우 모두 스크롤 막대 없이 모든 칸이 보인다(100%에서는 UI 테스트가 확인한다, §2). 메뉴·모달이 화면 밖으로 넘치지 않는다. 다른 점이 있으면 화면 이름과 캡처(개인정보 없음)를 적는다.
  - 5: 150% 모니터에서 새로 연 앱 안 페이지의 글자·아이콘이 흐리지 않고(확대해서 뭉개진 모양이 아님), 페이지가 탭 영역에 꼭 맞는다(빈 띠나 잘림 없음). 로그의 해당 줄이 "over the MainWindow (150 %; start window 150 %)"처럼 **두 배율이 같다.** 두 배율이 다르거나(예: "150 %; start window 100 %") 페이지가 흐리면 ✘로 적는다 — 숨은 시작 창을 옮겨도 배율이 따라가지 않는다는 뜻이다(GR.md §5.7 '재리뷰 2회차 m3').

#### QA-18 연결된 탭 닫기와 앱 종료 — SS-11, SS-01, RD-B04

- 단계:
  1. 연결된 세션의 탭을 가운데 클릭(또는 탭의 ✕, Ctrl+W)으로 닫는다. 서버에서 `query session`을 실행한다.
  2. 세션 3개를 서로 다른 서버에 연결하고 창의 ✕를 누른다. 확인 창에서 [취소]를 누른다.
  3. 다시 ✕를 누르고 [종료]를 누른다.
  4. 세션 2개를 연결하고, 탭 하나를 닫자마자(1초 안에) 창의 ✕ → [종료]를 누른다.
  5. 전체 화면 세션을 연결 바로 최소화하고, 작업 표시줄의 RemoteView를 우클릭해 '창 닫기' → [종료]를 누른다.
- 기대:
  - 1: 확인 창 없이 2초 안에 탭이 사라진다. 서버의 세션은 '연결 끊김'(로그오프 아님)이다. 로그에 그 세션의 'Rdp host handle destroyed'가 1줄 있다.
  - 2: "활성 세션 3개를 닫고 종료할까요?"가 뜨고, [취소]하면 세 세션이 그대로 연결되어 있다.
  - 3: 5초 안에 창이 닫힌다. 오류 창, '응답 없음', Windows 오류 보고가 없다. 로그 끝에 'RemoteView stopped (exit code 0)'가 있고, 'destroyed'가 세션 수만큼 있으며, 'Unhandled exception'과 'could not be removed' 경고가 없다.
  - 3-1(재리뷰 수정 m2): [종료]를 누른 뒤 창이 닫힐 때까지 사이드바 버튼이 모두 흐려지고(40%) Ctrl+K·Ctrl+Q 같은 단축키로 모달이 열리지 않는다(`AppExitTests`).
  - 4: 크래시 없이 종료되고, 로그에 두 세션 모두 'destroyed'가 있다. 닫는 중인 탭은 확인 창의 세션 수에 들어가지 않고(남은 1개만 묻는다), 종료는 그 탭의 정리가 끝난 뒤에 창을 닫는다(2026-12-18 리뷰 수정 U2: 진행 중인 닫기를 추적한다. 단위 테스트 `SessionCloseRaceTests`). 로그에 'Waiting for 2 sessions to close'가 있고 'destroyed'가 'RemoteView stopped'보다 앞에 있다.
  - 4-1: 4와 같이 하되, 탭을 닫자마자 Ctrl+W로 다른 탭도 닫는다. 두 탭 모두 사라지고 앱은 정상이다(닫기 명령은 동시에 실행된다).
  - 5: 정상 종료된다.

#### QA-19 시작 시간과 메모리 — NFR-01

- 준비: Release로 빌드한다(`dotnet build src/RemoteView.App -c Release`). 재부팅 직후 처음 실행한 값이 콜드 스타트다.
- 단계:

  ```powershell
  $env:REMOTEVIEW_DATA_DIR = "$env:TEMP\RemoteView.QA"
  $exe = "src\RemoteView.App\bin\Release\net10.0-windows\RemoteView.App.exe"
  $sw = [Diagnostics.Stopwatch]::StartNew(); $p = Start-Process $exe -PassThru; $null = $p.WaitForInputIdle(15000); $sw.Elapsed.TotalSeconds   # 1. 시작 시간(초)
  $p = Get-Process RemoteView.App; [math]::Round($p.WorkingSet64 / 1MB); [math]::Round($p.PrivateMemorySize64 / 1MB)                      # 2·3. 메모리(MB)
  ```

  1. 시작 시간을 잰다.
  2. 세션 없이 1분 둔 뒤 메모리를 잰다.
  3. 세션을 1개, 2개, 3개 연결해 각각 1분 뒤 메모리를 잰다.
- 기대: 1은 1.5초 이내, 2는 150MB 이하다. 3은 (늘어난 양 ÷ 세션 수)를 세션당 메모리로 기록한다(목표치 없음, M6 기준선). 첫 연결 때 UI가 1초쯤 멈추는 것(M0 측정)도 체감으로 적는다.

#### QA-20 Ctrl+Alt+←/→ 포커스 해제 — SS-10, RD-B02

- 단계:
  1. 원격 메모장을 클릭해 입력이 원격으로 가게 한다.
  2. Ctrl+Alt+←를 누른다. 이어서 Enter를 누르고, 열린 모달을 Esc로 닫은 뒤 바로 글자를 입력한다.
  3. Ctrl+Alt+→로 2를 반복한다.
  4. 포커스를 뺀 상태에서 Ctrl+L(레이아웃)과 Ctrl+Tab(다음 탭)을 누른다.
  5. 원격 메모장에 입력 중인 상태에서 사이드바 [연결 목록]을 마우스로 누른다.
- 기대:
  - 2: 사이드바 첫 버튼(연결 목록)에 포커스 테두리가 보이고, 원격 메모장에는 아무것도 입력되지 않는다. Enter로 연결 목록 모달이 열리고, Esc로 닫으면 입력이 다시 원격 메모장으로 간다.
  - 3: 2와 같다.
  - 4: 레이아웃 모달이 열리고, 탭이 바뀐다.
  - 5: 모달이 열린다.
  - 가능하면 Windows 11 22H2 이상과 Windows 10 클라이언트 둘 다에서 확인한다(포커스 해제 이벤트의 기본값이 OS 버전에 따라 다르다).

#### QA-21 Ctrl+Alt+Del 전달 — SS-07, RD-B03

- 단계:
  1. 연결된 세션에서 사이드바 [세션 작업] → [Ctrl+Alt+Del 보내기]를 누른다.
  2. 비교: 원격 화면 안에서 Ctrl+Alt+End를 누른다.
- 기대: 1은 모달이 닫힌 뒤 1초 안에 **원격** 보안 화면(잠금·사용자 전환·로그아웃·암호 변경·작업 관리자)이 뜨고, 로컬 PC의 보안 화면은 뜨지 않는다. Esc로 원격 바탕 화면에 돌아온다. 2도 같은 원격 보안 화면이 뜬다.
- 기록: 1이 반응하지 않으면 로그의 'SendKeys' 실패 줄과 서버 OS를 적는다(대안: Ctrl+Alt+End 안내).

#### QA-22 원격 화면 클릭으로 패널 활성화 — LY-02, SH-04

- 단계:
  1. 세션 A·B를 레이아웃 '좌우'에 둔다. 왼쪽(A) 원격 화면을 클릭한다.
  2. 오른쪽(B) 원격 바탕 화면을 한 번 클릭한다.
  3. 왼쪽 원격 바탕 화면을 마우스 오른쪽 버튼으로 클릭한다.
  4. 오른쪽 원격 화면을 가운데 버튼으로 클릭한 뒤 [빠른 연결]로 새 세션을 연다.
- 기대: 클릭할 때마다 제목 표시줄이 클릭한 세션 이름("RemoteView — B")으로 바뀌고 그 패널의 선택 탭 밑줄이 강조색이 된다. 클릭은 원격에도 그대로 전달된다(3에서 원격 바로 가기 메뉴가 뜬다). [세션 작업]은 방금 클릭한 세션 정보를 보여 주고, 4의 새 세션은 오른쪽 패널에 열린다.

#### QA-23 NLA 없는 연결의 원격 로그온 화면 — RD-05, RD-S02

- 준비: 서버의 '시스템 속성 → 원격'에서 "네트워크 수준 인증을 사용하여 원격 데스크톱을 실행하는 컴퓨터에서만 연결 허용"을 끈다(테스트 뒤 다시 켠다).
- 단계:
  1. 연결 편집 → 보안 → '상위 설정 사용'을 끄고 '네트워크 수준 인증 (NLA)'을 끈다. 자격 증명은 '연결 시 묻기'로 두고 연결한다.
  2. (NLA 켬) 서버 로컬 보안 정책 → 보안 옵션 → '대화형 로그온: 로그온을 시도하는 사용자에 대한 메시지 텍스트'를 설정하고 연결한다.
  3. 준비를 되돌려 서버가 NLA를 요구하게 하고, 클라이언트만 NLA를 끈 채 연결한다.
- 기대:
  - 1: '…에 연결하는 중…' 화면이 원격 Windows 로그온 화면으로 바뀌고, 그 화면에서 사용자 이름·암호를 입력해 로그인할 수 있다. 로그인 후 원격 바탕 화면이 보인다.
  - 2: 로그온 메시지가 원격 화면에 보이고 [확인]을 누를 수 있다.
  - 3: 오류 화면에 사유가 나오고 앱은 정상이다.
- 이력: 테스트 단계(2026-12-18)에는 로그인이 끝나기(OnLoginComplete) 전까지 '연결 중' 상태 화면이 원격 화면을 가렸다. 리뷰 수정(2026-12-18)으로 Rdp 계층은 OnConnected 뒤 `LoggingOn`을 알리고, App은 LoggingOn에서 원격 화면을 보여 준다(상태 점 Connecting 색, 툴팁 '로그온하는 중', 활성 탭이면 포커스 — DESIGN-SYSTEM §2.3). 로컬에서는 단위 테스트(`SessionLoggingOnTests`)로만 확인했다. 1·2에서 '연결하는 중…'에 멈추면 ✘로 기록한다. 확인할 때 로그에 'Connecting -> LoggingOn'과 'LoggingOn -> Connected'가 있는지 본다(§5.1-6).
  - 추가 단계: 1의 로그온 화면에서 탭에 마우스를 올려 툴팁 상태가 '로그온하는 중'인지 본다. 그다음 [세션 작업] → [Ctrl+Alt+Del 보내기]를 누른다(로그온 배너가 Ctrl+Alt+Del을 요구하는 서버면 더 좋다). 기대: 툴팁은 '로그온하는 중', 세션 작업의 [전체 화면]은 흐리고 [연결 끊기]·[Ctrl+Alt+Del 보내기]는 쓸 수 있다. 원격 보안 화면 또는 로그온 화면이 반응하고, 로컬 보안 화면은 뜨지 않는다.

#### QA-24 모달·탭 전환 뒤 포커스 복귀 — SH-02

- 단계:
  1. 원격 메모장에 커서를 둔다. 사이드바 [연결 목록]을 누르고 Esc로 닫은 뒤, 클릭하지 않고 바로 글자를 입력한다.
  2. [레이아웃], [세션 작업](동작을 고르지 않고 [닫기]), [설정]으로 1을 반복한다.
  3. 탭이 두 개일 때 다른 탭을 누른 뒤 바로 입력한다.
  4. 연결 직후(2026-12-18 리뷰 수정 U1): [연결 목록]에서 연결을 열고 마우스를 움직이지 않는다. 원격 로그온 화면(NLA 없음, QA-23)이나 바탕 화면이 나오면 바로 입력한다.
  5. 레이아웃 '좌우'에서 왼쪽 세션의 원격 메모장에 입력하는 동안, 오른쪽 패널에서 다른 연결이 연결을 마치게 한다(오른쪽 패널을 활성으로 한 뒤 [빠른 연결]로 열고, 연결되는 동안 왼쪽 원격 화면을 클릭해 입력한다).
  6. 연결되는 동안 다른 앱(메모장 등)으로 전환해 입력한다.
  7. 연결 중 다른 앱으로 전환했다가 Alt+Tab으로 돌아와 바로 입력한다(2026-12-18 재리뷰 수정 M1). [연결 목록]에서 연결을 열고 바로 로컬 메모장으로 전환한다. 원격 로그온 화면(NLA 없음, QA-23)이나 바탕 화면이 나올 때까지 기다렸다가(작업 표시줄 미리 보기로 확인) Alt+Tab으로 RemoteView에 돌아와 클릭하지 않고 바로 입력한다. 이어서 Ctrl+W를 한 번 누른다.
  8. 셸에 둔 포커스는 그대로(재리뷰 수정 m1): 원격 로그온 화면에서 암호를 입력하고 Enter를 누른 직후 Ctrl+Alt+←를 누른다. 자동 재연결(QA-13)이 진행되는 동안 Ctrl+Alt+←를 눌러도 된다. 로그인(재연결)이 끝난 뒤 Enter를 누른다.
- 기대: 1–4 모두 추가 클릭 없이 글자가 활성 세션의 원격 화면에 들어간다. 5에서는 오른쪽 세션이 연결되어도 입력이 왼쪽 메모장에 계속 들어간다(포커스를 빼앗지 않는다). 6에서는 다른 앱의 입력이 끊기지 않고 RemoteView가 앞으로 나오지 않는다. 7에서는 돌아오자마자 입력이 원격 로그온 화면(바탕 화면)에 들어가고, Ctrl+W도 원격으로 가서 탭이 닫히지 않는다. 8에서는 로그인(재연결)이 끝나도 사이드바 첫 버튼에 포커스 테두리가 남아 있고, Enter를 누르면 연결 목록 모달이 열린다(원격 화면이 포커스를 다시 가져가지 않는다).
- 이력(재리뷰 수정): 수정 전에는 7에서 입력이 셸로 갔고 Ctrl+W가 확인 없이 탭을 닫았다(연결 중에는 메인 창이 비활성이라 포커스 요청이 버려지고, ActiveX는 스스로 포커스를 가져가지 않는다). 로컬에서는 단위 테스트(`SessionReadyFocusTests`)로만 확인했다.

#### QA-25 빠른 연결과 '연결 저장' — CM-06

- 단계:
  1. 사이드바 [빠른 연결]에 `서버` 또는 `서버:포트`를 넣고, '사용자 이름 (선택)'에 계정을 넣은 뒤 Enter를 누른다.
  2. [세션 작업] → [연결 저장]을 누르고, 이름을 바꿔 저장한다.
  3. 사용자 이름 없이 빠른 연결을 한다.
- 기대:
  - 1: Windows 보안(자격 증명) 창에 사용자 이름이 채워져 있고, 암호를 넣으면 로그인된다. 탭 제목은 입력한 주소다.
  - 2: 편집 창에 이름·호스트·포트·사용자 이름이 채워져 있고 암호 칸은 비어 있다. 저장하면 탭 제목이 그 이름으로 바뀌고 연결은 끊기지 않는다. [연결 목록]에 새 연결이 초록 상태 점과 함께 보인다.
  - 3: Windows 창에서 계정과 암호를 모두 넣어 로그인된다.

#### QA-26 저장한 암호 — CM-01, RD-C03

- 단계:
  1. 연결 편집 → 기본 → 자격 증명 '직접 입력'에 사용자 이름·암호를 넣어 저장하고 연결한다. 데이터 폴더의 `connections.json`을 연다.
  2. 암호를 틀리게 바꿔 저장하고 연결한다.
  3. (선택) QA 데이터 폴더를 다른 Windows 사용자 계정이나 다른 PC로 복사해 같은 연결을 연다.
- 기대:
  - 1: 자격 증명 창 없이 로그인된다. `connections.json`에는 암호 평문이 없고 `"scheme": "dpapi-user-v1"` 데이터만 있다.
  - 2: Windows가 자격 증명을 다시 묻거나(다시 입력하면 로그인된다) '로그인하지 못했습니다' 화면이 나온다. 앱은 정상이다.
  - 3: 오류 창 없이 Windows 자격 증명 창이 뜬다. 로그에 'could not be decrypted' 경고가 1줄 있다.

#### QA-27 디스플레이 모드 — RD-02

- 단계: 디스플레이 설정을 바꿀 때마다 [다시 연결]한다.
  1. '원격 화면 크기' = '고정 크기' 1280 × 720으로 연결하고 창 크기를 바꾼다.
  2. '창에 맞춤' + '창 크기가 바뀌면' = '확대/축소'로 연결하고 창 크기를 바꾼다.
  3. '창 크기가 바뀌면' = '그대로 두기'로 연결하고 창 크기를 바꾼다.
  4. '색 깊이' = '하이 컬러 (16비트)'로 연결한다. 그다음 '최고 품질 (32비트)'로 되돌린다.
- 기대:
  - 1: [세션 작업]의 해상도가 1280 × 720이다. 패널이 작으면 스크롤 막대, 크면 여백이 생기고, 창 크기를 바꿔도 해상도가 그대로다.
  - 2: 해상도는 처음 그대로이고, 원격 화면이 늘거나 줄어 패널에 맞는다.
  - 3: 해상도가 그대로이고, 남는 곳은 여백이나 스크롤이다.
  - 4: 16비트에서는 원격 그라데이션(바탕 화면 배경 등)이 계단처럼 보이고, 32비트로 되돌리면 매끄럽다.

#### QA-28 원격 화면이 반투명하게 비치지 않는다 — M0 V1, SH-04

- 배경(2026-12-18 리뷰 수정 U7): 원격 화면은 GDI·DirectX로 그리는 Win32 자식 창(WindowsFormsHost 안의 ActiveX)이다. 창 바탕을 Mica로 하면 DWM이 클라이언트 영역 전체를 유리 영역으로 다루고, 알파가 0인 GDI 픽셀 뒤로 바탕이 비칠 수 있다. 로컬에서는 연결 전 호스트 패널(단색 검정)로만 확인한다(UI 테스트 `HostRenderingTests`). 실제 원격 화면의 렌더링은 이 항목으로 확인한다.
- 준비: 원격 바탕 화면을 검은 단색 배경으로 바꾸거나, 원격에서 검은 창(명령 프롬프트)과 흰 창(메모장)을 띄운다. 로컬 바탕 화면은 밝고 색이 강한 배경 그림으로 둔다(비침이 잘 보인다). 같은 서버를 mstsc로도 열어 둔다(비교용).
- 단계:
  1. 라이트 테마에서 연결하고, 원격 화면의 검은 영역·흰 영역·글자를 mstsc 화면과 나란히 놓고 본다.
  2. 다른 앱을 눌러 RemoteView 창을 비활성으로 했다가 다시 누른다.
  3. 설정에서 다크 테마로 바꾸고 1·2를 반복한다.
  4. 레이아웃 '좌우'에서 두 세션을 띄우고 모달(연결 목록)을 열었다 닫는다.
- 기대: 모든 단계에서 원격 화면의 색이 mstsc와 같다. 검은 영역은 완전한 검정이고(회색이나 로컬 바탕 화면·창 바탕 색이 비치지 않음), 흰 영역과 글자가 흐리거나 바래 보이지 않는다. 창을 활성·비활성으로 바꿔도 원격 화면 색이 변하지 않는다.
- 기록: ✘이면 같은 장면의 RemoteView와 mstsc 캡처(개인정보가 없을 때)와 테마, Windows 버전을 적는다.

#### QA-29 mRemoteNG 실제 파일 가져오기 — CM-09

- 배경: 형식과 암호화는 mRemoteNG 소스, 공개 테스트 파일의 값(KAT), 합성 픽스처로 자동 테스트했다(`MremoteNgXmlTests`, `MremoteNgMapperTests`, `GcmCipherTests`, `MremoteNgCryptoTests`, `MremoteNgImporterTests`). 사용자가 실제로 쓰던 파일(버전·옵션·상속 조합)은 이 항목으로만 확인한다(M4 R14). M4 종료 기준이다. 실 서버는 5단계에만 필요하다.
- 준비
  - 가져오기 UI(M4 6단계)가 있는 빌드를 §5.1-3처럼 QA 데이터 폴더로 실행한다.
  - 원본은 그대로 두고 복사본을 만든다(가져오기는 원본을 쓰지 않지만, 해시 비교를 위해 복사본으로 한다).

    ```powershell
    New-Item -ItemType Directory -Force "$env:TEMP\RemoteView.QA" | Out-Null   # 앱을 아직 실행하지 않았으면 폴더가 없다
    $src = "$env:TEMP\RemoteView.QA\confCons.xml"
    Copy-Item "$env:APPDATA\mRemoteNG\confCons.xml" $src
    Get-FileHash $src
    ```

    `%APPDATA%\mRemoteNG`에 파일이 없으면(포터블 mRemoteNG 등) mRemoteNG가 실제로 여는 `confCons.xml`(포터블이면 실행 파일 폴더)을 복사한다.

  - mRemoteNG에서 적어 둔다: 버전(도움말 → 정보), 파일 첫 줄의 `ConfVersion`, 트리의 폴더 수와 연결 수(RDP와 그 밖), 마스터 암호 설정 여부, 옵션 → 보안의 암호화 엔진·모드·KDF 반복 횟수·'전체 파일 암호화'·DPAPI 사용 여부.
  - 비교할 연결을 2–3개 고른다: 폴더에서 자격 증명을 상속하는 연결, 자기 암호가 있는 연결, 해상도·리디렉션을 바꾼 연결(있으면 게이트웨이 연결도).
- 단계
  1. [설정](Ctrl+,) → '가져오기/내보내기' → 'mRemoteNG에서 가져오기'의 [파일 선택…]으로 복사본을 고른다(연결 목록이 비어 있으면 첫 화면의 'mRemoteNG에서 가져오기' 링크도 같다). 파일을 고른 때부터 미리 보기가 나올 때까지 시간을 잰다.
  2. 마스터 암호를 설정한 파일이면 틀린 암호를 한 번 넣고, 그다음 맞는 암호를 넣는다.
  3. 미리 보기의 요약(가져올 연결·폴더 수, 건너뜀, 경고, 가져올 암호 수)과 문제 목록을 mRemoteNG 트리와 비교한다. 위치는 기본값으로 가져온다(목록이 비어 있으면 최상위, 아니면 새 폴더 "mRemoteNG 가져오기". 그 이름이 이미 있으면 "mRemoteNG 가져오기 (2)").
  4. 고른 연결마다 RemoteView 편집 창과 mRemoteNG 속성 창을 나란히 놓고 비교한다: 호스트·포트, 사용자 이름·도메인, 저장된 암호 유무, 디스플레이(창에 맞춤·고정 크기, 크기 변경 방식, 색 깊이), 로컬 리소스(클립보드·드라이브·프린터·스마트 카드·포트·오디오·마이크·Windows 키), 보안(서버 인증·NLA·관리 세션). '상위 설정 사용'인 섹션은 출처 폴더가 mRemoteNG에서 상속하던 폴더와 같은지 본다.
  5. (실 서버) 암호가 저장된 연결 하나에 연결한다.
  6. 데이터 폴더의 `connections.json`을 열어 암호 항목을 본다. 로그(§5.1-3)에서 가져오기 줄을 본다: `Select-String $log -Pattern 'mRemoteNG'`.
  7. 복사본의 해시를 다시 구한다(`Get-FileHash $src`). 시간이 있으면 mRemoteNG를 켠 채 원본을 직접 골라 가져오기를 미리 보기까지 진행한 뒤 취소하고, 원본의 수정 시각이 그대로인지 본다.
- 기대
  - 1–2: 대화 상자는 제목이 'mRemoteNG 연결 파일 선택 (confCons.xml)', 파일 형식이 'mRemoteNG 연결 파일 (*.xml)'이고 `%APPDATA%\mRemoteNG`에서 시작한다. 기본 암호 파일은 암호를 묻지 않는다. 마스터 암호 파일은 틀린 암호에 "암호가 맞지 않습니다. 다시 입력하세요."와 함께 다시 묻고(입력란은 비워진다), 맞는 암호로 진행한다. 해독 중에는 진행률이 보이고 [취소]로 멈출 수 있다(취소하면 아무것도 추가되지 않는다). Serpent·Twofish 엔진이나 CCM·EAX 모드 파일이면 '지원하지 않는 암호화' 안내가 나온다. 다른 계정·PC의 DPAPI 파일이면 그 안내가 나온다.
  - 3: 가져올 연결 수 = mRemoteNG의 RDP 연결 수 − 호스트가 없거나 잘못된 연결 수. RDP가 아닌 연결은 '건너뜀'에 경로와 프로토콜로 보이고, RDP 연결이 없는 폴더는 만들어지지 않는다. 경고는 실제 차이(일부만 상속하던 설정 고정, 시작 프로그램, 전체 화면 시작 등)만 있다.
  - 4: 값이 mRemoteNG와 같다(규칙은 [plans/M4.md](plans/M4.md) §4.6: Windows 키 false는 '전체 화면에서만'(D12), 연결 유형이 없던 파일은 '자동 감지'). 모든 값을 상속하던 섹션은 '상위 설정 사용'이고 출처가 그 폴더다.
  - 5: Windows 자격 증명 창 없이 로그인된다.
  - 6: 암호 항목은 `"scheme": "dpapi-user-v1"` 데이터뿐이다(평문 없음). 로그의 가져오기 줄('mRemoteNG file opened', 'master password accepted/rejected', 'mRemoteNG import plan built')에는 개수·방식·ConfVersion·걸린 시간만 있고 이름·호스트·암호가 없다.
  - 7: 해시가 같고 원본의 수정 시각이 바뀌지 않는다.
- 기록: mRemoteNG 버전, ConfVersion, 암호화(엔진/모드/KDF 반복, 전체 파일 암호화, DPAPI), 폴더·연결 수, 미리 보기 요약 숫자, 1의 시간과 로그의 ms, 값이 다른 속성이 있으면 그 이름과 두 값(호스트·계정은 가린다).

#### QA-30 .rdp 내보내기와 mstsc — CM-10

- 배경: 파일 형식(UTF-16 LE BOM, CRLF, 키 표, 암호 키 없음)은 `RdpFileMapperTests`·`RdpFileServiceTests`, 명령 흐름(기본 이름, 폴더로 여럿, 덮어쓰지 않는 이름, 취소·실패, 푸터 안내)은 `ConnectionListSelectionTests`, 앱 안의 흐름은 UI `ConnectionListCommandTests`·`ImportExportTests`가 자동으로 확인한다. UI 테스트는 파일 대화 상자 대신 답 파일을 쓰므로(§3) 실제 Windows 저장·폴더·열기 대화 상자와 mstsc가 그 파일을 여는지, mstsc가 저장한 파일을 가져오는지는 이 항목으로 본다. 1–4단계와 6–7단계는 서버가 필요 없다.
- 준비: §5.1-3의 QA 데이터 폴더로 실행해 연결 2개(하나는 고정 해상도·드라이브 리디렉션을 바꾸고 사용자 이름을 넣는다)를 폴더 하나에 만든다. mstsc에서 [옵션 표시]로 컴퓨터·사용자 이름과 디스플레이 크기를 바꿔 '다른 이름으로 저장'한 .rdp 파일 2개를 만든다(하나는 '전체 화면'으로 저장).
- 단계
  1. [연결 목록](Ctrl+K)에서 연결 하나를 고르고 ⋯ → '.rdp 파일로 내보내기…'. 대화 상자의 제목·기본 파일 이름(연결 이름.rdp)·파일 형식('원격 데스크톱 파일 (*.rdp)')을 본다. 바탕 화면에 저장한다. 같은 연결을 같은 이름으로 한 번 더 저장한다.
  2. 폴더 행을 오른쪽 클릭 → '.rdp 파일로 내보내기…' → 새 폴더를 만들어 고른다. 같은 폴더로 한 번 더 내보낸다. 연결 두 개를 Ctrl+클릭으로 골라 행 메뉴로 한 번 더 내보낸다.
  3. `mstsc /edit "<바탕 화면>\<연결 이름>.rdp"`로 연다. [옵션 표시]의 일반(컴퓨터·사용자 이름), 디스플레이(창 크기·색), 로컬 리소스(원격 오디오, 키보드, 클립보드·프린터·드라이브), 고급(서버 인증)을 RemoteView 편집 창과 비교한다. 저장하지 않고 닫는다.
  4. 메모장으로 파일을 열어 `password`가 없는지, 인코딩이 'UTF-16 LE'인지(메모장 오른쪽 아래) 본다.
  5. (실 서버) 내보낸 파일을 두 번 클릭해 연결한다.
  6. [설정](Ctrl+,) → '가져오기/내보내기' → '.rdp 파일 가져오기'의 [파일 선택…] → 준비에서 mstsc로 저장한 파일 2개와 1에서 내보낸 파일을 Ctrl+클릭으로 함께 고른다. 미리 보기를 보고 [가져오기]한다. 같은 파일들로 한 번 더 가져온다.
  7. 가져온 연결의 편집 창을 `mstsc /edit "<파일>"`의 값과 비교한다(컴퓨터·사용자 이름, 디스플레이, 로컬 리소스, 서버 인증).
- 기대
  - 1: 저장하면 연결 목록 푸터에 체크 아이콘과 "<파일>로 내보냈습니다 · 암호는 넣지 않았습니다"가 보이고, 다른 행을 고르면 "연결 n개"로 돌아간다. 두 번째 저장은 Windows가 덮어쓸지 묻는다. 대화 상자는 연결 목록 위에 뜬다(목록이 소유자).
  - 2: 폴더 안에 연결 이름별 파일이 생기고 푸터는 "연결 2개를 '<폴더>' 폴더에 내보냈습니다 · …"다. 두 번째부터는 기존 파일을 덮어쓰지 않고 "이름 (2).rdp", "이름 (3).rdp"로 쓴다.
  - 3: mstsc가 오류 없이 열고 값이 RemoteView와 같다. 화면 모드는 '창'(전체 화면으로 시작하지 않음)이다.
  - 4: 암호 키가 없고 UTF-16 LE다.
  - 5: 연결되고, 암호는 Windows가 묻는다(내보내지 않았으므로).
  - 6: 대화 상자(제목 '가져올 .rdp 파일 선택', 형식 '원격 데스크톱 파일 (*.rdp)')에서 여러 개를 고를 수 있다. 미리 보기의 가져올 연결 수가 고른 파일 수와 같고, 목록이 비어 있지 않으므로 위치는 새 폴더 '가져온 .rdp'다. 전체 화면으로 저장한 파일은 경고 "전체 화면으로 시작하던 연결 — 탭으로 엽니다"가 있다. 연결 이름은 파일 이름(확장자 제외)이다. 두 번째 가져오기의 폴더는 '가져온 .rdp (2)'다.
  - 7: 값이 mstsc와 같다(창에 맞춤·동적 해상도 규칙은 [plans/M4.md](plans/M4.md) §4.7). 암호는 가져오지 않는다.
- 기록: Windows 버전, 각 단계 ✔/✘, 3·7에서 값이 다른 항목이 있으면 그 이름과 두 값.

#### QA-31 백업 복원과 손상 파일 복구 — CM-11

- 배경: 백업 저장소(`ConnectionBackupStoreTests`), 복원 흐름(`CatalogServiceRestoreTests`, `BackupListViewModelTests`, `ShellRestoreOfferTests`)과 UI 흐름(`ProfilesFoldersBackupsTests`: 손상 파일로 시작 → 복원 안내 → 복원 → 읽기 전용 해제)은 자동 테스트가 있다. 이 항목은 사용자의 실제 데이터 폴더 크기·백업 수와 잠긴 파일을 손으로 확인한다. 실 서버는 필요 없다.
- 준비: §5.1-3의 QA 데이터 폴더로 실행해 연결 3개와 폴더 1개를 만들고, 연결 하나의 이름을 두세 번 바꾼다(저장할 때마다 백업이 생긴다). 앱을 닫는다.
- 단계
  1. 앱을 실행해 [설정](Ctrl+,) → '백업'을 연다. 목록과 `%TEMP%\RemoteView.QA\backups` 폴더의 파일을 비교한다.
  2. 가장 오래된 백업을 고르고 [복원]한다. 확인 창의 시각·내용을 읽고 [복원]한다.
  3. 앱을 닫고 `connections.json`을 깨뜨린다: `Set-Content "$env:TEMP\RemoteView.QA\connections.json" '{ broken' -Encoding UTF8`. 앱을 실행한다.
  4. 확인 창에서 [백업에서 복원]을 누르고, 열린 '백업' 섹션에서 백업 하나를 [복원]한다.
  5. 앱을 닫고 `connections.json`의 `"schemaVersion"`을 `99`로 바꾼 뒤 실행한다. 이번에는 확인 창을 [취소]하고 [연결 목록](Ctrl+K)의 안내 막대에서 [백업에서 복원…]으로 복원한다.
  6. 앱을 닫고 PowerShell에서 파일을 공유 없이 연 채(`$f = [IO.File]::Open("$env:TEMP\RemoteView.QA\connections.json", 'Open', 'Read', 'None')`) 앱을 실행한다. 확인 뒤 [설정] → '백업' → [복원]을 한 번 시도한다. 끝나면 `$f.Dispose()`.
  7. `backups` 폴더의 백업 하나를 메모장으로 열어 앞부분을 지우고 저장한 뒤 '백업' 섹션을 다시 연다.
- 기대
  - 1: 최신순이고 시각(초까지)·내용(연결·폴더·프로필 수)·크기가 파일과 맞는다. 최대 10개다.
  - 2: 확인 창에 그 백업의 시각과 내용, "지금 연결 목록은 백업으로 남습니다"가 있다. 복원 뒤 "복원했습니다" 안내가 나오고 연결 목록이 그 시점으로 돌아간다. 목록 맨 위에 방금 바꾸기 전의 연결 목록이 새 백업으로 생긴다.
  - 3–4: 시작하면 "연결 파일이 손상되어 … 백업에서 복원할까요?" 확인이 뜬다. '백업' 섹션 위에 안내 막대가 있다. 복원하면 [새 연결]이 다시 켜지고 연결을 저장할 수 있다. 데이터 폴더에 `connections.unreadable-<UTC>.json`이 생기고 그 내용이 깨뜨린 내용 그대로다(자동으로 지워지지 않는다).
  - 5: "더 새로운 버전" 문구로 같은 흐름이다. 안내 막대의 링크는 연결 목록 위에 설정 모달을 연다. 복원하면 연결 목록 모달도 바로 바뀌고 명령이 다시 켜진다. 보존 파일에 `"schemaVersion": 99`가 남는다.
  - 6: 복원 안내가 아니라 "다른 프로그램이 연결 파일을 사용하고 있거나…" 오류 창이 뜨고 연결 목록에 복원 링크가 없다. [복원]은 "연결 파일을 쓸 수 없어 복원하지 못했습니다 … 바뀌지 않았습니다" 오류다. 파일 내용은 그대로다.
  - 7: 그 행은 경고 아이콘과 "복원할 수 없음"이고 고르면 [복원]이 흐려진다.
  - 로그(`Select-String $log -Pattern 'backup'`)에 복원한 백업 파일 이름과 결과만 있고 연결 이름·암호가 없다.
- 기록: 백업 수, 각 단계 ✔/✘, 보존 파일 이름.

#### QA-32 프로필 반영과 일괄 연결 — CM-07, CM-05

- 배경: 프로필 해석·삭제 규칙은 Core(`UpdateProfile_EveryReferencingConnectionResolvesNewValues`, `DeleteProfile_SwitchesReferencesToPrompt`), 편집 UI는 App(`CredentialsSectionViewModelTests`, `ProfileListViewModelTests`, `ProfileUpdate_MarksOpenSessionsWithNewSettings`)과 UI(`ProfilesFoldersBackupsTests`)가 확인한다. 실제 로그인으로 반영되는지는 이 항목으로 본다.
- 준비: 서버 2대(§5.1-2). [설정] → '자격 증명 프로필' → [새 프로필] "QA"(두 서버에 로그인할 수 있는 계정·암호). 새 폴더 "QA 폴더"를 만들고 [편집] → '자격 증명'을 '프로필 · QA'로 저장한다. 그 안에 연결 A(서버 1, 자격 증명 '상위 설정 사용')를 만들고, 폴더 밖에 연결 B(서버 2, '프로필 · QA')를 만든다.
- 단계
  1. A와 B를 연다.
  2. 두 세션을 닫고 프로필 QA의 암호를 틀린 값으로 바꿔 저장한 뒤 A와 B를 다시 연다. 다시 맞는 암호로 바꾸고 연다.
  3. 세션을 연 채로 프로필의 사용자 이름을 바꾼다. 탭의 [세션 작업] → [다시 연결]을 누른다(바뀐 설정은 다시 연결할 때 적용된다).
  4. 프로필 QA를 삭제한다. 확인 창의 문구를 읽고 삭제한 뒤 A와 B를 다시 연다.
  5. 연결 목록에서 A와 B를 Ctrl+클릭으로 함께 고르고 "2개 연결"을 누른다. 폴더를 고르고 "폴더 연결"을 누른다. 탭을 모두 닫고 연결 5개 이상이 든 폴더로 "폴더 연결"을 누른 뒤, 두 번째 탭이 열리면 곧바로 [연결 목록](Ctrl+K)을 열어 안내 막대의 [중지]를 누른다.
- 기대
  - 1: 두 연결 모두 Windows 자격 증명 창 없이 로그인된다(폴더를 거친 A 포함).
  - 2: 틀린 암호에서는 두 연결 모두 인증 오류(또는 Windows가 다시 묻기)이고, 맞는 암호로 바꾸면 둘 다 바로 로그인된다.
  - 3: 다시 연결한 세션이 새 사용자로 로그인된다.
  - 4: 확인 창에 "1개 연결과 폴더 1개가 '연결 시 묻기'로 바뀝니다"가 있다. 삭제 뒤 두 연결 모두 Windows가 자격 증명을 묻고 사용자 이름이 미리 채워져 있다. 편집 창에서 A는 '상위 설정 사용'(물려받는 값 "연결 시 묻기 · 사용자 ← QA 폴더"), B는 '연결 시 묻기'다.
  - 5: 탭이 1초 간격으로 트리 순서대로 열린다. 이미 열린 연결은 다시 열지 않고 그 탭만 보여 준다. 로그인 창(자격 증명을 묻는 연결)이 한꺼번에 겹치지 않는다. [중지]하면 푸터에 "일괄 연결을 멈췄습니다 · 열지 않은 연결 n개"가 보이고 더 열리지 않으며, 이미 열린 세션은 연결된 채로 남는다.
  - 저장 파일(`connections.json`)의 프로필 암호는 `dpapi-user-v1` 데이터뿐이다.
- 기록: 서버 OS, 각 단계 ✔/✘, 4의 확인 문구.

#### QA-33 분리 창 — LY-07

- 준비: 세션 A·B를 서로 다른 서버에 연결한다(§5.1-2). 두 원격에서 메모장을 열고 글자를 조금 쓴다. 모니터가 둘이면 좋다. 배율이 다르면(100%·150%) 더 좋다. 로그에 'Rdp host handle created' 2줄, 'destroyed' 0줄인지 확인한다.
- 단계: 아래 동작마다 원격 메모장에 한 글자씩 입력해 본다.
  1. B에서 [세션 작업](Ctrl+.) → [새 창으로 분리]를 누른다. 분리 창을 다른 모니터로 끌어 옮기고 최대화한 뒤, 다시 원래 크기로 돌린다.
  2. 분리 창 타이틀바의 [메인 창으로 합치기](⧉)를 누른다.
  3. 메인 창의 B 탭을 앱 창 밖(바탕 화면이나 다른 모니터)으로 끌어 놓는다. 그 분리 창의 탭을 메인 창 탭 줄로 끌어 놓는다.
  4. B를 다시 분리하고, 분리 창의 ✕를 누른다. Alt+F4로도 한 번 한다.
  5. 1–4를 섞어 분리·복귀를 10번 한다.
  6. 배율이 다른 모니터가 있으면: 분리 창을 100% 모니터에서 150% 모니터로 옮긴다. [세션 작업]의 해상도와 원격 '설정 → 디스플레이 → 배율'을 본다.
  7. 분리 창에서 F11(세션 밖 포커스) 또는 [세션 작업] → [전체 화면]을 누른다. 연결 바의 [복원]을 누른다. 연결 바의 [최소화]도 한 번 누르고 작업 표시줄에서 되돌린다.
  8. 분리 창을 연 채로 메인 창 사이드바의 [세션 작업]과 [전체 화면]을 누른다.
  9. 분리 창의 원격 화면에서 Ctrl+Alt+←를 누른 뒤 Enter를 누른다.
  10. 분리 창을 연 채로 메인 창의 ✕ → [종료]를 누른다.
- 기대
  - 1–5: 재연결 표시, 끊김·오류 화면이 나오지 않는다. 원격 메모장 내용이 그대로이고 입력이 계속 된다. 서버에 이벤트 24·25가 생기지 않는다(§5.1-8).
  - 로그의 'Rdp host handle created'는 2줄, 'destroyed'는 0줄 그대로다. 'Session … detached to window …'와 'Window … merged into the main window'가 단계마다 있다.
  - 분리 창은 단색 바탕이다. 원격 화면 색이 mstsc와 같다(QA-28과 같은 기준, 라이트·다크).
  - 2·4: 세션이 메인 창의 활성 패널 끝으로 돌아오고 메인 창이 앞으로 나온다. 원격 화면에 바로 입력된다.
  - 3: 놓은 곳에 분리 창이 열리고 끌던 탭이 커서 근처에 있다. 화면 밖으로 넘치지 않는다. 메인 탭 줄에 놓으면 분리 창이 사라진다.
  - 1(최대화)·6: 1초 안에 원격 해상도가 창(패널) 크기에 맞고, 6에서는 원격 배율도 새 모니터의 배율이 된다. UI는 선명하고 세션은 끊기지 않는다.
  - 7: 분리 창이 있는 모니터에서 전체 화면이 되고, 복원하면 분리 창으로 돌아온다. 최소화는 분리 창만 최소화한다.
  - 8: 세션 작업 모달은 메인 창 위에 뜨고, 정보 카드가 B(마지막으로 활성화한 분리 창의 세션)다. [전체 화면]은 B를 전체 화면으로 만든다.
  - 9: 분리 창 타이틀바의 ⋯ 버튼에 포커스 테두리가 보이고, Enter로 세션 작업 모달이 분리 창 위에 열린다.
  - 10: "활성 세션 2개를 닫고 종료할까요?"가 뜨고, [종료]하면 분리 창과 메인 창이 모두 닫힌다. 로그 끝에 'RemoteView stopped (exit code 0)'가 있고 'destroyed'가 2줄이다.
- 자동 테스트: 연결 전 세션(`rv-smoke.invalid`)으로 1–4·10의 흐름과 핸들 수는 `DetachedWindowTests`가 확인한다. 실 서버가 있으면 `RealServerTests`(§4.3)가 연결된 세션 하나로 분리 → 합치기 → 다시 분리 → 창 닫기를 한 번씩 하며 연결 유지·핸들 수·원격 화면 캡처를 확인한다. 10회 반복, 원격 입력, 세션 2개, 배율이 다른 모니터, 전체 화면, 다른 모니터에서의 최대화는 이 항목으로만 확인한다.

#### Google 원격 공통 준비 (QA-40–44, M7)

- 평소 쓰는 Edge 또는 Chrome에 본인 Google 계정으로 로그인해 둔다. 암호·PIN은 Google 페이지에만 입력하고 어디에도 적지 않는다.
- **이 PC가 아닌** 다른 PC에 CRD 호스트를 설치·등록하고 PIN을 알아 둔다. 이 PC에도 CRD 호스트가 실행 중이지만(2026-12-19 확인) 이 PC로는 연결하지 않는다.
- 평소 브라우저에서 `https://remotedesktop.google.com/access`의 그 장치를 눌러, 주소 창의 장치 링크를 복사해 둔다.
- §5.1-3처럼 QA 데이터 폴더로 앱을 실행하고, 로그는 §5.1-6처럼 본다.

#### QA-40 브라우저 창으로 열기(비상용) — GR-02, GR-01

2026-12-21부터 Google 원격은 늘 앱 안에서 열린다(GR.md §9). 브라우저 창은 세션 작업의 '브라우저로 열기'(비상용)로만 연다. 이 항목은 그 비상용 경로와 [앱 안에서 다시 열기]를 본다. 앱 안 경로(주 경로)는 QA-41이다.

- 단계
  1. [새 연결](Ctrl+N) → 종류 'Google 원격' → 이름 → 장치 링크(클립보드 제안이 보이면 그것으로) → 저장. 실행 방식을 고르는 곳이 없는지 본다. [연결 목록]에서 행 모양을 보고 연다(앱 안 탭이 열린다 — 로그인은 QA-41).
  2. 사이드바 [세션 작업](마우스 — 웹 화면에 포커스가 있으면 Ctrl+.는 페이지로 간다) → '브라우저로 열기'. 열린 브라우저 창에서 PIN을 넣고 원격 메모장에 입력한다. RemoteView로 돌아와 탭의 자리표시를 보고 [창으로 이동]을 누른다. 브라우저 창을 최소화한 뒤 다시 [창으로 이동]을 누른다.
  3. 자리표시의 [앱 안에서 다시 열기]를 누른다.
  4. 다시 '브라우저로 열기' → 브라우저 창을 직접 닫는다 → 탭의 [다시 열기] → 열리면 RemoteView에서 탭을 닫는다(Ctrl+W 또는 ✕).
  5. 다시 연 뒤 '브라우저로 열기', 같은 연결을 연결 목록에서 한 번 더 연다. 그다음 앱을 종료한다(✕ → [종료]).
  6. 편집기의 장치 링크에 `https://example.com/access/session/abc`와 `http://remotedesktop.google.com/access/session/abc`를 넣어 본다.
  7. (리뷰 반영 A1) 브라우저를 모두 닫는다. 앱 안 탭 두 개(서로 다른 장치)에서 10초 안에 잇달아 '브라우저로 열기'를 고른다. 두 탭의 안내와 버튼을 본다. 창이 둘 다 뜨면 두 번째 탭을 닫고, 이어서 첫 번째 탭을 닫는다. 10초 넘게 기다린 뒤 첫 번째 연결을 다시 열어 '브라우저로 열기' → [창으로 이동]을 본다.
  8. (리뷰 반영 n7) RemoteView를 관리자 권한으로 실행해(마우스 오른쪽 → 관리자 권한으로 실행) 1의 연결을 열고 '브라우저로 열기'를 고른다.
  9. (GR-S0 S0-5) 평소처럼 실행한 RemoteView에서 1의 연결을 '연다 → 브라우저로 열기 → 탭에 [창으로 이동]이 나오면 누른다 → 탭을 닫는다'를, 같은 브라우저의 다른 창이 이미 켜져 있을 때 5번, 그 브라우저를 모두 닫았을 때 5번 한다. 열 때마다 10초 넘게 기다린 뒤 다음으로 넘어간다(10초 안에 같은 브라우저로 둘 이상 열면 일부러 추적하지 않는다 — 7단계). 브라우저는 자동으로 고른다(기본 브라우저가 Edge·Chrome이면 그것).
  10. (2026-12-21 리뷰 반영 M1·n1·m2) [빠른 연결]에 장치 링크 → 앱 안 탭 → [세션 작업] '연결 저장'으로 "QA 집 PC" 저장 → [세션 작업] '브라우저로 열기' → 자리표시의 보조 문구를 본다(창을 찾는 중·못 찾음이면) → [앱 안에서 다시 열기] → 탭 제목을 보고 [연결 목록]에서 "QA 집 PC"를 연다. 이어서 다시 '브라우저로 열기' → [세션 작업] '연결 편집'에서 이름을 "QA 집 PC 2"로 바꿔 저장하고 탭 제목을 본다 → 장치 링크를 다른 장치로 바꿔 저장 → [세션 작업] → '다시 열기'(창을 찾은 자리표시에는 [다시 열기] 버튼이 없다).
- 기대
  - 1: 저장되고 목록 행에 Google 원격 아이콘과 "Google 원격"이 보인다(실행 방식 접미사·'(실험)' 없음). 편집기에 실행 방식이 없다. 열면 바깥 창이 뜨지 않고 탭 안에서 열린다.
  - 2: 주소 창이 없는 브라우저 창이 앞으로 나오고 그 장치의 PIN 화면이 나온다(평소 프로필이라 다시 로그인하지 않는다). 같은 탭 자리가 "브라우저 창에서 열려 있습니다" 자리표시가 되고, 강조 버튼은 [앱 안에서 다시 열기], [창으로 이동]은 보조 버튼이다. RemoteView가 포커스를 빼앗아 오지 않는다. [창으로 이동]이 그 브라우저 창을 앞으로 가져온다(최소화돼 있으면 복원). 다른 브라우저 창이 아니라 그 창이다.
  - 3: 그 브라우저 창이 닫히고(CRD가 나가기 확인을 물으면 그 내용을 기록한다) 같은 탭 자리에 앱 안 세션이 열린다(로그 "reopening in the app"). 다른 브라우저 창·탭은 그대로다.
  - 4: 몇 초 안에 탭이 "브라우저 창이 닫혔습니다"로 바뀌고 강조 버튼은 [앱 안에서 다시 열기], [다시 열기]는 보조다. [다시 열기]는 브라우저 창을 다시 연다. 탭을 닫으면 그 브라우저 창도 닫힌다.
  - 5: 두 번째로 열면 새 탭을 만들지 않고 그 탭이 보이며 브라우저 창이 앞으로 나온다. 종료 확인의 세션 수에 그 세션이 들고, 종료하면 그 브라우저 창도 닫힌다.
  - 6: 두 값 모두 입력 아래 오류이고 저장되지 않는다.
  - 7: 두 탭 모두 "같은 브라우저로 여러 연결을 한꺼번에 열어 이 탭의 창을 구분할 수 없습니다. …"를 보이고 [창으로 이동]·[다시 열기]가 없다([앱 안에서 다시 열기]는 있다). 찾기가 모두 끝나면(마지막 시작 + 10초) "열린 창을 찾지 못했습니다"와 [다시 열기]로 바뀐다. 탭을 닫아도 **어느 브라우저 창도 닫히지 않는다.** 10초 뒤 다시 열면 그 탭이 새 창을 추적해 [창으로 이동]이 나온다.
  - 8: 브라우저가 관리자 권한으로 뜰 수 있다(평소 프로필·로그인이 다르게 보이거나 "관리자" 표시). 어떻게 떴는지(작업 관리자 '권한 상승' 열), 평소 계정 그대로인지, [창으로 이동]·창 닫기가 되는지를 기록한다. 평소에는 관리자 권한으로 실행하지 않는다.
  - 9: 10번 모두 [창으로 이동]이 나오고 그 창(다른 창이 아니라)을 앞으로 가져오며, 탭을 닫으면 그 창만 닫힌다(S0-5 통과 기준 10/10). 못 찾은 번호(탭 문구 "열린 창을 찾지 못했습니다")와 엉뚱한 창을 가져오거나 닫은 번호를 적는다. 엉뚱한 창이 닫히면 ✘이고 그 즉시 멈춘다.
  - 10: 찾는 중·못 찾음 자리표시의 보조 문구가 "앱 안에서 다시 열거나 이 탭을 닫아도(지금 … 닫으면) 그 창은 그대로입니다"라고 말하고, 실제로 그 경우 브라우저 창이 남는다. [앱 안에서 다시 열기] 뒤에도 탭 제목은 "QA 집 PC"이고 세션 작업에 '연결 저장'이 아니라 '연결 편집'이 있다. 연결 목록에서 "QA 집 PC"를 열면 새 탭이 생기지 않고 그 탭이 보인다. 이름을 바꾸면 탭 제목이 "QA 집 PC 2"가 되고 그 뒤 탭을 바꿔도 그대로다. 장치 링크를 바꾼 뒤 [세션 작업] → '다시 열기'는 브라우저 창이 아니라 **앱 안**에서 새 장치를 연다(비상용은 이번 한 번만).
  - 로그에 장치 링크 전체나 URL 쿼리가 없고, 장치는 끝 8자리로만 나온다(`Select-String $log -Pattern 'remotedesktop'`).
- 기록: 브라우저 이름·버전, 브라우저가 이미 켜져 있을 때와 꺼져 있을 때 각각 2·3·4가 되는지, 창을 못 찾은 경우가 있었는지(탭 문구 "열린 창을 찾지 못했습니다"), 8의 결과, 9의 성공 수(켜짐 n/5 · 꺼짐 n/5). 결과로 [spikes/GR-S0-results.md](spikes/GR-S0-results.md) §3의 S0-2(2: 링크만으로 그 장치의 PIN 화면이 나오는지, 공통 준비에서 복사한 링크의 모양 — 경로가 `/access/session/<id>`인지, id의 길이와 문자 종류, 쿼리가 필요한지. 링크 자체는 적지 않는다)와 S0-5(9) 행을 채운다. 평소 기본 브라우저(체감)도 같은 표에 적는다.

#### QA-41 앱 안에서 열기(주 경로) — GR-03, GR-04, GR-05, GR-S0 S0-1·S0-3·S0-4

2026-12-21부터 모든 Google 원격 연결은 앱 안에서 열린다(사용자 결정 '항상 앱 안', GR.md §9). 실행 방식을 고르는 곳은 없고 '(실험)' 표시도 없다. 이 항목이 S0-1(로그인)·S0-3(옮겨도 유지)·S0-4(키보드·클립보드·포커스)를 **실제 앱으로** 확인한다. 결과는 `docs/spikes/GR-S0-results.md` §3에 적는다. 실패한 동작이 있으면 그 동작만 막는다(GR.md §2.3 '변경 (2026-12-21)').

- 준비
  - Google 원격 공통 준비(위)에 더해: 설정 'Google 원격'의 [로그인 정보 지우기]로 앱 안 로그인을 비운 상태에서 시작한다(앱 안 세션이 없을 때만 켜진다).
  - (재리뷰 2회차 m5) 지우기가 "앱이 만든 폴더가 아니어서(링크 등) 로그인 정보를 지우지 않았습니다"로 끝나면, 그 데이터 폴더의 `WebView2`(기본 `%LOCALAPPDATA%\RemoteView\WebView2`)에 앱의 표식 `remoteview.owner`가 없는 것이다 — 표식을 쓰기 전의 개발 빌드가 만든 폴더다(앱은 표식 없는 폴더를 지우지도, 표식을 붙이지도 않는다). 앱을 닫고 그 폴더를 직접 지운 뒤 시작하면 다음 앱 안 세션이 새로 만들고 표식을 쓴다. 다른 앱의 폴더를 가리키는 `REMOTEVIEW_DATA_DIR`이라면 지우지 말고 데이터 폴더를 바꾼다.
  - 로그(§5.1-6)를 함께 본다. 앱 안 세션의 줄: 탐색 분류("Google sign-in (accounts.google.com)", "connected (DeviceList)", "a page outside the allowed hosts (…) was refused"), 권한("permission … asked by …"), 새 창, 실패. 로그인 중간 페이지는 남지 않는다(Debug 수준). 처음 로그인 페이지의 호스트와 막힌 호스트만 남는다. 막힌 호스트는 오류 화면의 보조 문구에도 보인다("{호스트} 페이지는 앱 안에서 열지 않습니다.", 2026-12-21).

    ```powershell
    Select-String $log -Pattern 'Google Remote session'                      # 앱 안 세션의 줄 전부(장치는 끝 8자리)
    Select-String $log -Pattern 'refused|permission|new window|failed|shut down'
    ```

- 단계
  0. (2026-12-21 결함 — '서버1(구글)') 이전 빌드에서 실행 방식 '브라우저 창'으로 저장한 Google 원격 연결이 있으면(예: '서버1(구글)', 저장 파일의 `"launch": "browser"`) 그것을 연결 목록에서 연다. 없으면 건너뛴다.
  1. (S0-1) [새 연결] → 'Google 원격' → 장치 링크 없이 저장하고 연다(실행 방식을 고르는 곳이 없는지 본다). 탭 안의 Google 로그인 페이지에서 개인 계정으로 로그인한다(2단계 인증 포함). **로그인한 뒤 앱 안에서 장치 목록까지 가는지** 본다(2026-12-21: 로그인 쿠키 경유 호스트 `accounts.youtube.com`을 허용했다 — 전에는 여기서 '허용 밖 페이지' 오류 화면이 나왔다).
  2. (S0-1) 로그인 중이나 직후에 오류 화면("앱 안에서 이 페이지로 이동하지 않았습니다" — 2026-12-21 리뷰 반영 전에는 "앱 안 브라우저가 …")이 나오면 **보조 문구의 호스트 이름**("… 페이지는 앱 안에서 열지 않습니다."의 앞부분)을 그대로 적어 알려 준다. 로그의 "refused" 줄에도 같은 호스트가 있다. 그다음 강조된 [다시 연결]을 눌러 앱 안에서 다시 열리는지 적는다(로그인 정보가 남아 장치 목록으로 바로 가는지, 다시 로그인을 묻는지). 오류 화면에 [브라우저로 열기]가 없는지도 본다(리뷰 반영 n4 — 비상용은 세션 작업에만). 회사(Workspace) 계정이 있으면 그 계정으로도 1을 한다.
  3. (S0-4) 장치 목록에서 장치를 고르고 PIN을 넣는다. 원격 메모장에 한글(IME)·영문을 입력한다. 로컬 ↔ 원격 텍스트 복사·붙여넣기를 양방향으로 한다. Ctrl+W·Ctrl+Tab·Ctrl+K·Ctrl+N·F11·F5·Ctrl+F·Win·Alt+Tab을 원격 화면에서 눌러 본다.
  4. (S0-4) 원격 화면에서 Ctrl+Alt+←를 누르고 Enter를 누른다. 다시 원격 화면을 클릭한다.
  4a. (리뷰 반영 m1, 재리뷰 2회차 — 입력 중 오류) 원격 화면을 클릭해 메모장에 입력하는 중에, 작업 관리자 '프로세스' 탭에서 RemoteView를 펼쳐 'Microsoft Edge WebView2'를 마우스 오른쪽 → [작업 끝내기](앱 안 브라우저 프로세스가 끝난다 — CRD 세션도 끝난다). RemoteView로 돌아와 **마우스를 쓰지 않고** Tab·Enter를 누른다. 이어서 새 세션에서 PIN을 다시 넣는다.
  5. (S0-3) 연결된 채로: 다른 탭으로 바꿨다가 **10분 넘게**(리뷰 반영 n6 — 브라우저가 숨은 페이지를 줄이는 데 걸리는 시간보다 길게) 뒤 돌아오기 → 레이아웃 '좌우' → [세션 작업] '다른 패널로 이동' → 좌우에서 다른 패널을 클릭한 뒤 원격 웹 화면을 클릭 → 모달 열고 닫기 → [새 창으로 분리] → 분리 창에서 입력 → [메인 창으로 합치기] → 다시 분리한 뒤 분리 창 ✕ → 창 크기 바꾸기 → (가능하면) 배율이 다른 모니터로 분리 창 옮기기.
  5a. (리뷰 반영 M1) 분리 창에 있는 앱 안 세션에서: 분리 창 ⋯ → [연결 편집]으로 장치 링크를 다른 장치로 바꿔 저장 → ⋯ [연결 끊기] → 분리 창 상태 화면의 [다시 연결] → 새로 열린 세션에서 PIN을 넣고 입력 → 분리 창을 ✕로 닫는다(또는 그 탭을 메인 탭 줄로 끌어 창을 비운다). (가능하면) 연결 상태에서 원격 웹 화면 안의 Google 밖 링크(도움말 등)를 누른다.
  5b. (리뷰 반영 m2) 연결된 세션에서 [세션 작업] → [연결 끊기]. 원격 페이지가 '나가시겠습니까?'를 물으면 한 번은 '머무르기', 다음에는 '나가기'를 고른다.
  5c. (재리뷰 2회차 m3, 배율이 다른 모니터가 있을 때) 앱 안 탭을 모두 닫고 **메인 창을 배율이 다른 모니터로 옮긴 뒤** 앱 안 연결을 새로 연다(로그인·PIN까지). 분리 창을 다른 배율 모니터에 둔 채 5a처럼 그 창에서 새 세션이 열리게 해 본다. 로그: `Select-String $log -Pattern 'start window is over'`.
  5d. (재리뷰 2회차 m2 — 연결 중 [다시 연결]) 연결된 세션에서 [세션 작업] → [다시 연결]을 누르고, 진행 화면("…여는 중")이 보이는 동안 [취소]를 누른다. 한 번 더: [다시 연결]만 누르고 10초 기다린다. 두 번 모두 원격 페이지가 '나가시겠습니까?'를 묻는지, 묻는다면 그 대화 상자가 **보이는지**(진행 화면이 웹 호스트를 숨기고 있다)를 본다.
  6. (GR-04, GR-05) 탭을 닫는다. [빠른 연결](Ctrl+Q) → [Google 원격 장치 목록]으로 열어 장치를 고르고 PIN 화면이 나오면 사이드바 [세션 작업]을 마우스로 누른다(웹 화면에 포커스가 있으면 Ctrl+.는 페이지로 간다, §5.1-5) → [연결 저장]. 편집기를 본 뒤 저장한다. 이어서 [빠른 연결]에 장치 링크를 붙여넣고 연결한다.
  6a. (2026-12-21 리뷰 반영 m1) 탭을 모두 닫는다. [빠른 연결] → [Google 원격 장치 목록]으로 연 탭의 장치 목록에서 **6에서 저장하지 않은** 장치를 Ctrl+클릭(또는 가운데 클릭)한다. **새 탭에 PIN 화면이 나오면 마우스를 쓰지 않고 바로 PIN을 입력한다**(2026-12-24 재리뷰 N1). 장치 목록 탭으로 돌아와 같은 장치를 한 번 더 Ctrl+클릭한다. 이어서 6에서 저장한 장치를 Ctrl+클릭하고, 새 탭의 페이지가 나오기 전에 Alt+Tab으로 다른 앱에 갔다가 Alt+Tab으로 돌아와 역시 마우스 없이 PIN을 입력한다. 장치 목록 페이지에 Google 도움말 같은 링크가 있으면 그것도 Ctrl+클릭하고, 곧바로(2초 안에) 다른 장치를 Ctrl+클릭한다.
  6b. (2026-12-24 재리뷰 N2) 장치 목록 탭만 [세션 작업] → [새 창으로 분리]한다(메인 창에는 6a의 장치 탭을 남긴다). 분리 창의 장치 목록에서 메인 창에 **열려 있지 않은** 장치를 Ctrl+클릭하고, 마우스 없이 PIN을 입력한다. 분리 창의 장치 목록 탭으로 돌아와 메인 창에 **이미 열려 있는** 장치를 Ctrl+클릭하고, 마우스 없이 글자를 친다. 이어서 6에서 저장한 연결의 탭을 그 탭 안에서 장치 목록으로 되돌린 뒤(페이지의 장치 목록 링크), 그 장치 목록에서 저장한 장치를 Ctrl+클릭한다.
  7. 앱 안 세션이 열린 채로 사이드바 [설정](마우스)의 'Google 원격'을 본다. 탭을 모두 닫은 뒤 [로그인 정보 지우기]를 누르고, 앱 안 연결을 다시 연다.
  8. 앱을 종료한다.
- 기대
  - 0: **바깥 브라우저 창이 뜨지 않고** 그 연결이 탭 안에서 열린다(로그 "opens in the app"). 목록 행의 주소 줄은 "Google 원격"이다. 저장 파일의 `"launch"`는 그대로다(앱이 고쳐 쓰지 않는다 — 그 연결을 편집해 저장하면 `"inApp"`이 된다).
  - 1: 로그인이 되고 **오류 화면 없이 앱 안에서 장치 목록이 보인다**. Google 페이지가 암호 저장·자동 완성을 제안하지 않는다. 막히면 탭이 "Google이 앱 안 로그인을 허용하지 않았습니다"로 바뀐다. 강조 버튼은 [다시 연결](앱 안에서 다시 연다)이다(사용자 결정 2026-12-21). 오류 화면에는 [브라우저로 열기]가 없다(2026-12-21 리뷰 반영 n4). 비상용 바깥 창은 [세션 작업] → '브라우저로 열기'로만 연다(같은 탭 자리, QA-40). 로그인 중 탭 툴팁 상태는 "Google에 로그인하는 중", 연결되면 "연결됨"이다.
  - 2: 개인 계정 로그인이 허용 목록 밖 페이지로 막히지 않는다(2026-12-21에 관찰한 `accounts.youtube.com`은 이제 로그인의 일부다). 막혔다면 오류 화면의 강조 버튼이 [다시 연결]이고, 보조 문구에 그 호스트 이름만 보인다(경로·`?` 뒤 없음). 그 호스트(예: 국가별 `accounts.google.<국가>`)는 GR.md §5.2 허용 호스트 표에 더할 후보다. [다시 연결]은 같은 탭에서 앱 안으로 다시 연다. 회사 SSO처럼 Google 밖 로그인 페이지가 꼭 필요한 계정이면 같은 화면이 다시 나온다. 그때는 [세션 작업] → '브라우저로 열기'(비상용)로 연다.
  - 3: 입력과 클립보드가 양방향으로 된다. 권한을 묻는 창이 뜨지 않는다(로그 "permission ClipboardRead asked by remotedesktop.google.com: allowed"). 브라우저 단축키가 앱 안 브라우저를 움직이지 않는다(찾기 창·새로 고침 없음). **앱 단축키도 실행되지 않는다**(리뷰 반영 B1): Ctrl+W가 탭을 닫지 않고, Ctrl+Tab이 탭을 바꾸지 않고, Ctrl+K·Ctrl+N이 모달을 열지 않는다 — 키는 원격으로 간다(RDP와 같다).
  - 4: 사이드바 첫 버튼에 포커스가 가고 Enter로 연결 목록이 열린다. 다시 클릭하면 원격으로 입력된다.
  - 4a: 몇 초 안에 탭이 "앱 안 화면에 문제가 생겼습니다"(2026-12-21 리뷰 반영 전에는 "앱 안 브라우저에 …") 오류 화면으로 바뀌고, **키보드 포커스가 상태 화면의 첫 버튼([다시 연결], 포커스 테두리)에 있다** — 마우스 없이 Tab이 상태 화면의 버튼 사이를 돌고 Enter가 [다시 연결]을 누른다(숨은 페이지가 키를 삼키지 않는다). [다시 연결]은 같은 탭 자리에 새 세션을 연다(로그 "starting a new session in its place"). 새 세션은 장치 목록이 아니라 **그 탭이 보여 주던 장치**의 PIN 화면으로 바로 간다(2026-12-24 재리뷰 N3 — 1에서 장치 링크 없이 저장한 연결이어도). 포커스가 어디에도 없어 키가 먹지 않으면 ✘로 적는다.
  - 5: 끊김·다시 로그인·PIN 재입력이 없다(숨긴 10분 넘게 포함). 클릭한 패널이 활성이 된다(탭 밑줄 강조색, 제목 표시줄). 웹 화면 위에 앱 UI가 겹치지 않고 비쳐 보이지 않는다(QA-28과 같은 기준). 분리 창에서도 입력된다. 로그에 "the in-app browser failed"·"shut down with the window it started in"이 없다.
  - 5a: 분리 창을 닫거나 비워도 새 세션이 끊기지 않고 메인 창에서 계속 입력된다(리뷰 반영 M1 — 앱 안 브라우저는 모두 앱의 보이지 않는 시작 창에서 시작한다). Google 밖 링크는 기본 브라우저에 열리고 앱 안 탭은 그대로 연결돼 있다(리뷰 반영 m1).
  - 5b: '머무르기'면 2초 뒤 탭이 다시 '연결됨'이고 원격 화면이 그대로 보인다(로그 "the page did not leave for the disconnect; the session goes on"). '나가기'면 "연결이 끊어졌습니다"가 된다(리뷰 반영 m2).
  - 5c: 새로 연 페이지의 글자·아이콘이 흐리지 않고 탭 영역에 꼭 맞는다(QA-17 5와 같은 기준). 로그 줄 "start window is over the MainWindow|FloatingSessionWindow (n %; start window n %)"의 두 배율이 같고, 앞의 배율이 그 창이 있는 모니터의 배율이다. 다르면 ✘와 그 줄을 적는다.
  - 5d: [취소] 뒤 2초 안에 "연결이 끊어졌습니다"와 [다시 연결]이 나오고 **다시 '여는 중'으로 돌아가지 않는다**(반복 없음, 재리뷰 2회차 m2). 로그에 "…did not leave for the disconnect while connecting; the session ends"가 있으면 페이지가 떠나지 않은 것이다. 그다음 [다시 연결]로 다시 연결된다. 기록: CRD가 '나가시겠습니까?'를 묻는지(예/아니요), 물었다면 대화 상자가 보였는지(숨은 호스트라 안 보였는지), [다시 연결]만 누른 경우 진행 화면에서 멈췄는지 연결됐는지.
  - 6: 장치 목록·장치 링크 모두 앱 안 탭으로 열린다(바깥 창 없음). 편집기가 종류 'Google 원격', 고른 장치의 링크로 채워져 열리고 실행 방식은 없다(로그에는 장치 끝 8자리만).
  - 6a: **바깥 브라우저 창이 뜨지 않는다.** 저장하지 않은 장치는 앱 안 새 탭 "Google 원격 · {끝 8자}"로 열리고(로그 "asked for device …{끝 8자} in a new window" 1줄), 같은 장치를 다시 Ctrl+클릭하면 새 탭 없이 그 탭이 보인다. 저장한 장치는 그 저장 연결의 탭(이름)으로 열린다(최근 연결에도 든다). 도움말 같은 Google 원격 밖 링크는 기본 브라우저에 열리고 앱 안 탭은 그대로다. 장치 목록 자체나 CRD 사이트의 다른 페이지를 새 창으로 열면 아무것도 열리지 않는다(로그 "a new window of the Chrome Remote Desktop site … was not opened"). 기록: Ctrl+클릭·가운데 클릭이 각각 새 창 요청이 되는지(아무 일도 없으면 그 방식은 같은 탭 탐색일 수 있다 — 결과를 적는다).
    - (재리뷰 N1) 새 탭의 PIN 칸에 클릭 없이 바로 입력된다. 다른 앱에 갔다 와도 새 탭이 그대로 보이고 바로 입력된다(장치 목록 탭으로 되돌아가지 않는다). 입력이 먹지 않으면 ✘다. 그때는 장치 목록 탭으로 돌아가 거기에 무언가 입력됐는지(검색·장치 열림)도 적는다. PIN 자체는 적지 않는다.
    - CRD 사이트 안의 도움말처럼 열리지 않는 링크를 누른 직후에 고른 장치는 열린다. 기본 브라우저로 열린 링크 직후 2초 안의 장치는 열리지 않을 수 있다(2초에 하나).
  - 6b (재리뷰 N2): 새 탭은 메인 창이 아니라 **그 분리 창**에 열리고 바로 입력된다. 메인 창에 이미 열려 있는 장치를 고르면 메인 창이 앞으로 나오고 그 탭이 보이며 클릭 없이 바로 입력된다. 저장한 연결의 탭이 장치 목록을 보여 주는 동안 그 장치를 고르면 빠른 세션 "Google 원격 · {끝 8자}"가 새로 열리고, 저장한 연결의 탭은 그대로다.
  - 7: 세션이 열려 있으면 버튼이 흐리고 "앱 안 세션을 모두 닫은 뒤 지울 수 있습니다."가 보인다. 닫은 뒤 지우면 푸터에 "앱 안 로그인 정보를 지웠습니다"(또는 "…다음에 시작할 때 지웁니다" — 그러면 앱을 다시 시작한다)가 나오고, 다시 열면 Google 로그인을 다시 요구한다.
  - 8: 크래시가 없고 로그 끝에 'RemoteView stopped (exit code 0)'가 있다.
- ~~알려진 제약(실험): 분리 창 안에서 처음 시작한 앱 안 세션은 그 분리 창이 닫히면 끊긴다~~ — 리뷰 반영 M1(2026-12-20)로 없어졌다(5a에서 확인). 배율이 다른 모니터 사이에서 앱 안 세션을 옮기는 것과 다른 배율 모니터에서 새로 여는 것은 자동 테스트 PC(두 모니터 모두 100%)에서 확인하지 못했으므로 5의 마지막 단계·5c와 QA-17 5로 본다.
- 기록: WebView2 런타임 버전(구성 요소 모달), 계정 종류(개인·회사), 각 단계 ✔/✘, 0의 결과(바깥 창이 떴는지), 1–2의 막힌 호스트(오류 화면에 보인 이름 그대로)와 [다시 연결] 뒤의 결과, 3의 키별 결과(원격·로컬), 4a의 포커스 위치, 5에서 끊긴 단계가 있으면 그 단계, 5c의 모니터 배율과 로그 줄, 5d의 '나가시겠습니까?' 관찰, 6a에서 바깥 창이 떴는지와 Ctrl+클릭·가운데 클릭의 결과, 6a·6b에서 마우스 없이 PIN이 입력됐는지와 새 탭이 열린 창. 결과로 [spikes/GR-S0-results.md](spikes/GR-S0-results.md) §3의 S0-1(1–2: 개인 계정으로 장치 목록까지 가면 통과)·S0-3(5·5a: 숨김 10분 넘게·패널 이동·분리·합치기·분리 창 닫기·분리 창에서 다시 만든 세션에서 끊김 없이 입력되면 통과)·S0-4(3–4: 클립보드 양방향과 Ctrl+Alt+←가 되면 통과) 행을 채운다. 실패한 동작이 있으면 GR.md §2.3 '변경 (2026-12-21)'대로 그 동작만 막는다(정하는 것은 오케스트레이터·사용자). 사용자 에이전트·Client Hints는 앱이 바꾸지 않으므로(ADR-0006 D1) 적지 않아도 된다.

#### QA-42 필요한 구성 요소와 다운로드 안내 — GR-06, GR-07

- 준비: 이 PC(Edge·Chrome·WebView2·CRD 호스트가 모두 있음). 가능하면 WebView2 런타임이나 브라우저가 없는 PC(Windows 10 VM 등)도 쓴다.
- 단계
  1. [설정] → 'Google 원격'을 본다(2026-12-21: 실행 방식·브라우저 선택이 없어야 한다) → [구성 요소 점검…].
  2. 없는 항목의 [다운로드 페이지]와 CRD 호스트의 [설정 페이지 열기]를 누른다.
  3. (Edge·Chrome이 없는 PC) Google 원격 연결을 열고 [세션 작업] → '브라우저로 열기'. 오류 화면의 버튼을 보고 [구성 요소 확인]을 누른다. 모달을 닫고 [앱 안에서 다시 열기]를 누른다.
  4. (WebView2가 없는 PC) Google 원격 연결을 연다. [새 연결] → 'Google 원격'의 안내도 본다.
  5. 설치한 뒤 모달의 [다시 확인]을 누른다.
- 기대
  - 1: 'Google 원격' 섹션에는 [구성 요소 점검…]과 '앱 안 Google 로그인'만 있다. 모달 맨 위가 **WebView2 런타임(필수)** 이고, 그 아래 Microsoft Edge·Google Chrome은 "선택 — 비상용 '브라우저로 열기'에만 필요", CRD 호스트는 "선택 — 이 PC에 원격으로 접속하게 할 때만 필요"다. 이 PC에서는 네 항목 모두 '있음'과 버전이 보이고(레지스트리·파일 버전과 같음), 푸터는 "앱 안에서 열 수 있습니다"다.
  - 2: 기본 브라우저가 공식 페이지를 연다(Edge `www.microsoft.com/edge`, Chrome `www.google.com/chrome`, WebView2 `developer.microsoft.com/microsoft-edge/webview2`, CRD `remotedesktop.google.com/access`). 앱이 직접 내려받거나 설치하지 않는다.
  - 3: 오류 화면 "Microsoft Edge나 Google Chrome을 찾지 못했습니다"의 강조 버튼은 [앱 안에서 다시 열기]이고 [구성 요소 확인]·[다시 열기]는 보조다. 모달이 그 세션의 창 위에 뜨고 Edge·Chrome 행은 ✖가 아니라 ○(선택)다. [앱 안에서 다시 열기]는 같은 탭을 앱 안 세션으로 바꾼다.
  - 4: 오류 화면 "앱 안에서 열려면 WebView2 런타임이 필요합니다"에 [구성 요소 확인](강조)·[다시 연결]이 있다([브라우저로 열기]는 없다 — 2026-12-21 리뷰 반영 n4. 비상용 바깥 창은 [세션 작업] → '브라우저로 열기'). 모달의 WebView2 행이 ✖와 [다운로드 페이지]이고 푸터는 "앱 안에서 열 수 없습니다"다. 편집기에는 "이 PC에 WebView2 런타임이 없습니다." 안내와 [구성 요소 확인]이 있다.
  - 5: 상태가 '있음'으로 바뀐다.
- 기록: PC마다 Windows 버전과 감지 값, 각 단계 ✔/✘.

#### QA-43 장치 링크 붙여넣기와 클립보드 제안 — GR-04

- 단계
  1. 평소 브라우저에서 장치 링크를 복사한 뒤 [새 연결] → 'Google 원격'과 [빠른 연결]을 연다.
  2. 클립보드에 다른 글(일반 웹 주소 등)을 복사한 뒤 같은 모달을 연다.
  3. QA-41 6단계(앱 안 세션이 잡은 링크로 연결 저장).
  4. (리뷰 반영 A4) 클립보드 리디렉션이 켜진 RDP 세션에서 큰 텍스트(메모장에 수 MB, 또는 느린 망에서 긴 문서)를 복사한다 → 사이드바를 클릭해 세션의 포커스를 푼다 → Ctrl+Q. 이어서 [새 연결] → 'Google 원격'.
  5. 주소 칸에 `remotedesktop.google.com/access/session/…`처럼 `https://` 없이 링크를 붙여넣는다.
- 기대
  - 1: [클립보드의 링크 사용]이 보이고(모달이 뜬 직후 잠깐 뒤에 나타날 수 있다), 누르면 정규화된 링크(쿼리 없음)가 들어가고 키보드 포커스가 그 입력 칸으로 간다.
  - 2: 제안이 보이지 않는다.
  - 4: 빠른 연결이 **바로** 열리고 멈추지 않는다(입력할 수 있다). 클립보드를 RemoteView(원격 세션)가 가지고 있으므로 제안은 나오지 않는다. 편집기도 멈추지 않는다. 로그에는 Debug 수준일 때만 "The clipboard is owned by this process; not read"가 있다.
  - 5: 입력 아래 안내와 [연결] 오류가 "장치 링크는 `https://`로 시작합니다. …"다.
  - 로그에 클립보드 내용이 없다.

#### QA-44 비밀 정보와 웹 보안 — GR-08

- 단계
  1. QA-40·41을 마친 데이터 폴더에서 `connections.json`·`settings.json`·로그를 연다. 암호·PIN을 찾으려고 PowerShell 명령에 넣지 않는다(명령 기록에 남는다). 파일을 메모장으로 열어 찾기(Ctrl+F)로 보고, 저장하지 않고 닫는다.
  2. (앱 안) 로그인 페이지의 도움말·개인정보처리방침 같은 링크를 누른다. 원격 화면 안의 웹 링크가 새 창을 열게 해 본다.
  3. (앱 안) 앱 안 세션을 모두 닫고 설정 'Google 원격' → [로그인 정보 지우기] → 앱 안 연결을 다시 연다.
- 기대
  - 1: 암호·PIN·2단계 인증 코드가 어디에도 없다. `connections.json`에는 장치 링크만 있고, 로그에는 장치 id 끝 8자리와 페이지 분류만 있다(URL의 `?` 뒤가 없다).
  - 2: Google 원격과 관계없는 새 창은 기본 브라우저에 열리고(CRD 장치는 앱 안 새 탭 — QA-41 6a), 앱 안 탭은 Google 밖 페이지로 가지 않는다. 로그인 중에 가려 하면 "앱 안에서 이 페이지로 이동하지 않았습니다"와 그 호스트 이름이 보인다. 연결된 웹 클라이언트에서 누른 링크는 기본 브라우저에 열리고 탭은 그대로다.
  - 3: 다시 Google 로그인을 요구한다. 앱 안 사용자 데이터 폴더(기본 `%LOCALAPPDATA%\RemoteView\WebView2`, QA 데이터 폴더면 `<data>\WebView2`)가 지워졌다.
- 기록: 각 단계 ✔/✘, 2에서 열린 주소의 호스트.

#### 외부 접속 공통 준비 (QA-50–54, M8)

- PC 두 대가 필요하다. A는 접속하는 PC, B는 접속받을 PC이고, 서로 다른 집(네트워크)에 있다.
  - 두 PC에 Tailscale을 설치하고 **같은 계정**으로 로그인한다(<https://tailscale.com/download>).
  - B는 Windows Pro 이상이고 원격 데스크톱이 켜져 있다.
  - B로 로그인할 Windows 계정과 암호를 안다. Microsoft 계정이면 메일 주소와 계정 암호다(PIN 아님).
- **이 PC로는 연결하지 않는다**(§5.1-1). A나 B가 이 PC라면 연결 방향을 이 PC → 다른 PC로만 한다.
- 기록에 기기 이름·IP·tailnet 이름·계정을 적지 않는다('B', '100.x'로 줄인다). 원격 화면 캡처도 남기지 않는다.
- §5.1-3처럼 QA 데이터 폴더로 A의 앱을 실행한다. 로그는 §5.1-6에 더해 아래로 본다.

  ```powershell
  Select-String $log -Pattern 'Tailscale'                    # 확인 한 줄(상태·개수·ms), 실패 종류, 세션 안내 종류
  Select-String $log -Pattern 'disconnected: reason'         # RDP 끊김 사유(VP-S0 S0-5와 대조)
  ```

#### QA-50 외부 접속 종단 — VP-02, VP-04 (VP-S0 S0-2)

- 단계
  1. A: [설정] → '외부 접속'. 이 PC 카드와 준비 순서·보안 수칙을 본다.
  2. A: [새 연결] → 호스트 칸 옆 [Tailscale 기기] → B를 고른다('기기 이름') → 사용자 이름·암호 → 저장 → [연결 목록]에서 연다.
  3. 연결된 채로 텍스트를 양방향으로 복사·붙여넣고(RD-01), 창 크기를 바꾼다(SS-06).
  4. A: 같은 방법으로 'IP 주소'를 골라 연결을 하나 더 만들고 연다(먼저 연 세션은 닫는다).
  5. A를 다른 네트워크(휴대폰 핫스폿 등)에 붙인 뒤 2의 연결을 다시 연다.
  6. A: [빠른 연결] → 주소 칸 옆 [Tailscale 기기] → B → 주소가 채워지면 Enter.
- 기대
  - 1: Tailscale 행이 "연결됨"이고 이 PC의 Tailscale 이름과 기기 수가 보인다. '원격 데스크톱 받기'는 A의 실제 상태다.
  - 2: 기기 모달에 A 자신은 없고, B가 온라인이며 맨 위쪽에 있다. 호스트에 `<B>.<tailnet>.ts.net`(끝 점 없음)이 들어가고, 이름 칸이 비어 있었으면 B의 이름도 들어간다. 연결해 로그인된다.
  - 3·4·5: 이름·IP·밖의 네트워크 모두 연결되고, 클립보드와 해상도 맞춤이 된다.
  - 6: 주소 칸만 채워지고 연결은 Enter를 눌러야 시작된다.
- 기록
  - A·B의 Windows 에디션, Tailscale 버전
  - 2·4·5의 연결 시간
  - 인증서 경고가 떴는지, B 계정 종류(로컬/Microsoft)
  - `tailscale status`(텍스트)의 direct/relay
  - 결과로 `docs/spikes/VP-S0-results.md`(스파이크 때 새로 만든다)의 S0-2 행을 채운다.

#### QA-51 연결 중·실패 안내 — VP-03 (VP-S0 S0-5·S0-7)

- 단계
  1. A: Tailscale 알림 영역 아이콘에서 끊는다(Disconnect). B 연결을 연다. 진행 화면과 오류 화면을 본다. 오류 화면의 [Tailscale 열기]를 누르고 무엇이 열리는지 본다. Tailscale을 다시 켠 뒤 [다시 연결]을 누른다.
     - 1-2. (2026-12-21 리뷰 반영 m2) A: Tailscale을 끊은 채 [빠른 연결]로 B의 **IP(`100.x`)** 에 연결한다. 진행 화면에 "… 꺼져 있어 …"가 보이면 연결 시도가 끝나기 전에 진행 화면의 [Tailscale 열기]로 Tailscale을 켠다. 오류 화면을 본다.
  2. A: Tailscale에서 로그아웃한 뒤 B 연결을 연다 → 다시 로그인 → [다시 연결].
  3. B를 절전(또는 종료)시키고 5분 뒤 A에서 B 연결을 연다. 진행 화면의 안내와 오류 화면을 본다. [외부 접속 준비]를 누른다.
  4. B를 깨우고 B의 원격 데스크톱을 끈다 → A에서 연다.
  5. B의 원격 데스크톱을 다시 켜고 연결한 채로 B를 절전시킨다. 자동 재연결이 끝날 때까지 기다린다.
  6. B 연결에서 암호를 일부러 틀리게 해 연다(인증 오류).
- 기대
  - 1: 진행 화면에 "이 PC의 Tailscale이 꺼져 있어 …"가 곧(1초 안팎) 보인다. 오류 화면의 주 버튼은 [Tailscale 열기]이고 문구는 "… 켠 뒤 [다시 연결]을 누르세요."다. Tailscale을 켠 뒤 [다시 연결]하면 연결되고 안내가 사라진다.
  - 1-2: 오류 화면이 "연결을 시작할 때는 이 PC의 Tailscale이 준비되지 않았습니다. 이제 켜져 있으니 [다시 연결]을 누르세요."이고 주 버튼은 [다시 연결]이다. "그 PC의 원격 데스크톱, 방화벽 …"(상대는 온라인)이 아니다. [다시 연결]하면 연결된다. 그 시도가 그대로 연결되면 안내가 사라진다(그것도 통과). 켜기 전에 시도가 끝났으면 1과 같은 화면이다 — 다시 한다.
  - 2: "이 PC의 Tailscale에 로그인해야 …"이고 주 버튼은 [Tailscale 열기]다.
  - 3: 진행 화면에 "상대 PC(…)가 Tailscale에 연결되어 있지 않습니다 …"가 먼저 보인다. 오류 화면에는 마지막 연결 시각이 있고, 주 버튼은 [다시 연결], [외부 접속 준비]는 보조다. [외부 접속 준비]는 설정 모달을 '외부 접속' 섹션으로 그 창 위에 연다.
  - 4: "상대 PC(…)는 Tailscale에 연결되어 있습니다. 그 PC의 원격 데스크톱, 방화벽, …"
  - 5: 자동 재연결이 실패해 오류 화면이 되면 오프라인 안내가 있다.
  - 6: 인증 오류 화면에는 Tailscale 안내가 **없다**.
  - 모든 단계에서 안내를 기다리느라 연결이 늦게 시작하지 않는다. 앱이 Tailscale을 켜거나 로그인시키지 않는다.
- 기록
  - 단계마다 RDP 끊김 사유(로그의 `disconnected: reason`)와 실패까지 걸린 시간
  - 3에서 B가 오프라인으로 바뀌기까지의 시간
  - 1의 [Tailscale 열기] 결과(창·트레이 메뉴·아무것도 없음)
  - 결과로 VP-S0의 S0-5·S0-7 행을 채운다.

#### QA-52 설정 '외부 접속' 점검과 링크 — VP-01, VP-04 (서버 불필요)

- 단계
  1. Tailscale이 없는 PC(또는 설치 전)에서 [설정] → '외부 접속'을 본다. [다운로드 페이지]를 누른다. '보안 수칙'과 그 아래 공식 안내 링크를 읽는다.
     - 1-2. (같은 상태, 사용자 결정 2026-12-21) [빠른 연결]에 지어낸 Tailscale 이름(예: `qa-none.tailnet-qa.ts.net`)을 넣고 연결한다. `100.x` 주소는 쓰지 않는다(이 대역은 다른 망과 겹쳐 'Tailscale 없음'을 말하지 않는다). 진행 화면과 오류 화면을 본다. 오류 화면의 [Tailscale 받기]를 누른다.
  2. 설치·로그인한 뒤 [다시 확인]을 누른다. 이어서 Tailscale을 끊고(Disconnect) [다시 확인], 로그아웃하고 [다시 확인]을 누른다.
  3. 준비 순서의 링크 셋(다운로드 페이지, 원격 데스크톱 설정 열기, 전원 설정 열기)과 보안 수칙 아래 'Tailscale 공식 안내: Windows 원격 데스크톱'을 누른다.
  4. (Pro PC) 원격 데스크톱을 끄고 [다시 확인]을 누른다. (Home PC가 있으면) 그 PC에서 섹션을 본다.
  5. [연결 편집]·[빠른 연결]에 [Tailscale 기기]가 있는지 1(없음)과 2(설치됨)에서 본다.
  6. 1의 상태(Tailscale 없음)에서 [빠른 연결] → [Tailscale 기기]를 누르고, 기기 모달의 [다운로드 페이지]와 [외부 접속 준비]를 차례로 누른다(2026-12-21 리뷰 반영 m4 — 링크가 늘 있으므로 Tailscale을 지우지 않아도 된다).
- 기대
  - 1: Tailscale 행이 ✖ "없음 · 두 PC 모두에 필요합니다."이고 [다운로드 페이지]가 `tailscale.com/download`를 기본 브라우저로 연다. ~~편집기·빠른 연결에 [Tailscale 기기]가 없다.~~ 편집기(RDP)·빠른 연결에도 [Tailscale 기기]가 있다(리뷰 반영 m4 — 누르면 6의 화면). 보안 수칙은 네 줄이다(로그인 계정의 2단계 인증, 접속받는 PC의 길고 추측하기 어려운 Windows 암호, 공식 사이트에서만 받고 자동 업데이트, 쓰지 않는 기기 지우기). 그 아래에 'Tailscale 공식 안내: Windows 원격 데스크톱' 링크가 있다.
    - 기본 브라우저로 열지 못하는 PC라면 "페이지를 열 수 없습니다" 모달에 주소와 [주소 복사]가 있고, 누르면 그 주소가 클립보드에 들어간다. 이 경우는 단위 테스트가 확인하므로 일부러 만들지 않는다.
  - 1-2: 진행 화면이 잠깐이라도 보이면 "Tailscale 주소입니다. 이 PC에 Tailscale이 없어 연결되지 않을 수 있습니다."와 [Tailscale 받기](보조)·[취소]가 있다. 연결은 기다리지 않고 바로 시작한다. 오류 화면은 "Tailscale 주소입니다. 이 PC에 Tailscale을 설치하고 상대 PC와 같은 계정으로 로그인하세요."와 [Tailscale 받기](주)·[다시 연결]·[외부 접속 준비]·[닫기]다(저장한 연결이어도 [편집]은 없다). 모달을 하나 열었다 닫으면 포커스가 [Tailscale 받기]에 간다. [Tailscale 받기]는 다운로드 페이지를 기본 브라우저로 연다.
  - 2: "연결됨" → "꺼져 있음" → "로그인 필요"로 바뀌고, 셋 다 [Tailscale 열기]가 있다.
  - 3: 각각 Tailscale 다운로드 페이지, Windows 설정의 원격 데스크톱, 전원 및 절전, Tailscale의 Windows RDP 안내가 열린다. 앱이 설정을 바꾸지 않는다.
  - 4: 원격 데스크톱 꺼짐이면 ○ "꺼짐 …"과 [원격 데스크톱 설정 열기]가 보인다. Home이면 "Home 에디션 · 이 PC는 RDP로 접속받을 수 없습니다 …"와 Google 원격 안내가 보인다.
  - 5: 1(없음)과 2(설치됨) 모두 RDP 편집기와 빠른 연결의 레이블 줄에 [Tailscale 기기]가 있다(Google 원격 편집기에는 없다). 링크 때문에 폼 높이가 달라지지 않는다.
  - 6: 기기 모달이 ✖ "이 PC에 Tailscale이 없습니다"와 "두 PC 모두에 Tailscale을 설치하고 같은 계정으로 로그인하세요. …"를 보인다. [다운로드 페이지]는 다운로드 페이지를 열고, [외부 접속 준비]는 설정 '외부 접속'을 기기 모달 위에 연다(빠른 연결·기기·설정 모달 셋이 겹친다). 설정을 닫으면 기기 모달로 돌아온다.
  - 앱을 시작할 때는 로그에 "Tailscale checked"가 없고, 섹션을 열거나 [다시 확인]을 누를 때만 생긴다.
- 기록: Windows 에디션, Tailscale 버전, 단계별 ✔/✘.

#### QA-53 접속받을 PC의 재부팅·절전·방화벽 — VP-04 (VP-S0 S0-4·S0-6)

- 단계
  1. B: Tailscale 설정에서 '무인 실행(Run unattended)'을 켠다. B를 다시 시작하고 **로그인하지 않는다**. A에서 B로 연결한다.
  2. B: 무인 실행을 끄고 다시 시작한다(로그인하지 않음). A에서 B로 연결한다.
  3. B: 관리자 권한 없이 PowerShell을 연다. 아래 명령으로 방화벽 규칙과 Tailscale 네트워크 프로필을 본다.

     ```powershell
     Get-NetConnectionProfile | Where-Object InterfaceAlias -like '*Tailscale*' | Select-Object InterfaceAlias, NetworkCategory
     Get-NetFirewallRule -Name 'RemoteDesktop-UserMode-In-TCP', 'RemoteDesktop-UserMode-In-UDP' | Select-Object Name, Enabled, Profile
     ```

  4. B: 절전 설정을 '안 함'으로 둔 채 한 시간 뒤 A에서 연결한다.
- 기대
  - 1: B가 Tailscale에서 온라인이고 A에서 로그온(NLA)까지 된다.
  - 2: B가 오프라인이다. A의 오류 화면에 상대 오프라인 안내가 있다.
  - 3·4: 규칙이 켜져 있고(Profile이 Tailscale 프로필을 포함) 연결된다.
- 기록
  - 1·2 결과, 무인 실행 메뉴의 실제 이름(영문·한글)
  - 3의 NetworkCategory·Enabled·Profile 값
  - S0-2가 방화벽을 바꾸지 않고 됐는지
  - 결과로 VP-S0의 S0-4·S0-6 행을 채운다. 방화벽 때문에 막혔으면 plans/VPN.md §2.3대로 VP-07을 다시 본다.

#### QA-54 비밀 정보와 로그 — VP 공통

- 단계
  1. QA-50–53을 마친 A의 QA 데이터 폴더에서 로그·`connections.json`·`settings.json`을 메모장으로 연다. B의 Tailscale 이름·IP, tailnet 이름, 계정 메일, `login.tailscale.com`을 찾기(Ctrl+F)로 본다. 저장하지 않고 닫는다. 찾을 값을 PowerShell 명령에 넣지 않는다(명령 기록에 남는다).
  2. (선택) Sysinternals Process Monitor로 RemoteView가 띄운 `tailscale.exe`의 명령줄을 본다. 필터: 상위 프로세스 = RemoteView.App, 작업 = Process Start.
- 기대
  - 1: Tailscale 쪽 로그 줄("Tailscale checked …", 세션 안내)에는 상태·개수·종류만 있다. 기기 이름·IP·tailnet·계정·로그인 링크가 없다. 다운로드 페이지·공식 안내를 연 줄에는 호스트(`tailscale.com`)만 있다.
    - 예외: RDP 계층의 기존 "connecting to {Host}" 줄과 사용자가 저장한 연결의 호스트(`connections.json`)에는 B의 주소가 있다. 지금 동작 그대로다.
  - 2: `tailscale.exe`의 명령줄은 모두 `status --json`이다. 그 밖에 띄운 것은 [Tailscale 열기]의 Tailscale 앱뿐이고 인수가 없다.
- 기록: 단계별 ✔/✘. 찾은 값이 있으면 그 로그 줄의 앞부분(값 없이)을 적는다.

### 5.4 사용자만 할 수 있는 확인 (M4·M7, 2026-12-20 정리)

자동 테스트는 이 PC에서 `rv-smoke.invalid`와 테스트 스위치(가짜 브라우저, 앱 자기 클립보드, about:blank, 파일 대화 상자 답 파일)만 쓰고, 시스템 설정을 바꾸지 않는다. 아래는 사람이 실제 환경에서만 볼 수 있다. 우선순위는 남은 결정(GR-S0)과 M4·M7 종료 기준 순이다. 결과는 §5 첫머리의 방법으로 PROGRESS.md에 적는다.

| 우선 | 필요한 것 | QA (단계) | 무엇을 정하거나 확인하는가 |
| --- | --- | --- | --- |
| 1 | 본인 Google 계정, **이 PC가 아닌** PC의 CRD 호스트와 PIN | QA-41 전체, QA-44 2–3 | GR-S0 S0-1·S0-3·S0-4를 앱으로 확인(주 경로 — 2026-12-21부터 항상 앱 안). 실패한 동작이 있으면 그것만 막는다(GR.md §2.3 '변경 (2026-12-21)'). 예전에 '브라우저 창'으로 저장한 연결도 앱 안에서 열리는지(QA-41 0) |
| 2 | 같은 계정과 호스트, 평소 쓰는 Edge·Chrome | QA-40 전체(9단계 10회 포함), QA-44 1 | 비상용 '브라우저로 열기'의 창 추적·[창으로 이동]·창 닫기·[앱 안에서 다시 열기], S0-2(링크 형식)·S0-5(10/10), 관리자 권한 실행(QA-40 8) |
| 3 | 사용자가 쓰던 mRemoteNG `confCons.xml`(더미 연결이면 충분) | QA-29 1–4·6–7 | M4 종료 기준(M4.md R14): 요약 숫자, 연결 2–3개의 값 비교, 마스터 암호, 원본 무변경 |
| 4 | 실 RDP 서버 1대(서로 다른 서버나 계정이 2개면 QA-32 전체) | QA-29 5, QA-30 5, QA-32 1–5, QA-43 4 | 가져온 암호·내보낸 .rdp·프로필로 실제 로그인, 일괄 연결 중 로그인 창이 겹치지 않음, RDP 클립보드 리디렉션이 가진 클립보드에서 빠른 연결이 멈추지 않음 |
| 5 | 실제 Windows 파일 대화 상자와 mstsc(서버 불필요) | QA-30 1–4·6–7, QA-31 전체 | UI 테스트는 대화 상자 대신 답 파일을 쓴다(§3). 대화 상자의 제목·형식·덮어쓰기 질문, `mstsc /edit`로 열기, mstsc가 저장한 파일 가져오기, 실제 백업 폴더·잠긴 파일 |
| 6 | 실제 클립보드 | QA-43 1–2·5, QA-41 3, QA-01 | 브라우저 주소 창에서 복사한 장치 링크의 제안, `https://` 없이 붙여넣은 링크의 안내, 앱 안 세션의 복사·붙여넣기 양방향, RDP 클립보드(QA-01). UI 테스트는 앱의 자기 클립보드만 쓴다 |
| 7 | 150% 배율(디스플레이 설정 변경), 배율이 다른 모니터 | QA-17 1·4·5, QA-33 6, QA-41 5·5c | M4·M7 화면(편집기 '직접 입력'·Google 원격 폼, 연결 목록 메뉴, 폴더·프로필 편집, 설정, 가져오기, 구성 요소)의 잘림·흐림, 분리 창을 다른 배율 모니터로 옮기기, 다른 배율 모니터에서 새로 연 앱 안 세션의 선명도·크기(재리뷰 2회차 m3) |
| 8 | 브라우저나 WebView2 런타임이 없는 PC(Windows 10 VM 등) | QA-42 3–5 | 실제로 없는 구성 요소의 오류 화면·안내, 설치한 뒤 [다시 확인] |
| (M8) | 두 집 PC, 같은 Tailscale 계정, B의 Windows 계정 | VP-S0, QA-50·51·53 | ADR-0007 확인 뒤. 실제 외부 접속 종단, 연결 중·실패 안내의 사유·시간, 재부팅·무인 실행·방화벽 — M8 종료 기준 |
| (M8) | Tailscale을 설치·끊기·로그아웃할 수 있는 PC 한 대(서버 불필요) | QA-52, QA-54 | 설정 '외부 접속'의 상태별 화면과 링크, 로그에 기기 정보가 없음 |
