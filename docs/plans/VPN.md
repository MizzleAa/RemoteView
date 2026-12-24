# 계획: VPN — 외부 접속(Tailscale 연동) (M8)

- 작성: 2026-12-21 (rv-architect)
- 근거
  - 사용자 결정(PROGRESS 2026-12-21 "외부 접속은 VPN 형식으로 한다")
  - [ADR-0007](../adr/0007-vpn-external-access.md)(**승인(2026-12-21)**)
  - 사용자 결정(PROGRESS 2026-12-21 "M8 외부 접속(VPN) 개발 착수"): Tailscale이 없는 곳에서는 공식 다운로드 링크를 안내하고, '외부 접속 준비' 안내에 보안 수칙을 넣는다(D8·D9·§5.5의 '사용자 결정 반영')
  - [PRD](../PRD.md) §3.8 VP-01–07
  - [ADR-0005](../adr/0005-sidebar-and-modal-shell.md)(셸), [ARCHITECTURE](../ARCHITECTURE.md) §5B
- 선행 조건
  - **1a단계는 ADR-0007이 승인된 뒤 시작한다.** 사용자가 다른 VPN을 이미 쓴다고 답하면(PRD §5 Q15) §2.3의 분기를 따른다.
  - 0단계(스파이크)는 저장소를 바꾸지 않으므로 언제든 해도 된다.
  - 코드를 고치는 에이전트는 포그라운드에서 순차로만 실행한다.
- 기존 계약: [plans/GR.md](GR.md) §5.2·§5.4(구성 요소 감지), §5.5(세션 상태 화면). 이 문서의 계약을 바꾸려면 이 문서를 먼저 고친다.
- 안전 규칙
  - **자동 테스트(단위·UI)는 실제 Tailscale을 쓰지 않는다.** 단위 테스트는 가짜 경계와 지어낸 JSON을 쓰고, UI 테스트는 Debug 스위치(§5.7)를 쓴다.
    - 스파이크를 위해 이 PC에 Tailscale을 설치한 뒤에도 마찬가지다. 그래서 UI 테스트는 기본으로 `REMOTEVIEW_TEST_TAILSCALE=missing`을 켠다.
  - UI 테스트는 Tailscale 주소로 연결하지 않는다. 기기 모달로 채운 주소는 저장하지 않거나 연결하지 않고 닫는다. 연결은 지금처럼 `rv-smoke.invalid`뿐이다.
  - 앱은 Tailscale 상태를 바꾸는 명령을 실행하지 않는다. 시스템 설정(방화벽·원격 데스크톱·전원)도 바꾸지 않는다. 읽기와 안내만 한다.
  - Tailscale 계정, 로그인 링크(`AuthURL`), 실제 기기 이름·IP·tailnet 이름은 문서·로그·픽스처·스크린샷·커밋 어디에도 남기지 않는다. 스파이크 결과는 키 이름·형식·결과만 적는다.

## 1. 범위

| 포함 | 제외 (사유) |
| --- | --- |
| VP-01 이 PC의 Tailscale 점검(설치·버전·서비스·로그인 상태·이 PC의 Tailscale 이름) — 설정 '외부 접속' | 자체 VPN·터널·스트리밍(Parsec형) — 사용자 결정, ADR-0007 |
| VP-02 Tailscale 기기에서 고르기(편집기 호스트 칸·빠른 연결 주소 칸 → 'Tailscale 기기' 모달) | Tailscale 켜기·끄기·로그인·exit node·subnet router 등 상태 변경 — D2 |
| VP-03 Tailscale 주소인 RDP 세션의 연결 중·실패 안내(상태 화면) | 다른 VPN(ZeroTier·공유기 VPN 등) 연동 — 주소 입력으로만 쓴다(ADR-0007 결정 2) |
| VP-04 외부 접속 준비 안내 + 이 PC 점검(에디션·원격 데스크톱 받기·포트) — 설정 '외부 접속' | VP-05 연결 목록의 상대 기기 온라인 표시(P2), VP-06 Wake-on-LAN(P2 보류), VP-07 방화벽 규칙 읽기 점검(P2, S0-4 뒤 결정) |
| `RemoteComponent.Tailscale`, 새 추상화 `ITailscale`·`IRemoteDesktopHostProbe`, Debug 테스트 스위치 2개 | Google 원격 세션의 Tailscale 안내(CRD는 자체 중계를 쓴다), 짧은 이름(`home-pc`) 판별 — D5 |

Rdp 프로젝트와 저장 스키마(`connections.json`·`settings.json`)는 바꾸지 않는다. 그래서 rv-rdp-dev 단계가 없다.

### 1.1 결정 (기본값 — 사용자 결정과 충돌 없음. 사용자에게 물을 것은 §7)

- **D1 — 앱은 VPN을 만들지 않는다.** 외부 접속은 사용자가 설치한 Tailscale이 맡고 RemoteView는 지금의 RDP로 Tailscale 주소에 연결한다. 연동(VP-01–03)은 Tailscale만이다. 다른 VPN은 호스트에 주소를 넣으면 된다.
- **D2 — 읽기 전용 연동.** 앱이 Tailscale에 대해 실행하는 프로세스는 두 가지뿐이다.
  - (a) `tailscale.exe status --json`
    - 인수는 고정이다(`LocalTailscale.CliArguments`).
    - `UseShellExecute=false`, `CreateNoWindow=true`
    - 제한 시간은 5초다. 넘으면 프로세스 트리를 끝낸다.
    - 표준 출력은 4M자까지만 받는다.
  - (b) [Tailscale 열기]: Tailscale 앱(GUI) 실행 파일을 인수 없이 띄운다.
  - 실행 파일은 서비스 `Tailscale`의 `ImagePath` 폴더나 `%ProgramFiles%\Tailscale`에서 찾은 **전체 경로**만 쓴다. `PATH` 검색·셸·관리자 권한 상승은 쓰지 않는다.
  - 실행하지 않는 명령: `up`·`down`·`login`·`logout`·`set`·`switch`·`serve`·`funnel`·`file`·`ping`·`debug`
- **D3 — 구성 요소 감지는 재사용하고, 화면은 따로 둔다.**
  - 재사용하는 것
    - 설치 여부·버전: 기존 `IComponentProbe`(레지스트리·파일, 동기, 수 ms)에 `RemoteComponent.Tailscale`을 더한다. 서비스 키가 있으면 설치, 버전은 `ImagePath` 실행 파일의 버전이다(CRD 호스트와 같은 규칙).
    - 공식 페이지: `ComponentLinks.DownloadPage(Tailscale)` = `https://tailscale.com/download`
    - 테스트 스위치 `REMOTEVIEW_TEST_COMPONENTS=missing:Tailscale`
  - 새로 두는 것: 실행 상태(서비스·BackendState·기기 목록). 프로세스가 필요하므로 새 `ITailscale.CheckAsync`(비동기)로 나눈다. `IComponentProbe`는 "레지스트리·파일만, 수 ms" 계약을 지킨다.
  - **기존 구성 요소 모달(Google 원격)에는 Tailscale 행을 넣지 않는다.** Tailscale 행은 설정 '외부 접속'의 '이 PC' 카드에 둔다(VP-01). 이유는 그 모달이 Google 원격 맥락이기 때문이다.
    - 설명이 "Google 원격 데스크톱을 열 때 쓰는 프로그램입니다"다.
    - 푸터 요약이 "앱 안에서 열 수 있습니다"다.
    - 여는 곳 셋이 모두 Google 원격이다.
    - 행을 넣으면 요약이 모호해지고 GR 스냅샷·UI 테스트가 바뀐다.
- **D4 — 확인 시점.** 앱 시작 때와 주기적으로는 확인하지 않는다(NFR-01). 확인하는 때는 아래뿐이다.
  - 설정 '외부 접속'을 처음 열 때와 [다시 확인]
  - 'Tailscale 기기' 모달을 열 때와 [다시 확인]
  - Tailscale 주소인 RDP 세션이 연결을 시작할 때와 네트워크 오류로 끝날 때
  - App의 `ITailscaleStatus`(싱글턴)가 동시 요청을 실행 하나로 묶는다(single-flight). 연결 시작은 2초 안의 결과를 다시 쓰고, 나머지는 늘 새로 확인한다. [Tailscale 열기]는 마지막 결과를 버린다.
- **D5 — Tailscale 주소 판별**(`TailscaleAddress.LooksLikeTailscale`)
  - IPv4 `100.64.0.0/10`
  - IPv6 `fd7a:115c:a1e0::/48`(대괄호 허용)
  - `<레이블>.….ts.net`: ASCII, 대소문자 무시, 끝 점 허용
  - 짧은 이름(`home-pc`)은 판별하지 않는다. 기기 모달은 늘 FQDN이나 IP를 넣는다.
  - 판별은 안내에만 쓰고 연결을 막지 않는다.
  - 100.64.0.0/10은 통신사·회사 CGNAT 대역이기도 하다. 그래서 이 대역의 IPv4 호스트에는 "Tailscale 없음"과 "이 네트워크에 그 기기가 없음" 안내를 하지 않는다(그 주소가 Tailscale 기기라고 확신할 수 없다). `*.ts.net`과 `fd7a:115c:a1e0::/48`은 확실한 Tailscale 주소로 본다.
- **D6 — 기기 모달이 넣는 값**
  - 기본은 MagicDNS 이름(`DNSName`에서 끝 점을 뺀 FQDN)이다. `MagicDNSEnabled = false`이거나 이름이 없으면 IP(IPv4 우선)다.
  - 사용자가 '기기 이름 \| IP 주소'로 바꿀 수 있다. 고른 것은 기억하지 않는다(저장 없음).
  - 편집기: 호스트를 채운다. 이름 칸이 비었을 때만 이름도 채운다(기기 이름). 포트는 그대로다.
  - 빠른 연결: 주소 칸에 넣기만 한다. 연결은 사용자가 Enter·[연결]로 한다.
- **D7 — 기기 목록**
  - 빼는 기기: 이 PC(`Self`), 공유받은 기기(`ShareeNode`)
  - 순서: 온라인 먼저 → Windows 먼저 → 이름순(대소문자 무시)
  - 고를 수 있는 기기: Windows가 아닌 기기(OS 표시 — xrdp 등), 오프라인 기기(마지막 연결 시각 표시), 키가 만료된 기기('로그인 만료' 표시)
  - 기기 목록은 저장하지 않고 로그에도 남기지 않는다.
- **D8 — VP-03 안내는 연결을 막거나 늦추지 않는다.** 진단은 `Connect()`와 따로 뒤에서 한다.
  - 리뷰 반영(2026-12-21, m1): 진단(확인 요청 포함)은 UI 스레드의 다음 차례에 시작한다. RDP 세션은 Connecting을 알린 **뒤에** ActiveX `Connect()`를 부르므로(`RdpSession`: `SetState(Connecting)` → `StartConnection()`), 상태 변경 알림 안에서 진단하면 2초 안의 결과(캐시)가 `Connect()`보다 먼저 세워졌다. 이제는 캐시된 결과도 `Connect()` 뒤에 세운다.
  - 연결 중 화면: 연결을 막는 원인만 보인다. 이 PC의 문제(없음·서비스·꺼짐·로그인·승인·연결 중)와 상대 PC 없음·오프라인·만료다.
  - 오류 화면: 끊김 종류가 Network·Unknown일 때만 보인다(인증·서버·원격 사용자 끊김에는 없음). 위 원인에 더해 아래 둘을 보인다.
    - 상대 PC 온라인: 원격 데스크톱·방화벽·'들어오는 연결 허용'을 확인하라고 한다.
    - 이름 해석 실패(사유 260): IP를 제안한다.
    - 리뷰 반영(2026-12-21, m2) — 이제 켜짐: 이 시도의 연결 중 화면이 **이 PC의 원인**(없음·서비스·꺼짐·로그인·승인·연결 중)을 말했는데, 실패 때의 새 확인에서 이 PC의 Tailscale이 실행 중이고 상대 PC가 온라인이면 위 두 안내 대신 "이제 켜져 있으니 [다시 연결]"이다(`TailscaleHint.NowRunning`). 그 시도는 연결을 시작할 때의 원인으로 실패했다(사용자가 연결 중에 [Tailscale 열기]로 켠 경우). 상대가 없음·오프라인·만료면 그 안내가 그대로다. 세션마다 연결 중에 세운 원인을 기억하고, 새 시도·로그온·연결됨 등 다른 상태가 되면 잊는다.
  - 주 버튼: 이 PC 문제면 [Tailscale 열기], Tailscale 없음이면 [외부 접속 준비], 나머지는 [다시 연결]이다(이제 켜짐도 [다시 연결]). 화면마다 주 버튼은 정확히 하나다.
    - **사용자 결정 반영 (2026-12-21)**: Tailscale 없음의 주 버튼은 **[Tailscale 받기]**(공식 다운로드 페이지 `ComponentLinks.DownloadPage(Tailscale)`)다. [외부 접속 준비]는 늘 보조 버튼이다(Tailscale 없음과 상대 PC 문제). 연결 중 화면의 Tailscale 없음에는 [취소] 앞에 [Tailscale 받기](보조)가 온다. 버튼은 넷 이하라서 Tailscale 없음의 오류 화면에는 [편집]이 없다(이 PC의 문제라 연결 설정을 고쳐도 소용없다. 세션 작업의 '연결 편집'은 그대로다).
  - LoggingOn·Connected·Reconnecting·Disconnected가 되면 안내를 지운다. RDP 세션만 대상이다.
- **D9 — VP-04는 설정의 새 섹션 '외부 접속'** 이다('Google 원격'과 '단축키' 사이, 새 모달 없음).
  - 내용: '이 PC' 카드(Tailscale 행 = VP-01, '원격 데스크톱 받기' 행 = 에디션·켜짐·포트)와 '준비 순서'
  - 상태 화면의 [외부 접속 준비]가 설정 모달을 이 섹션으로 연다(기존 `ShowModalAsync<SettingsViewModel>(vm => vm.SelectedSection = …)`).
  - Windows 설정 링크는 고정 두 개다: `ms-settings:remotedesktop`, `ms-settings:powersleep`. 앱은 시스템 설정을 바꾸지 않는다.
  - **사용자 결정 반영 (2026-12-21)**: 준비 순서 다음에 '보안 수칙'이 있다 — 로그인 계정(Google 등) 2단계 인증, 접속받는 PC의 강한 Windows 암호, 공식 사이트에서만 설치·자동 업데이트, 안 쓰는 기기는 관리 페이지에서 지우기 — 그리고 공식 RDP 안내 링크(`ComponentLinks.TailscaleRdpGuide`). 'Tailscale 기기' 모달의 Tailscale 없음 화면에도 [외부 접속 준비]가 있다(설정 모달이 그 모달 위에 뜬다 — 연결 목록 → 편집 → 프로필처럼 셋이 겹친다).
- **D10 — Home 에디션.** 이 PC가 Home이면 '원격 데스크톱 받기' 행이 "이 PC는 RDP로 접속받을 수 없습니다"와 Google 원격 안내를 보인다. 상대 PC의 에디션은 알 수 없다(Tailscale 피어 정보에 없다). 그래서 준비 순서 문구로 안내한다.
- **D11 — 비밀 정보·로그**: §5.6. 파서는 `AuthURL`·`User`·키·엔드포인트·`CapMap`을 읽지 않는다. 모델의 `ToString()`에는 이름·주소가 없다.
- **D12 — 가벼움.** 새 NuGet 패키지·프로젝트가 없다.
  - JSON은 `System.Text.Json`, 서비스 상태는 `advapi32` P/Invoke다(`LibraryImport` — Infrastructure는 이미 `AllowUnsafeBlocks`).
  - `System.ServiceProcess.ServiceController`는 공유 프레임워크에 없어(패키지) 쓰지 않는다.
  - Core `ArchitectureTests`의 금지 목록에 `System.Diagnostics.Process`를 더한다.
- **D13 — P2·보류**
  - VP-05 목록 온라인 표시: 폴링 없이 목록을 열 때 한 번
  - VP-06 Wake-on-LAN: Tailscale은 상대 집 LAN에 브로드캐스트를 보내지 않는다. 그 집에 늘 켜진 기기가 필요하다.
  - VP-07 방화벽 규칙 읽기 점검: §2.3 S0-4 분기
  - 무인 실행(`ForceDaemon`) 점검: `tailscale debug prefs`가 필요하다. 디버그 명령이라 D2에 맞지 않는다.

## 2. VP-S0 스파이크 (사용자 참여)

목적: 두 집 PC 사이 실제 RDP가 Tailscale로 되는지 확인한다. 그리고 앱이 기대는 사실(CLI 경로·출력 형식·서비스 이름·방화벽·끊김 사유·재부팅)을 확정한다. 결과는 `docs/spikes/VP-S0-results.md`(새 파일)에 적고, rv-architect가 이 계획 §1.1·§5와 PRD VP, DESIGN-SYSTEM 문구를 고친다.

### 2.1 준비

- 사용자가 한다
  - 두 집 PC(A = 접속하는 PC, B = 접속받을 PC)에 Tailscale을 설치(<https://tailscale.com/download>)한다. 둘 다 **같은 계정**으로 로그인한다.
  - 스파이크 항목 S0-3을 이 PC에서 하려면 이 PC에도 Tailscale을 설치·로그인한다. 설치는 사용자만 한다(에이전트는 설치하지 않는다).
  - 이 PC가 두 집 PC 중 하나라면 이 PC는 A(접속하는 쪽)로만 쓴다. 다른 PC에서 이 PC로 접속하면 지금 쓰는 콘솔 세션이 끊긴다(TESTING §5.1-1).
- 도구는 없다. 아래 읽기 전용 PowerShell 명령과 지금 게시본 RemoteView(호스트를 손으로 넣는다)만 쓴다.
- 기록은 값 없이 쓴다. 기기 이름·IP·tailnet 이름·계정·`AuthURL`은 적지 않는다(필요하면 'B', '100.x'로 줄인다).
- 개발 PC 사전 확인(2026-12-21, 읽기만)
  - Windows 11 Pro: `EditionID`=Professional, 빌드 26300, `ProductName`은 "Windows 10 Pro"로 남아 있다.
  - **원격 데스크톱 설정(`fDenyTSConnections`, 정책 값)과 방화벽 규칙 `RemoteDesktop-UserMode-In-TCP`·`-UDP`는 따로 켜지고 꺼진다.** 설정이 켜져 있어도 규칙이 꺼져 있을 수 있으니 접속받을 PC에서는 둘 다 본다.
  - Tailscale이 없는 PC: 서비스 키 `HKLM\SYSTEM\CurrentControlSet\Services\Tailscale`도, `%ProgramFiles%\Tailscale`도 없다.

### 2.2 항목

| # | 확인 | 방법 | 기록 | 통과 기준 |
| --- | --- | --- | --- | --- |
| S0-1 | 설치·로그인 | A·B에 설치하고 같은 계정으로 로그인한다. 관리 콘솔에서 두 기기와 MagicDNS(기본 켬)를 본다 | A·B의 Windows 에디션(Pro/Home), Tailscale 버전, MagicDNS 켬 여부 | 두 기기가 서로 온라인으로 보인다 |
| S0-2 | 실제 RDP | A의 RemoteView [새 연결]에 B의 MagicDNS 이름(`<B>.<tailnet>.ts.net`)을 넣고 연결한다. IP(`100.x`)로도 한다. 가능하면 A를 휴대폰 핫스폿에 붙여 밖에서도 한다 | 연결 여부·시간, 인증서 경고, 계정 종류(로컬/Microsoft 계정 — 암호인지 PIN인지), 텍스트 클립보드, `tailscale status`(텍스트)의 direct/relay | 이름·IP 둘 다 로그인까지 된다 |
| S0-3 | CLI 경로·출력 형식(이 PC 또는 A) | 아래 '명령 S0-3'. **보통 권한** PowerShell에서. 트레이 메뉴로 끊기(Disconnect) 뒤, 로그아웃 뒤에도 `BackendState`만 다시 본다 | 서비스 이름·상태·시작 유형, `ImagePath`, 폴더의 exe 이름과 파일 버전, 종료 코드·걸린 ms·출력 줄 수, 최상위 키와 형식, 피어 키와 형식(값 없음), 상태별 `BackendState`, `CurrentTailnet.MagicDNSEnabled` 유무 | `status --json`이 관리자 권한 없이 1초 안에 끝나고, §5.1 파서가 읽는 키가 모두 있다 |
| S0-4 | 방화벽·네트워크 프로필(B) | 아래 '명령 S0-4' | Tailscale 어댑터의 NetworkCategory, RDP 규칙의 Enabled·Profile, S0-2가 규칙을 바꾸지 않고 됐는지 | S0-2가 방화벽 변경 없이 된다 |
| S0-5 | 끊김 사유(A → B) | ① A의 Tailscale 끊기 → 이름·IP로 연결 ② B 절전·종료(5분 뒤) → 연결 ③ B의 원격 데스크톱 끄기 → 연결 ④ 연결된 채 B 절전 ⑤ A 로그아웃 상태로 연결 | 경우마다 앱 로그의 `disconnected: reason` 줄(사유·확장 코드), 실패까지 걸린 시간, ②에서 B가 `tailscale status`에 오프라인으로 바뀌는 데 걸린 시간 | VP-03 진단 표(§5.1 `Diagnose`)와 맞는다(다르면 표를 고친다) |
| S0-6 | 재부팅·무인 실행(B) | B의 Tailscale 설정에서 '무인 실행(Run unattended)'을 켜고 재부팅한다. B에 로그인하지 않고 A에서 연결한다. 무인 실행을 끄고 한 번 더 한다 | 켬·끔 각각 B가 온라인인지, 로그온(NLA)까지 되는지, 메뉴 이름(영문·한글) | 켬이면 로그인 전에도 연결된다 |
| S0-7 | [Tailscale 열기] | `& "$env:ProgramFiles\Tailscale\tailscale-ipn.exe"`(S0-3에서 확인한 GUI 이름)를 GUI가 실행 중일 때와 트레이에서 '종료(Exit)'한 뒤에 각각 실행한다 | 무엇이 보이는지(창·트레이 메뉴·알림·아무것도 없음) | 사용자가 켜기·로그인 메뉴에 닿는다 |

명령 S0-3 (값을 출력하지 않는다)

```powershell
Get-Service Tailscale | Select-Object Name, DisplayName, Status, StartType
(Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\Tailscale').ImagePath
Get-ChildItem "$env:ProgramFiles\Tailscale" -Filter *.exe | Select-Object Name, @{ n = 'Version'; e = { $_.VersionInfo.FileVersion } }
$sw = [Diagnostics.Stopwatch]::StartNew(); $out = & "$env:ProgramFiles\Tailscale\tailscale.exe" status --json; $code = $LASTEXITCODE; $sw.Stop()
"exit $code, $($sw.ElapsedMilliseconds) ms, $(@($out).Count) lines"
$s = ($out -join "`n") | ConvertFrom-Json
$s.PSObject.Properties | ForEach-Object { '{0} : {1}' -f $_.Name, $_.TypeNameOfValue }       # 최상위 키와 형식
"BackendState = $($s.BackendState)"
$p = @($s.Peer.PSObject.Properties)[0].Value
$p.PSObject.Properties | ForEach-Object { '{0} : {1}' -f $_.Name, $_.TypeNameOfValue }       # 피어 키와 형식
Remove-Variable out, s, p
```

명령 S0-4

```powershell
Get-NetConnectionProfile | Where-Object InterfaceAlias -like '*Tailscale*' | Select-Object InterfaceAlias, NetworkCategory
Get-NetFirewallRule -Name 'RemoteDesktop-UserMode-In-TCP', 'RemoteDesktop-UserMode-In-UDP' | Select-Object Name, Enabled, Profile
```

### 2.3 분기 (결과에 따라 이 계획·PRD·DESIGN-SYSTEM을 고친다)

| 결과 | 결정 |
| --- | --- |
| S0-2 통과 | 계획 그대로 |
| S0-2가 방화벽 때문에 실패(S0-4: 규칙 꺼짐, 또는 Tailscale 어댑터가 규칙 밖 프로필) | 준비 순서 4단계 문구를 실제 해결 방법으로 확정한다. VP-07(방화벽 읽기 전용 점검)을 P1로 올린다. 방법은 `INetFwPolicy2` 늦은 바인딩 읽기(그룹 `@FirewallAPI.dll,-28752`, TCP 3389 인바운드의 Enabled·Profiles)로, Infrastructure `IRemoteDesktopHostProbe` 뒤에 둔다. 쓰기는 하지 않는다 |
| S0-3: 경로·exe 이름·서비스 이름이 다름 | §5.3 상수와 `TailscaleInstallation` 규칙만 고친다 |
| S0-3: `status --json`이 관리자 권한을 요구하거나 2초를 넘음 | 제한 시간을 늘리거나(최대 10초), '상태를 읽지 못함' 문구에 그 이유를 넣는다. 앱은 권한을 올리지 않는다 |
| S0-3: 키 이름·형식이 다름 | Core 파서와 픽스처만 고친다(모르는 키는 무시하는 규칙은 그대로) |
| S0-5: 사유 코드·시간이 표와 다름 | `TailscaleDiagnosis`의 이름 해석 실패 판정(260)과 DESIGN-SYSTEM 문구를 고친다 |
| S0-6: 무인 실행이 꺼져 있으면 재부팅 뒤 접속 불가 | 준비 순서 3단계를 '필수'로 적는다(기본값). 메뉴 이름을 실제 표기로 고친다 |
| S0-7: 실행 중인 GUI를 다시 띄워도 아무것도 안 보임 | [Tailscale 열기]는 GUI가 꺼져 있을 때만 의미가 있다. 버튼 이름을 'Tailscale 실행'으로 바꾸고 문구에 "작업 표시줄 알림 영역의 Tailscale 아이콘에서 켜세요"를 더한다 |
| Q15 답: 다른 VPN을 이미 쓴다 | M8은 VP-04(일반 VPN 문구)만 하고 VP-01–03은 보류한다. ADR-0007을 고친다 |
| Q16 답: 접속받을 PC가 Home | 그 PC는 Google 원격(M7)으로 쓴다. M8은 그대로다(반대 방향에서 쓴다) |

사용자가 바로 참여할 수 없으면 1a–2c단계는 위 기본값으로 진행한다. 스파이크 결과는 상수·문구·파서 픽스처만 바꾸도록 한 곳에 모은다.

## 3. 수용 기준 → 검증

3단계(rv-tester, 2026-12-24)에서 예정 이름을 **실제 테스트 이름**(`클래스.메서드`, 같은 클래스는 묶어서)으로 맞추고, PRD §3.8 VP-01–04와 'VP 공통'의 수용 기준을 절 단위로 나눠 대응시켰다. 이름은 테스트 소스와 대조했다(고친 이름 3개). 결과: 기준 20개 모두 자동 테스트가 있고, 그중 19개는 두 집 PC·실제 Tailscale로 보는 수동 QA([TESTING.md](../TESTING.md) §5, QA-50–54)도 있다. 빈칸은 없다. 이번에 메운 빈칸은 굵은 이름이다. VP-05–07(P2)은 M8 범위 밖이라 표에 넣지 않았다.

표의 UI 테스트(`RemoteAccessTests`·`TailscaleDevicesTests`·`TailscaleHintTests`, 15개 사례)는 2026-12-24에 처음 돌려 모두 통과했고, 스냅샷을 라이트·다크로 검토했다. §5.8에서 미룬 n10도 확인했다: 안내 없는 연결 중 화면의 버튼은 [취소] 하나이고 문구 아래 가운데에 있으며, [Tailscale 기기] 링크가 있어도 호스트 칸과 포트 칸이 같은 줄에 있다(둘 다 단언을 더했다 — TESTING.md §3). 마지막 행의 '기존 테스트에 회귀가 없다'는 같은 날 한 번 걸렸다: [Tailscale 기기] 링크가 탭 순서에서 호스트 칸보다 앞에 와서 `KeyboardFlowTests.ConnectionLifecycle_KeyboardOnly_Works`가 실패했다. 폼 틀의 순서를 고친 뒤(DESIGN-SYSTEM §3.3) `verify.ps1 -Mode Full`이 모두 통과했다(16:38).

| 기준 (PRD §3.8) | 자동 테스트 (실제 이름) | 수동 QA |
| --- | --- | --- |
| VP-01 설치·버전·서비스·로그인 상태(연결됨·꺼짐·로그인 필요·승인 대기·연결하는 중)를 구분하고 상태마다 아이콘·문구가 다르다. 서비스가 꺼졌거나 CLI가 실패하면 '서비스가 실행 중이 아님'·'상태를 읽지 못함'(창구 자체가 실패해도 — 확인 중 표시가 멈추지 않는다, 리뷰 반영 m3). MagicDNS가 꺼져 있으면 이 PC의 이름 대신 IP(n7) | Core `TailscaleStatusParserTests`: `Running_ReadsStateSelfPeersAndMagicDns`, `SignedOut_ReadsTheStateOnly_NeverTheLoginLink`, `Stopped_ReadsTheStateAndMagicDnsOff`, `UnknownState_IsUnknown_AndUnknownFieldsAreIgnored`. Infra `LocalTailscaleTests`: `NotInstalled_RunsNothing`, `ServiceNotRunning_RunsNothing`, `ServiceStateUnknown_StillAsksTheCli`, `CliMissing_IsUnavailable_AndRunsNothing`, `CliFailures_AreUnavailable`(시작 실패·시간 초과·상한 초과·종료 코드·해석 실패), `Ready_ParsesTheStatus`. `WindowsServiceStatusTests`: `CurrentState_MapsToRunState`, `RunningAndUnknownServices`. `ComponentProbeTests`: `Tailscale_InstalledFromItsService_VersionOfItsExecutable`, `Tailscale_NoService_IsNotInstalled`. App `RemoteAccessSettingsViewModelTests`: `TailscaleRow_PerAvailabilityAndState`, `Running_NamesThisPc_AndCountsTheDevices`, `Running_MagicDnsOff_GivesThisPcsAddress`, `GatewayFailure_ReadsAsUnreadable_NeverSpins`. **`RemoteAccessBoundaryTests.StateIcons_DifferInShapeAndColor`**. UI `RemoteAccessTests`: `Settings_ShowsThisPcAndTheGuide`, `Settings_TailscaleStopped_OffersToOpenIt`, `Settings_NoTailscale_HomeEdition`, 스냅샷 `settings-remote-access`·`-stopped`·`-missing` | QA-52 |
| VP-01 없으면 [다운로드 페이지](공식 페이지를 기본 브라우저로, 못 열면 주소와 [주소 복사] — 사용자 결정 2026-12-21), 설치돼 있으면 [Tailscale 열기], [다시 확인]. Google 원격용 구성 요소 모달에는 행이 없다(D3) | Core `ComponentLinksTests`: `Tailscale_DownloadPage_IsTheOfficialPage`, `DownloadPages_AreOfficialHttpsPages`. App `RemoteAccessSettingsViewModelTests`: `Download_OpensTheOfficialPage_OrOffersTheAddressToCopy`, `OpenTailscale_StartsTheApp_OrSaysItCouldNot`, `Recheck_ChecksBothRowsAgain`. `ComponentsViewModelTests.Detect_ReadsOnlyTheComponentsItShows`. UI `RemoteAccessTests`: `Settings_ShowsThisPcAndTheGuide`([Tailscale 열기]·[다시 확인]), `Settings_NoTailscale_HomeEdition`([다운로드 페이지] 있음) | QA-52 |
| VP-01 앱 시작 때 확인하지 않고 섹션을 처음 열 때 한다. 확인은 서비스 키·SCM·CLI 한 번뿐이고 창 없이 5초 안에 끝난다 | Infra `LocalTailscaleTests`: `RunsOnlyTheCli_WithStatusJson_NoWindow`, `CheckAsync_DoesNotBlockTheCaller`. `WindowsProcessRunnerTests`: `StartInfo_FullPathFixedArguments_NoShellNoWindow`, `Timeout_KillsTheProcessTree`, `OutputOverTheLimit_IsTooLarge_AndTheProgramIsEnded`. App `RemoteAccessSettingsViewModelTests`: `ChecksOnlyWhenTheSectionOpens`, `FirstPaint_RegistryRowsAtOnce_TheTailscaleStateAfterItsCheck`. `TailscaleStatusCacheTests`: `ConcurrentRequests_ShareOneCheck`, `Age_IsMeasuredOnTheMonotonicClock_NotTheWallClock`(n1). UI `RemoteAccessTests.Settings_ShowsThisPcAndTheGuide`(시작 뒤와 설정을 연 뒤 "Tailscale checked" 0줄 → 섹션을 연 뒤 1줄) | QA-52 |
| VP-02 RDP 편집기·빠른 연결의 [Tailscale 기기]는 설치 여부와 관계없이 늘 보이고 감지하지 않는다(리뷰 반영 m4). 없으면 기기 모달이 [다운로드 페이지]와 [외부 접속 준비](설정 '외부 접속'을 이 모달 위에)를 보인다 | App `ConnectionEditorTailscaleTests.Picker_AlwaysForRdp_InstalledOrNot`, `QuickConnectTailscaleTests.Picker_WithoutTailscale_OpensTheInstallGuide`, `TailscaleDevicesViewModelTests.NotInstalled_OffersTheDownloadPageAndTheGuide`. UI `RemoteAccessTests.Settings_NoTailscale_HomeEdition`(새 연결에 링크, 빠른 연결 → 기기 모달의 없음 화면 → [외부 접속 준비]), `SnapshotTests.Screens_LightAndDark_AreCaptured`(편집기 '직접 입력' 맞춤 단언에 [Tailscale 기기]), 스냅샷 `tailscale-devices-missing`·`connection-editor-tailscale` | QA-50, QA-52 |
| VP-02 목록: 이 PC·공유받은 기기 제외, 온라인→Windows→이름순, 이름·OS·IPv4·온라인/오프라인·로그인 만료 | Core `TailscaleStatusParserTests`: `ShareeNodes_AreLeftOut`, `Addresses_OnlyValidTailscaleIps_IPv4First`, `LastSeen_ZeroTimeIsNull`. App `TailscaleDevicesViewModelTests`: `Running_ListsPeers_OnlineThenWindowsThenName_WithoutSelfOrSharees`, `OfflineAndExpired_CanBeChosen_AndSaySo`. `TailscaleTextTests`: `LastSeen_TodayYesterdayThisYearOtherYear_InLocalTime`, `OsName_KnownNamesAndTheRest`. UI `TailscaleDevicesTests.Editor_PicksADevice_FillsHostAndName`(세 기기의 순서, 이 PC 없음), 스냅샷 `tailscale-devices` | QA-50 |
| VP-02 넣는 값: MagicDNS 이름(FQDN, 끝 점 없음)이 기본이고 'IP 주소'로 바꿀 수 있다. 꺼져 있으면 IP. 편집기는 이름이 비었을 때만 이름도. 빠른 연결은 넣기만 하고 연결하지 않는다 | Core `TailscaleStatusParserTests.DnsName_OnlyAsciiHostLabels_WithoutTheTrailingDot`. App `TailscaleDevicesViewModelTests`: `AddressKind_NameByDefault_IpWhenMagicDnsIsOff`, `DeviceWithoutAName_GetsItsIp`, `Choose_GivesTheFqdnOrIp`. `ConnectionEditorTailscaleTests`: `Pick_FillsHost_AndNameOnlyWhenEmpty`, `Pick_Cancelled_ChangesNothing`. `QuickConnectTailscaleTests`: `Pick_FillsTheAddress_DoesNotConnect`, `Pick_Cancelled_ChangesNothing`. UI `TailscaleDevicesTests`: `Editor_PicksADevice_FillsHostAndName`(이름), `QuickConnect_PicksADevice_FillsTheAddress`(IP, "connecting to" 0줄) | QA-50 |
| VP-02 없음·꺼짐·로그인 필요·읽지 못함이면 목록 대신 원인과 동작을 보인다(창구 자체가 실패해도 — m3). [다시 확인]은 고른 주소 종류와 같은 기기를 그대로 둔다(n6) | App `TailscaleDevicesViewModelTests`: `Opens_WithOneFreshCheck_AndTheRingUntilItAnswers`, `Problems_ShowTheCauseAndActions`, `GatewayFailure_ShowsUnreadable_AndRecheckWorks`, `Recheck_ChecksAgain_AndShowsTheNewState`, `Recheck_KeepsTheChosenKindAndDevice`, `Recheck_DefaultKind_FollowsMagicDns_UntilTheUserChooses`, `OpenTailscale_StartsTheApp_OrSaysItCouldNot`. UI `TailscaleDevicesTests.Picker_Stopped_ShowsTheCause`, 스냅샷 `tailscale-devices-stopped` | QA-50, QA-52 |
| VP-02 기기 목록을 저장하지도 로그에 남기지도 않는다 | App `TailscaleDevicesViewModelTests`: `Modal_KeepsNoDeviceList_AndLogsNothing`, `Row_ToString_HasNoNameOrAddress`(n2). UI `TailscaleDevicesTests`: `Editor_PicksADevice_FillsHostAndName`(취소하면 `connections.json`에 없음), 두 흐름 모두 **로그에 픽스처의 기기 이름·주소·tailnet 없음**(3단계 추가) | QA-54 |
| VP-03 Tailscale 주소 판별(100.64/10, fd7a:115c:a1e0::/48, `*.ts.net`)과 기기 찾기 | Core `TailscaleAddressTests`: `IsTailscaleIp_OnlyTheTwoRanges`, `LooksLikeTailscale_IpRangesAndTsNetNames`(닮은꼴·`evil-ts.net`·`x.ts.net.example.com` 거부), `FindPeer_ByAddressOrDnsName`. App `TailscaleSessionHintsTests`: `IsTailscaleHost_TheTwoRangesAndTsNet_InvalidOnlyWithTheSwitch`, `OnlyRdpSessionsToTailscaleHosts` | QA-51 |
| VP-03 진단: 이 PC 상태 → 원인, 상대 없음·오프라인·만료·온라인, 이름 해석 실패(IP 제안), 연결 중에는 막는 원인만, 100.64/10 IPv4에는 '없음'·'기기 없음'을 말하지 않음, 연결 중 원인이 이 PC였고 이제 켜져 있으면 '이제 켜짐'(m2) | Core `TailscaleDiagnosisTests`: `ThisPcStates_MapToTheirHints`, `Peer_MissingOfflineExpiredOnline`, `Connecting_ShowsBlockingCausesOnly`, `NameLookupFailed_SuggestsTheIp_OnlyForNames`, `SharedRangeIPv4_NeverBlamesAMissingTailscaleOrDevice`, `ThisPcsOwnAddress_IsNotAMissingDevice`, `CauseOnThisPcWhileConnecting_RunningNow_SaysToReconnect`, `OtherCausesWhileConnecting_ChangeNothing`. App `TailscaleSessionHintsTests`: `NameLookupFailed_SuggestsTheIp`, `SharedRangeIPv4_NeverBlamesAMissingTailscaleOrDevice`, `Failure_AfterTheConnectingScreenBlamedThisPc_SaysItIsOnNow` | QA-51 |
| VP-03 연결을 막거나 늦추지 않는다(진단은 `Connect()` 뒤 UI 스레드의 다음 차례 — m1). 네트워크·알 수 없음 끊김에만 보이고 연결되면 지운다. 늦게 온 결과는 버린다. 연결 중 원인은 그 시도의 실패에만 쓴다 | App `TailscaleSessionHintsTests`: `Connecting_NeverDelaysConnect`, `Connecting_CachedAnswer_IsShownOnTheNextTurn_AfterConnect`, `Connecting_TurnAfterTheSessionMovedOn_AsksNothing`, `Error_NetworkOrUnknownOnly_FreshCheck`, `Connected_ClearsTheHint`, `StaleResult_IsIgnored`, `OlderCheck_AnsweringLate_IsDropped`, `ClosedOrRecreatedSessions_AreNoLongerFollowed`, `ConnectingCause_IsForgottenOnceTheAttemptMovesOn`. UI `TailscaleHintTests.QuickConnect_TailscaleStopped_ErrorScreenOffersToOpenIt`("connecting to" 1줄 그대로) | QA-51 |
| VP-03 문구와 버튼: 이 PC 문제면 [Tailscale 열기], 없으면 [Tailscale 받기], 나머지는 [다시 연결]이 주 버튼(화면마다 하나, 버튼 넷 이하). [외부 접속 준비]는 늘 보조. 연결 중에는 보조 버튼이 [취소] 앞 | App `SessionViewModelTailscaleTests`: `Hint_SelectsTextAndButtons`, `ExactlyOneMainButton_AtMostFourButtons`, `WithoutTheApp_ReconnectIsTheMainButton`, `Connecting_ShowsItsSentence_AndSecondaryButtonsBeforeCancel`, `OtherScreens_ShowNoHint`, `NoHint_TheStatusScreenStaysAsItWas`. XAML `SessionStatusButtonTests`: `TailscaleButtons_FollowTheViewModel_AndTheHintSitsAboveTheErrorCode`, `FirstFocus_FollowsTheButtonOrder_WithoutEditOrClose`. UI `TailscaleHintTests`: `QuickConnect_TailscaleStopped_ErrorScreenOffersToOpenIt`, `PeerOffline_ErrorScreenSaysSo_AndOpensTheGuide`, 스냅샷 `session-tailscale-stopped`·`-offline` | QA-51 |
| VP-03 동작: [Tailscale 열기](못 띄우면 오류), [Tailscale 받기](다운로드 페이지, 못 열면 주소와 [주소 복사]), [외부 접속 준비](설정 '외부 접속')가 그 세션의 창 위에서 된다 | App `SessionWorkspaceTailscaleTests`: `OpenTailscale_FailureShowsAnError_OverTheSessionsWindow`, `DownloadTailscale_OpensTheDownloadPage_FailureOffersTheAddressToCopy`, `RemoteAccessGuide_OpensSettingsAtItsSection_OverTheSessionsWindow`, `InTheMainWindow_TheModalsBelongToIt`. UI `TailscaleHintTests`: `QuickConnect_TailscaleStopped_ErrorScreenOffersToOpenIt`(로그 1줄), `PeerOffline_ErrorScreenSaysSo_AndOpensTheGuide` | QA-51, QA-52 1-2 |
| VP-04 이 PC 점검: 에디션(Pro 계열·Home·모름), 원격 데스크톱 켜짐(정책 우선), 포트, Windows 이름. Home이면 접속받을 수 없다는 말과 Google 원격 안내, 꺼져 있으면 [원격 데스크톱 설정 열기] | Infra `RemoteDesktopHostProbeTests`: `Edition_ProHomeServerUnknown`, `Enabled_PolicyWinsOverTheSetting`, `WindowsName_SaysWindows11FromBuild22000`, `Port_IsReadOrNull`, `Unreadable_IsUnknownNotAnException`. App `RemoteAccessSettingsViewModelTests.RdpHostRow_ProOnOffHomeUnknown`. UI `RemoteAccessTests`(세 테스트가 켜짐·꺼짐·Home) | QA-52, QA-53 |
| VP-04 준비 순서 일곱 단계와 보안 수칙 넷(사용자 결정 2026-12-21), 고정 링크(다운로드·Tailscale RDP 안내·Windows 설정 두 개). 설정에서 'Google 원격'과 '단축키' 사이 | Core `ComponentLinksTests.TailscaleRdpGuide_IsTheOfficialKb`. App `RemoteAccessSettingsViewModelTests`: `Guide_HasTheSevenSteps`, `SecurityTips_AreInTheGuide`, `Links_AreTheFixedPages`, `WindowsSettingsPage_Fails_SaysWhereToGo`. `SystemLauncherTests`: `OpenSettingsPage_OnlyTheTwoFixedPages`, `OpenSettingsPage_Fails_IsFalse_AndLogsThePageOnly`. `SettingsViewModelTests.Sections_IncludeRemoteAccess_BetweenGoogleRemoteAndShortcuts`. UI `RemoteAccessTests.Settings_ShowsThisPcAndTheGuide`(링크 넷, 수칙 넷) | QA-52 |
| VP-04·VP-01 앱은 시스템 설정·서비스를 읽기만 하고 바꾸지 않는다. 설치·로그인·켜기를 대신하지 않는다 | **App `RemoteAccessBoundaryTests`: `TheApp_ChangesNoSystemSettingNorService`(레지스트리 쓰기·서비스 제어·방화벽·전원 명령이 src에 없음), `TheRule_MatchesWhatChangesThePc`**. Infra `RemoteDesktopHostProbeTests.ReadsOnlyTheDocumentedValues_FromTheMachine` | QA-52, QA-54 |
| 공통·VP-03: 상태를 바꾸는 명령 없음(D2). 고정 인수·전체 경로만(서비스 `ImagePath`는 펼치지 않고 읽고, 환경 변수가 들었으면 버린다 — n3) | Infra `LocalTailscaleTests`: `RunsOnlyTheCli_WithStatusJson_NoWindow`, `OpenApp_StartsTheAppWithoutArguments`, `OpenApp_WithoutTheApp_IsFalse`, `OpenApp_ReadsNoFileVersion`(n4), `FindsTheFolderFromTheServiceOrProgramFiles_NeverThePath`(`%` 사례 포함). `WindowsProcessRunnerTests.NotAFullPath_IsRefused_NeverSearched`, `ComponentProbeTests.WindowsRegistryReader_LeavesEnvironmentVariablesUnexpanded`(n3). **App `RemoteAccessBoundaryTests.TheApp_StartsProgramsFromTheKnownPlacesOnly`** | QA-54 |
| 공통: 비밀 정보 — 로그·저장 파일에 기기 이름·IP·tailnet·계정·`AuthURL`·JSON 없음, 모델 `ToString()`에 이름·주소 없음(사용자가 저장한 연결의 호스트는 예외) | Core `TailscaleStatusParserTests`: `FieldsThatAreNeverRead_StayOutOfTheModel`, `ToString_HasNoNamesOrAddresses`. `TailscaleDiagnosisTests.ToString_HasNoNamesOrAddresses`. Infra `LocalTailscaleTests`: `Logs_HaveNoNamesAddressesOrLoginLink`, `Logs_StateAndCounts_ForEveryState`, `OpenApp_StartFails_IsFalse_AndLogsTheTypeAndCodeOnly`. App `TailscaleSessionHintsTests.Logs_HaveNoDeviceNamesOrAddresses`, `TailscaleDevicesViewModelTests.Row_ToString_HasNoNameOrAddress`(n2). UI `RemoteAccessTests`·`TailscaleDevicesTests`·`TailscaleHintTests`(로그에 픽스처의 이름·주소·tailnet 없음) | QA-54 |
| 공통: 가벼움·경계 — 새 NuGet 패키지 없음, 사이드바 버튼 그대로, Core에 프로세스 없음, ViewModel은 Core 추상화만 | **App `RemoteAccessBoundaryTests.TheApp_HasOnlyTheRecordedPackages`**, `ShellViewModelTests.Sidebar_HasTheSevenButtonsInOrderWithShortcutTooltips`, `ArchitectureTests.ViewModels_DoNotReferenceUiFrameworkTypes`, `AppServicesCompositionTests.Container_IsValid_AndMakesTheGoogleRemoteServices`(컨테이너 전체). Core `ArchitectureTests.CoreAssembly_ReferencesNoUiPlatformOrUpperLayerAssemblies`(금지 목록에 `System.Diagnostics.Process`) | QA-19(시작 시간 그대로) |
| 공통: 자동 테스트는 실제 Tailscale을 쓰지 않는다. RDP·Google 원격 기능과 기존 테스트에 회귀가 없다 | App `TestSwitchTests.TailscaleSwitches_AreDebugOnly_StartNoProcess_AndAreLoggedAsWarnings`, `TestTailscaleTests`(6), **`UiTestSafetyTests.TheApp_StartsInOnePlace_WithTheSafeDefaults`**(모든 UI 테스트가 `missing`으로 시작). 기존 테스트 전부(`verify.ps1 -Mode Full`) | — (로컬 자동으로 충분) |

## 4. 작업 단계 (포그라운드, 순차)

단계마다 **문서 먼저**(§8의 해당 항목) 고친 뒤 코드를 고친다.

| 단계 | 담당 | 내용 | 생성·수정 파일 | 완료 조건 |
| --- | --- | --- | --- | --- |
| 0 | 사용자 (오케스트레이터가 명령을 안내) | VP-S0 스파이크(§2) | 저장소 밖. `docs/spikes/VP-S0-results.md`(신규, 값 없이) | 분기(§2.3) 결정. rv-architect가 이 계획·PRD·DESIGN-SYSTEM을 고친다 |
| 1a | rv-core-dev | Core(순수): 모델·파서·주소·진단·새 추상화(§5.1·§5.2). `RemoteComponent`는 아직 바꾸지 않는다 | Core: 새 `Tailscale/TailscaleStatus.cs`·`TailscaleStatusParser.cs`·`TailscaleAddress.cs`·`TailscaleDiagnosis.cs`, 새 `Abstractions/Tailscale.cs`(`ITailscale`·`TailscaleSnapshot` 등)·`Abstractions/RemoteDesktopHost.cs`, `Services/ComponentLinks.cs`(`TailscaleRdpGuide` 상수). 테스트: Core.Tests 새 `TailscaleStatusParserTests`·`TailscaleAddressTests`·`TailscaleDiagnosisTests` + 픽스처 `Tailscale/*.json`(지어낸 값, 출력 폴더로 복사), `ComponentLinksTests`(RDP 안내 링크)·`ArchitectureTests`(금지 목록 + `System.Diagnostics.Process`) | verify 통과. 새 형식은 아직 아무도 쓰지 않으므로 다른 프로젝트는 그대로 컴파일·통과한다 |
| 1b | rv-core-dev | Infrastructure(§5.3) + `RemoteComponent.Tailscale`(D3). 설치 찾기·서비스 상태·프로세스 실행·`LocalTailscale`·`RemoteDesktopHostProbe`·`ComponentProbe` | Core: `Abstractions/Components.cs`(`RemoteComponent.Tailscale`를 끝에, 문서 주석 "RemoteView가 쓰는 프로그램"으로), `Services/ComponentLinks.cs`(`DownloadPage(Tailscale)`). Infra: 새 `Tailscale/LocalTailscale.cs`·`TailscaleInstallation.cs`·`WindowsServiceStatus.cs`(LibraryImport)·`ProcessRunner.cs`, 새 `Components/RemoteDesktopHostProbe.cs`, `Components/ComponentProbe.cs`(Tailscale, `ExecutableFromCommandLine` 공유), `Components/WindowsComponentSources.cs`(`IRegistryReader.GetInt32`). 테스트: Infrastructure.Tests 새 `LocalTailscaleTests`·`RemoteDesktopHostProbeTests`·`WindowsProcessRunnerTests`(cmd.exe만)·`WindowsServiceStatusTests`(읽기만), `ComponentProbeTests`(모든 구성 요소 단언 포함) 갱신, Core.Tests `ComponentLinksTests`(Tailscale 행). **예외 허용**: 열거 값이 늘면 App.Tests의 `FakeComponentProbe`(사전 조회)가 `ComponentsViewModel`의 전체 감지에서 실패하므로, 이 단계가 `tests/RemoteView.App.Tests/TestSupport.cs`의 그 사전에 `Tailscale`(없음) 한 줄만 더한다. App 코드는 고치지 않는다 | verify 통과. 실제 Tailscale·네트워크를 쓰지 않는다. 구성 요소 모달(Google 원격)의 행·문구는 그대로다(D3) |
| 2a | rv-ui-dev | 공통(DI·캐시·스위치·실행기) + 설정 '외부 접속'(VP-01·VP-04, §5.4.1, §5.5의 1) | App: 새 `Services/ITailscaleStatus.cs`(+ `TailscaleStatusCache`), 새 `Services/TestTailscale.cs`·`TestRemoteDesktopHostProbe.cs`(Debug), `Services/TestComponentProbe.cs`(Tailscale), `Services/SystemLauncher.cs`(`OpenSettingsPage`), `TestSwitches.cs`, `AppServices.cs`, 새 `ViewModels/Modals/RemoteAccessSettingsViewModel.cs` + `Views/Modals/RemoteAccessSettingsView.xaml`, `ViewModels/Modals/SettingsViewModel.cs`(섹션) + `Views/Modals/SettingsView.xaml`, `Resources/Strings.resx`. 테스트: App.Tests 새 `TailscaleStatusCacheTests`·`RemoteAccessSettingsViewModelTests`, `SettingsViewModelTests`·`SystemLauncherTests`·`TestSwitchTests`·`AppServicesCompositionTests` 갱신, `TestSupport`(가짜 `ITailscale`·`ITailscaleStatus`·`IRemoteDesktopHostProbe`). UiTests: `AppSession.Launch` 기본 스위치 2개, 새 `RemoteAccessTests`, 스냅샷 | verify Full 통과. 스냅샷 검토(DESIGN-SYSTEM §7) |
| 2b | rv-ui-dev | 'Tailscale 기기' 모달 + 편집기·빠른 연결 연결점(VP-02, §5.5의 2·3) | App: 새 `ViewModels/Modals/TailscaleDevicesViewModel.cs` + `Views/Modals/TailscaleDevicesView.xaml`, `Views/Modals/ModalTemplates.xaml`, `ViewModels/Modals/Editor/ConnectionEditorViewModel.cs` + `ConnectionEditorView.xaml`(호스트 칸 Accessory), `ViewModels/Modals/QuickConnectViewModel.cs` + `QuickConnectView.xaml`(주소 칸 Accessory), `Resources/Strings.resx`. 테스트: App.Tests 새 `TailscaleDevicesViewModelTests`·`ConnectionEditorTailscaleTests`·`QuickConnectTailscaleTests`. UiTests 새 `TailscaleDevicesTests`, 스냅샷 | verify Full 통과. RDP '직접 입력' 기본 섹션이 여전히 스크롤 없이 들어간다(`SnapshotTests` 단언) |
| 2c | rv-ui-dev | 세션 안내(VP-03, §5.4.2, §5.5의 4) | App: 새 `Sessions/TailscaleSessionHints.cs`, `Sessions/SessionViewModel.cs`(안내 속성·버튼·주 버튼 규칙), `Sessions/SessionWorkspace.cs`(`ISessionActions` 두 멤버, 안내 연결·해제), `Views/Sessions/SessionView.xaml(.cs)`(안내 상자·버튼 순서·첫 포커스), `Resources/Strings.resx`. 테스트: App.Tests 새 `TailscaleSessionHintsTests`·`SessionViewModelTailscaleTests`·`SessionWorkspaceTailscaleTests`, `SessionStatusButtonTests` 갱신. UiTests 새 `TailscaleHintTests`, 스냅샷 | verify Full 통과. 기존 RDP·Google 원격 상태 화면 테스트·스냅샷 변화 없음(안내가 없을 때) |
| 3 | rv-tester | 수용 기준 ↔ 테스트 매핑(§3 실제 이름), 빠진 테스트, Full 검증, TESTING §3 스냅샷 목록·§5 QA-50–54 다듬기 | tests/*, docs/TESTING.md | 매핑 표에 빈칸 없음 |
| 4 | rv-reviewer | 리뷰: 프로세스 실행(고정 인수·전체 경로·제한 시간·트리 종료·출력 상한), 파서 방어(깊이·길이·형식), 비밀 정보·로그, 연결을 막지 않음·늦은 결과, 주 버튼·첫 포커스, MVVM 경계, 가벼움(시작 경로에서 확인 없음) | (읽기 전용) | Blocker/Major 해결 |

## 5. 레이어 경계 계약 (이름 고정 — 바꾸려면 이 문서를 먼저 고친다)

### 5.1 Core — 모델·파서·주소·진단 (1a단계, `RemoteView.Core.Tailscale`)

```csharp
namespace RemoteView.Core.Tailscale;

/// <summary>ipn.State 문자열(`BackendState`, 대소문자 무시). 모르는 값은 Unknown.</summary>
public enum TailscaleBackendState { Unknown = 0, NoState, NeedsLogin, NeedsMachineAuth, Stopped, Starting, Running }

/// <summary>기기 하나(이 PC 또는 피어). 표시·연결에 쓰는 값만 담는다. 불변.</summary>
public sealed record TailscaleDevice
{
    /// <summary>표시 이름: DNS 이름의 첫 레이블(머신 이름), 없으면 정리한 HostName. 비지 않는다.</summary>
    public required string Name { get; init; }
    /// <summary>MagicDNS FQDN(끝 점 없음). 소문자 ASCII [a-z0-9-] 레이블과 점만, 253자 이하. 아니면 null.</summary>
    public string? DnsName { get; init; }
    /// <summary>`TailscaleIPs` 중 Tailscale 범위(§D5)의 유효한 주소. IPv4 먼저.</summary>
    public IReadOnlyList<IPAddress> Addresses { get; init; } = [];
    /// <summary>"windows"·"linux"·"macOS"·"iOS"·"android" 등(제어 문자 제거, 32자 이하). 모르면 "".</summary>
    public string Os { get; init; } = "";
    public bool IsOnline { get; init; }
    public bool IsExpired { get; init; }
    /// <summary>마지막 연결 시각(UTC). 0001-01-01이거나 없으면 null.</summary>
    public DateTimeOffset? LastSeen { get; init; }

    public bool IsWindows => string.Equals(Os, "windows", StringComparison.OrdinalIgnoreCase);
    public IPAddress? IPv4 { get; }      // Addresses의 첫 IPv4, 없으면 null
    /// <summary>로그에 써도 되는 모양: "device (windows, online)". 이름·주소 없음.</summary>
    public override string ToString();
}

public sealed record TailscaleStatus
{
    public TailscaleBackendState BackendState { get; init; }
    public TailscaleDevice? Self { get; init; }
    /// <summary>`Peer` 맵의 기기(공유받은 기기 `ShareeNode` 제외). 순서는 의미 없다(화면이 정렬한다).</summary>
    public IReadOnlyList<TailscaleDevice> Peers { get; init; } = [];
    /// <summary>`CurrentTailnet.MagicDNSEnabled`. 없으면 null(옛 버전).</summary>
    public bool? MagicDnsEnabled { get; init; }
    /// <summary>"Running, 3 devices (2 online)". 이름·주소·tailnet 없음.</summary>
    public override string ToString();
}

public static class TailscaleStatusParser
{
    /// <summary>입력 상한(문자). Infrastructure의 출력 상한과 같다.</summary>
    public const int MaxLength = 4 * 1024 * 1024;

    /// <summary>
    /// `tailscale status --json`을 읽는다. 순수 함수, 예외 없음. 최상위가 객체가 아니거나 JSON이 아니거나 MaxLength를 넘거나
    /// 깊이 64를 넘으면 false. 모르는 필드는 무시하고, 빠지거나 형식이 다른 필드는 기본값으로 둔다.
    /// 읽는 필드: BackendState, Self, Peer[*].{HostName, DNSName, OS, TailscaleIPs, Online, Expired, LastSeen, ShareeNode},
    /// CurrentTailnet.MagicDNSEnabled. **읽지 않는 필드**: AuthURL, User, PublicKey, ID, Addrs, CurAddr, Relay, CapMap,
    /// Capabilities, sshHostKeys, Health, CertDomains, ClientVersion, CurrentTailnet.Name, MagicDNSSuffix(D11).
    /// </summary>
    public static bool TryParse(string? json, [NotNullWhen(true)] out TailscaleStatus? status);
}

public static class TailscaleAddress
{
    /// <summary>100.64.0.0/10 또는 fd7a:115c:a1e0::/48.</summary>
    public static bool IsTailscaleIp(IPAddress address);

    /// <summary>
    /// 호스트(포트 없음)가 Tailscale 주소로 보이는가(D5): 위 IP(IPv6은 대괄호 허용), 또는 레이블이 하나 이상 앞에 있는
    /// `….ts.net`(ASCII, 대소문자 무시, 끝 점 허용). 빈 값·공백·유니코드 닮은꼴은 false.
    /// </summary>
    public static bool LooksLikeTailscale(string? host);

    /// <summary>호스트가 100.64.0.0/10 IPv4다 — CGNAT와 겹쳐 Tailscale 주소라고 확신할 수 없다(D5).</summary>
    public static bool IsSharedRangeIPv4(string? host);

    /// <summary>그 호스트의 피어: IP가 같거나(정규화 비교) DNS 이름이 같다(대소문자·끝 점 무시). 없으면 null.</summary>
    public static TailscaleDevice? FindPeer(TailscaleStatus status, string host);
}

public enum TailscaleHint
{
    None,
    NotInstalled,         // 이 PC에 Tailscale이 없다
    ServiceNotRunning,    // 서비스가 실행 중이 아니다
    Stopped,              // 꺼져 있다
    NeedsLogin,           // 로그인해야 한다
    NeedsApproval,        // NeedsMachineAuth: 관리자 승인 대기
    Starting,             // Starting·NoState: 아직 연결하는 중
    PeerNotFound,         // 이 tailnet에 그 주소의 기기가 없다
    PeerOffline,          // 상대가 오프라인
    PeerExpired,          // 상대의 키가 만료됐다
    PeerNameNotResolved,  // 실패 때만: 이름을 찾지 못했다(사유 260) — 상대 IP 제안
    PeerOnline,           // 실패 때만: 상대는 온라인 — 원격 데스크톱·방화벽·'들어오는 연결 허용' 확인
    NowRunning,           // 실패 때만(리뷰 반영 m2): 연결 중에는 이 PC가 원인이었는데 이제 켜져 있고 상대는 온라인 — [다시 연결]
}

public enum TailscaleDiagnosisPhase { Connecting, Failed }

/// <summary>진단 결과. Peer는 Peer* 힌트일 때만 있다(화면이 이름·IP·마지막 연결을 쓴다).</summary>
public sealed record TailscaleDiagnosis(TailscaleHint Hint, TailscaleDevice? Peer)
{
    public static TailscaleDiagnosis None { get; }

    /// <summary>
    /// 순수 함수. 호스트가 Tailscale 주소인지는 부르는 쪽(App)이 정한다(D5). 여기서는 기기를 찾고, 100.64.0.0/10 IPv4인지만 본다.
    /// NotInstalled → NotInstalled, ServiceNotRunning → ServiceNotRunning, Unavailable → None(읽지 못하면 말하지 않는다).
    /// Ready: Stopped·NeedsLogin·NeedsMachineAuth(→ NeedsApproval)·Starting/NoState(→ Starting)는 그대로, Unknown → None.
    /// Running: 기기 없음 → PeerNotFound, 만료 → PeerExpired, 오프라인 → PeerOffline,
    ///   온라인 → Failed이고 nameLookupFailed이고 호스트가 이름이면 PeerNameNotResolved, Failed면 PeerOnline, Connecting이면 None.
    ///   리뷰 반영(m2): 온라인 + Failed인데 connectingHint가 이 PC의 원인(NotInstalled·ServiceNotRunning·Stopped·NeedsLogin·
    ///   NeedsApproval·Starting)이면 PeerNameNotResolved·PeerOnline 대신 NowRunning(Peer 없음). connectingHint는 Connecting이면 무시한다.
    /// 호스트가 100.64.0.0/10 IPv4(`IsSharedRangeIPv4`)면 NotInstalled·PeerNotFound는 None이다(D5).
    /// </summary>
    public static TailscaleDiagnosis Diagnose(string host, TailscaleSnapshot snapshot, TailscaleDiagnosisPhase phase, bool nameLookupFailed = false,
        TailscaleHint connectingHint = TailscaleHint.None);   // connectingHint: 리뷰 반영 m2 — 이 시도의 연결 중 화면이 세운 안내
}
```

- 픽스처(지어낸 값만): 기기 `rv-test-a`·`rv-test-b`·`rv-test-phone`, tailnet `tailnet-test.ts.net`, 주소 `100.64.0.11` 등, 키 `nodekey:0000…`, `AuthURL`은 `https://login.tailscale.com/a/rv-test-0000`. 실행 중·로그아웃(AuthURL 있음)·꺼짐·모르는 상태·모르는 필드·형식이 다른 필드·공유받은 기기·만료·오프라인(LastSeen)·IPv6만·잘못된 IP 사례를 담는다. 스파이크(S0-3) 뒤 실제 키 목록과 대조한다.
- **1단계 구현 확정 (2026-12-21, rv-core-dev)** — 이름은 위 계약 그대로다. 계약에 없던 것을 아래처럼 정했다.
  - 모델
    - `TailscaleDevice`·`TailscaleStatus`는 값으로 비교한다(`Addresses`·`Peers`는 순서까지). 같은 출력을 두 번 읽으면 같다.
    - `TailscaleStatus.OnlinePeerCount`(온라인 피어 수)를 더했다. 로그 한 줄과 `ToString()`이 쓴다.
    - `TailscaleDevice.ToString()`의 OS 자리는 "windows"·"other OS"·"unknown OS" 셋뿐이다. 기기가 스스로 알린 OS 글자는 로그에 가지 않는다.
  - 파서(`TailscaleStatusParser`, `MaxDepth` = 64를 공개 상수로 더함)
    - `Name`: DNS 이름의 첫 레이블 → 정리한 `HostName`(제어·서식·줄/문단 구분 문자 제거, 앞뒤 공백 제거, 64자, 서로게이트 쌍을 자르지 않음) → 첫 주소. 셋 다 없는 기기는 뺀다.
    - `DnsName`: 레이블 둘 이상, 레이블은 1–63자 `[a-z0-9-]`(양 끝 `-` 불가)이고 소문자로 바꾼다. `.ts.net`을 요구하지 않는다(2a 스위치의 `rv-smoke.invalid`도 받는다).
    - 주소: IPv4는 표준 점 표기만 받는다(`100.64.1`·`0x64…`·`100.064…`·정수 거부). IPv6은 영역(`%`)·대괄호가 없어야 하고, IPv4 매핑 주소는 Tailscale 주소가 아니다. 중복은 빼고 기기당 8개까지 둔다.
    - `BackendState`: 알려진 이름만 받는다(대소문자 무시). 숫자·조합("Running,Stopped")·공백이 붙은 값은 Unknown이다. `LastSeen`은 ISO 8601이고 소수 7자리를 넘는 부분은 버린다. 범위를 넘는 시각은 null이다.
    - 처음의 BOM은 허용한다. 원시 짝 없는 서로게이트(잘못된 UTF-16)는 false다. 이스케이프된 짝 없는 서로게이트(`\uD800`)는 JSON이므로 true이고, 그 값만 '없음'으로 본다.
  - 주소(`TailscaleAddress`)
    - `LooksLikeTailscale`: 어디든 공백이 있으면 false다. 이름은 위 `DnsName` 규칙(253자 이하)을 지키고 `.ts.net`으로 끝나야 한다.
    - `IsSharedRangeIPv4`: 표준 점 표기 IPv4만이다(대괄호 없음).
    - `FindPeer`: 피어만 찾는다. 이 PC(`Self`)와 공유받은 기기는 찾지 않는다.
  - 진단: 호스트가 이 PC 자신의 주소·이름(`Self`)이면 None이다(PeerNotFound 아님). 정의되지 않은 `phase`는 `ArgumentOutOfRangeException`이다. Ready인데 `Status`가 없으면 None이다.
  - 테스트(Core.Tests, 괄호는 메서드 수): `TailscaleStatusParserTests`(26, 픽스처 `Tailscale/*.json` 5개 — running·signed-out·stopped·unknown-state·odd-fields), `TailscaleAddressTests`(7), `TailscaleDiagnosisTests`(14), `ComponentLinksTests.TailscaleRdpGuide_IsTheOfficialKb`, `ArchitectureTests`(금지 목록 + `System.Diagnostics.Process`). §3 표의 예정 이름은 모두 있다. 더한 것: `FieldsThatAreNeverRead_StayOutOfTheModel`, `NotJson_OrNotAnObject_IsFalse`, `Length_UpToTheLimit_IsRead_OneMoreIsFalse`, `Depth_UpToTheLimit_IsRead_DeeperIsFalse`, `Models_AreComparedByValue`, `ThisPcsOwnAddress_IsNotAMissingDevice`, `PeerIsSetOnlyForPeerHints` 외

### 5.2 Core — 추상화·구성 요소 (1a단계, `RemoteComponent.Tailscale`만 1b단계)

```csharp
namespace RemoteView.Core.Abstractions;

public enum RemoteComponent { Edge, Chrome, WebView2Runtime, ChromeRemoteDesktopHost, Tailscale }   // 1b단계에서 끝에 더한다(D3)

public enum TailscaleAvailability { NotInstalled, ServiceNotRunning, Unavailable, Ready }
public enum TailscaleFailure { None, CliMissing, StartFailed, TimedOut, TooLarge, ExitCode, Unreadable }

/// <summary>이 PC의 Tailscale 한 번 확인한 결과. 불변.</summary>
public sealed record TailscaleSnapshot(
    TailscaleAvailability Availability,
    string? Version,                // 설치된 실행 파일 버전, 모르면 null
    bool HasApp,                    // Tailscale 앱(GUI) 실행 파일이 있다 → [Tailscale 열기]
    TailscaleStatus? Status,        // Ready일 때만
    TailscaleFailure Failure = TailscaleFailure.None)   // Unavailable일 때 이유(로그·문구)
{
    public bool IsInstalled => Availability != TailscaleAvailability.NotInstalled;
}

/// <summary>
/// 이 PC의 Tailscale(Infrastructure `LocalTailscale`). 읽기 전용 확인과 앱 띄우기뿐이다. 상태를 바꾸는 명령은 없다(D2, ADR-0007).
/// </summary>
public interface ITailscale
{
    /// <summary>
    /// 설치(서비스 키·파일) → 서비스 상태(SCM) → `tailscale status --json` 한 번. 호출 스레드를 막지 않는다(스레드 풀에서 하고 await).
    /// 예외를 내지 않는다. 취소되면 실행 중인 프로세스 트리를 끝내고 OperationCanceledException.
    /// </summary>
    Task<TailscaleSnapshot> CheckAsync(CancellationToken cancellationToken = default);

    /// <summary>Tailscale 앱(GUI)을 인수 없이 띄운다(기다리지 않음). 없거나 실패하면 false(로그). 어느 스레드에서나.</summary>
    bool OpenApp();
}

public enum RemoteDesktopHostEdition { Supported, Home, Unknown }

/// <param name="WindowsName">표시용 "Windows 11 Pro"(빌드 22000 이상이면 ProductName의 "Windows 10"을 "Windows 11"로). 모르면 null.</param>
/// <param name="IsEnabled">원격 데스크톱을 받는가(`fDenyTSConnections` = 0, 정책 값이 있으면 정책). 모르면 null.</param>
/// <param name="Port">RDP-Tcp `PortNumber`. 모르면 null.</param>
public sealed record RemoteDesktopHostStatus(string? WindowsName, RemoteDesktopHostEdition Edition, bool? IsEnabled, int? Port);

/// <summary>이 PC가 RDP 접속을 받을 수 있는가(VP-04). 레지스트리만, 수 ms, 동기, 예외 없음.</summary>
public interface IRemoteDesktopHostProbe
{
    RemoteDesktopHostStatus Probe();
}
```

- `ComponentLinks.DownloadPage(RemoteComponent.Tailscale)` = `https://tailscale.com/download`. 새 상수 `ComponentLinks.TailscaleRdpGuide` = `https://tailscale.com/kb/1095/secure-rdp-windows`.
- 에디션 규칙(`EditionID`, 대소문자 무시)
  - `Core`로 시작하면 Home이다(`Core`·`CoreN`·`CoreSingleLanguage`·`CoreCountrySpecific`).
  - `Professional`·`Enterprise`·`Education`·`IoTEnterprise`·`Server`로 시작하면 Supported다.
  - 그 밖은 Unknown이다.
- **1단계 구현 확정 (2026-12-21, rv-core-dev)** — 이름은 위 계약 그대로다. 아래만 다르거나 더했다.
  - `RemoteDesktopHostEdition`의 순서를 `{ Unknown, Supported, Home }`으로 바꿨다. 이름은 같다. 기본값(0)이 Unknown이 되어, 초기화하지 않은 값이 'Pro 계열'로 보이지 않는다. 저장하는 곳이 없어 영향이 없다.
  - `ComponentLinks.TailscaleRdpGuide`는 `Uri` 정적 속성이다(`Uri`는 `const`가 될 수 없다).
  - 에디션·Windows 이름 규칙은 Infrastructure `RemoteDesktopHostProbe`(internal `Edition`·`WindowsName`)에 있다. 테스트도 Infra `RemoteDesktopHostProbeTests`다(§3 표와 같다).
  - `ITailscale.CheckAsync`는 취소되면 취소된 작업(`TaskCanceledException`, 곧 `OperationCanceledException`)을 돌려준다. 이미 취소된 토큰이면 아무것도 하지 않는다.
  - 테스트(Core.Tests): `ComponentLinksTests`의 다운로드 표에 Tailscale 행을 더하고, `Tailscale_DownloadPage_IsTheOfficialPage`(https 공식 페이지 `https://tailscale.com/download` 고정)를 더했다.

### 5.3 Infrastructure (1b단계)

| 구성 요소 | 규칙 |
| --- | --- |
| `TailscaleInstallation.Locate(IRegistryReader, IFileProbe)` (internal) | 서비스 키 `HKLM\SYSTEM\CurrentControlSet\Services\Tailscale`(64비트 보기)가 있으면 설치됨이다. 폴더는 `ImagePath`의 실행 파일(기존 `ExecutableFromCommandLine`)이 전체 경로이고 이름이 `tailscaled.exe`이면 그 폴더, 아니면 `%ProgramFiles%\Tailscale`이다. 그 폴더의 `tailscale.exe`(CLI)·`tailscale-ipn.exe`(앱)는 있을 때만 쓴다. 버전은 `tailscaled.exe`의 파일 버전이다(없으면 `tailscale.exe`). 이름은 S0-3에서 확정한다. 리뷰 반영(n3): `ImagePath`는 저장된 그대로 읽고(REG_EXPAND_SZ를 이 프로세스의 환경 변수로 펼치지 않는다) `%`가 있으면 버린다 → `%ProgramFiles%\Tailscale`. (n4) [Tailscale 열기]의 찾기는 파일 버전을 읽지 않는다 |
| `ComponentProbe.Probe(Tailscale)` | 위 `Locate`의 설치 여부·버전 |
| `IServiceStatusReader` → `WindowsServiceStatus` (internal) | `OpenSCManagerW`(SC_MANAGER_CONNECT) → `OpenServiceW`(SERVICE_QUERY_STATUS) → `QueryServiceStatus`. RUNNING·START_PENDING·CONTINUE_PENDING은 Running, STOPPED·STOP_PENDING·PAUSED·PAUSE_PENDING은 NotRunning이다. 열지 못하면(없음·권한) Unknown. 핸들은 늘 닫는다 |
| `IProcessRunner` → `WindowsProcessRunner` (internal) | `ProcessStartInfo(전체 경로)` + `ArgumentList`, `UseShellExecute=false`, `CreateNoWindow=true`, 표준 출력·오류 리디렉션(UTF-8), 작업 폴더 = 실행 파일 폴더. 표준 출력은 상한까지만 모은다(넘으면 트리 종료 → TooLarge). 표준 오류는 읽어 버린다(교착 방지, 내용은 로그에 남기지 않는다). 제한 시간이 지나거나 취소되면 `Kill(entireProcessTree: true)`. 시작 실패(`Win32Exception` 등)는 StartFailed이고 예외를 내지 않는다 |
| `LocalTailscale : ITailscale` (public) | `CheckAsync`: `Task.Run` 안에서 Locate → 없으면 NotInstalled(실행 없음) → 서비스 NotRunning이면 ServiceNotRunning(실행 없음) → CLI 없음은 Unavailable(CliMissing) → 실행(`CliArguments`, `Timeout`, `TailscaleStatusParser.MaxLength`) → 종료 코드 0이 아니면 ExitCode → `TryParse` 실패면 Unreadable → Ready. 끝에 로그 한 줄(§5.6). `OpenApp`: 앱 실행 파일이 있으면 인수 없이 시작한다(`UseShellExecute=false`, 작업 폴더 = 그 폴더). 기다리지 않는다 |
| `RemoteDesktopHostProbe : IRemoteDesktopHostProbe` (public) | `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion`의 `EditionID`·`ProductName`·`CurrentBuildNumber`. 켜짐은 `HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services\fDenyTSConnections`(있으면), 없으면 `HKLM\SYSTEM\CurrentControlSet\Control\Terminal Server\fDenyTSConnections`이고, 0이면 켜짐이다. 포트는 `…\Terminal Server\WinStations\RDP-Tcp\PortNumber`(1–65535만). 기존 `IRegistryReader`에 `int? GetInt32(hive, subKey, valueName)`(DWORD)를 더한다 |

```csharp
// LocalTailscale 상수 (테스트가 고정한다)
internal static readonly IReadOnlyList<string> CliArguments = ["status", "--json"];   // 이것 말고는 없다
internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
internal const string ServiceName = "Tailscale";
internal const string DaemonExecutable = "tailscaled.exe", CliExecutable = "tailscale.exe", AppExecutable = "tailscale-ipn.exe";

public LocalTailscale(ILogger<LocalTailscale>? logger = null);                                       // 이 PC
internal LocalTailscale(IRegistryReader registry, IFileProbe files, IServiceStatusReader services,
                        IProcessRunner runner, Func<ProcessStartInfo, bool> startApp, ILogger? logger);   // 테스트
```

- **1단계 구현 확정 (2026-12-21, rv-core-dev)** — 위 이름과 상수는 그대로다. 계약에 없던 것을 아래처럼 정했다.
  - `TailscaleInstallation`(internal record): `Folder`·`Version`·`CliPath`·`AppPath`·`HasApp`, 상수 `ServiceKey`.
    - `ImagePath`의 폴더는 드라이브 경로(`X:\…`)일 때만 쓴다. 상대 경로·공유(`\\server\…`)·장치 경로(`\\?\…`)는 `%ProgramFiles%\Tailscale`로 간다. `%ProgramFiles%`도 드라이브 경로여야 하고, 둘 다 없으면 설치됨이지만 CLI 없음(Unavailable/CliMissing)이다.
    - 버전은 `tailscaled.exe`의 파일 버전이고, 그 파일이 없거나 버전이 없으면 `tailscale.exe`의 것이다.
    - 서비스 키 없이 파일만 있으면(남은 폴더) 설치되지 않은 것이다.
  - `IServiceStatusReader.GetState(string serviceName) → ServiceRunState { Unknown, Running, NotRunning }`. `QueryServiceStatus`의 SERVICE_STATUS는 구조체 없이 DWORD 7개로 읽는다(`dwCurrentState`가 두 번째).
  - `IProcessRunner.RunAsync(fileName, arguments, timeout, maxOutputLength, cancellationToken) → ProcessRunResult(Status, ExitCode, Output, OutputLength, ErrorCode)`. `ProcessRunStatus`는 `Exited`·`StartFailed`·`TimedOut`·`TooLarge`다. `ProcessRunResult.ToString()`에는 출력이 없다.
  - `WindowsProcessRunner`
    - 전체 경로가 아니면 `ArgumentException`이다(`PATH` 검색이 일어날 여지를 막는다).
    - 표준 입력도 리디렉션하고 시작하자마자 닫는다. 창 스타일은 Hidden, `ErrorDialog`는 false다.
    - 익명 파이프는 동기 핸들이라 읽기를 취소할 수 없다. 그래서 제한 시간·취소는 토큰 콜백에서 프로세스 트리를 끝내고, 파이프가 닫혀 읽기가 끝난다.
    - 트리를 끝낸 뒤에는 파이프가 닫히기를 최대 2초(`DefaultKillGrace`) 기다린다. 그래도 남은 읽기는 버리고 결과를 돌려준다(트리 밖 프로세스가 파이프를 쥐어도 멈추지 않는다).
    - 시작 실패는 `Win32Exception.NativeErrorCode`(예: 2)를 `ErrorCode`로 남긴다. 메시지는 남기지 않는다.
  - `LocalTailscale`의 로그는 확인마다 정확히 한 줄이다.
    - Information: 설치 안 됨·서비스 멈춤은 "Tailscale checked: {Availability}, {ElapsedMs} ms"다. Ready는 §5.6 줄("Tailscale checked: Ready, backend …, n devices (m online), MagicDNS on|off|unknown, … ms")이다.
    - Warning: "Tailscale status could not be read: {Failure} (exit code {ExitCode}, error {ErrorCode}, {Chars} chars), {ElapsedMs} ms"
    - `OpenApp`은 "Tailscale app opened"를 남긴다. 실패는 Warning으로 이유("not installed"·"the app is missing"·"no process was started")나 예외 형식 이름과 오류 코드만 남긴다. 경로·출력·표준 오류·기기 정보는 어디에도 없다.
  - 구성 요소 감지(`ComponentProbe.Probe(Tailscale)`)는 `TailscaleInstallation.Locate`만 쓴다(레지스트리·파일, SCM·프로세스 없음).
    - 구성 요소 모달(Google 원격)의 `Detect()`는 열거 값 전체를 감지하므로 Tailscale 키도 읽는다. 행은 없다(D3).
  - 테스트(Infrastructure.Tests, 괄호는 메서드 수)
    - `LocalTailscaleTests`(19), `WindowsProcessRunnerTests`(12, cmd.exe만 — 트리 종료·출력 상한·표준 오류 비우기·취소·시작 실패), `WindowsServiceStatusTests`(3, 실제 SCM은 `RpcSs`와 없는 이름을 읽기만), `RemoteDesktopHostProbeTests`(11)
    - `ComponentProbeTests`: `Tailscale_InstalledFromItsService_VersionOfItsExecutable`·`Tailscale_ServiceKeyWithoutFiles_IsInstalledWithoutVersion`·`Tailscale_NoService_IsNotInstalled`
    - 레지스트리·파일 가짜는 공유 파일 `ComponentFakes.cs`(`FakeRegistry`에 DWORD, `FakeFiles`에 존재 확인 기록)로 옮겼다.
  - 예외 허용 한 줄: App.Tests `TestSupport.cs`의 `FakeComponentProbe` 사전에 `Tailscale`(없음)을 더했다. App 코드는 그대로다.

### 5.4 App — 서비스 (2a·2c단계)

#### 5.4.1 상태 창구 (2a)

```csharp
namespace RemoteView.App.Services;

/// <summary>
/// 앱 하나의 Tailscale 창구(싱글턴, D4). UI 스레드에서만 부른다. 같은 때 들어온 요청은 실행 하나를 같이 기다린다.
/// 한 요청의 취소는 그 요청의 기다림만 멈추고 공유 실행은 멈추지 않는다(실행은 5초 제한이 있다).
/// </summary>
public interface ITailscaleStatus
{
    /// <summary>maxAge 안의 결과가 있으면 그것, 진행 중인 확인이 있으면 그것, 아니면 새로 확인한다.</summary>
    Task<TailscaleSnapshot> GetAsync(TimeSpan maxAge, CancellationToken cancellationToken = default);

    /// <summary>[Tailscale 열기]: 마지막 결과를 버리고 `ITailscale.OpenApp()`.</summary>
    bool OpenApp();
}
// 구현 TailscaleStatusCache(ITailscale, TimeProvider). 로그를 남기지 않는다(LocalTailscale이 남긴다).
// 리뷰 반영(n1): 결과의 나이는 단조 시계(TimeProvider.GetTimestamp/GetElapsedTime)로 잰다. 벽시계가 앞뒤로 바뀌어도 나이가 틀리지 않는다.
```

- `ISystemLauncher.OpenSettingsPage(WindowsSettingsPage page)`: `enum WindowsSettingsPage { RemoteDesktop, PowerAndSleep }` → 고정 `ms-settings:remotedesktop`·`ms-settings:powersleep`만 셸로 연다. 로그는 페이지 이름만 남긴다.
- DI
  - `ITailscale` → `LocalTailscale`(싱글턴, Debug 스위치면 `TestTailscale`)
  - `ITailscaleStatus` → `TailscaleStatusCache`(싱글턴)
  - `IRemoteDesktopHostProbe` → `RemoteDesktopHostProbe`(싱글턴, 스위치면 `TestRemoteDesktopHostProbe`)
  - `TailscaleDevicesViewModel`(일시, 2b)
  - (2c) `SessionWorkspace`는 `ITailscaleStatus`를 생성자로 받는다. UI 컨텍스트를 받는 internal 생성자도 같은 순서다. App.Tests의 작업 공간 도우미는 기본으로 '설치 안 됨' 가짜를 넣어 기존 테스트가 바뀌지 않게 한다.

#### 5.4.2 세션 안내 (2c)

```csharp
namespace RemoteView.App.Sessions;

/// <summary>상태 화면의 Tailscale 안내(VP-03). CanOpenApp = 그때의 스냅샷 HasApp.</summary>
public sealed record TailscaleSessionHint(TailscaleDiagnosis Diagnosis, bool CanOpenApp);

/// <summary>
/// 작업 공간이 세션마다 붙이고 뗀다(Add·Recreate·Remove). RDP 세션이고 호스트가 Tailscale 주소일 때만 따른다(D5 —
/// Debug 스위치가 켜져 있으면 `.invalid`로 끝나는 호스트도). UI 스레드.
/// </summary>
internal sealed class TailscaleSessionHints
{
    public static readonly TimeSpan ConnectingMaxAge = TimeSpan.FromSeconds(2);
    public TailscaleSessionHints(ITailscaleStatus status, ILogger<TailscaleSessionHints> logger, Func<string, bool> isTailscaleHost);
    // 리뷰 반영(m1): 끝에 SynchronizationContext? uiContext(작업 공간의 UiThreadContext)를 더 받는다. 진단을 그 컨텍스트의 다음 차례로 민다.
    public void Attach(SessionViewModel session);
    public void Detach(SessionViewModel session);
}
```

- 규칙(`SessionViewModel.SessionChanged`의 상태 전이)
  - 모든 진단은 상태 변경 알림 안에서 하지 않는다. 세대를 그 자리에서 잡고, 진단 전체(확인 요청 포함)를 UI 스레드 컨텍스트에 Post해 지금 호출이 끝난 뒤에 시작한다(리뷰 반영 m1). 그 차례가 오기 전에 세션이 다른 상태로 갔으면 확인을 요청하지도 않는다. UI 컨텍스트가 없으면(일부 테스트) 바로 시작한다.
  - → Connecting: 세대를 올리고 안내와 기억한 연결 중 원인을 지운다. 다음 차례에 `GetAsync(ConnectingMaxAge)`를 기다린 뒤, 세대가 같고 아직 Connecting이면 `Diagnose(…, Connecting)`를 세우고 그 안내 종류를 이 시도의 연결 중 원인으로 기억한다. RDP 세션은 Connecting을 알린 뒤 `Connect()`를 부르므로, 2초 안의 결과(캐시)도 `Connect()` 뒤에 세운다 — 기다리지 않는다.
  - → Error: 끊김 종류가 Network·Unknown(또는 없음)이면 세대를 올리고 다음 차례에 `GetAsync(TimeSpan.Zero)`를 기다린다. 세대가 같고 아직 Error면 `Diagnose(…, Failed, nameLookupFailed: LastDisconnect.Reason == 260, connectingHint: 기억한 연결 중 원인)`(리뷰 반영 m2). 그 밖의 종류는 지운다.
  - → LoggingOn·Connected·Reconnecting·Disconnected·Disconnecting: 세대를 올리고 안내와 기억한 연결 중 원인을 지운다(그 시도는 연결 단계를 지났다).
  - Detach·닫는 중: 세대를 올린다(늦게 온 결과는 버린다).
- `SessionViewModel`(2c)
  - `TailscaleHint`(`internal set` — 바뀌면 상태 화면 속성을 모두 다시 알린다)
  - `TailscaleHintText`, `ShowsTailscaleHint`
  - `ShowsOpenTailscale`, `IsOpenTailscalePrimary`
  - ~~`ShowsRemoteAccessGuideFirst`(주 버튼, NotInstalled)~~ → 사용자 결정 반영(2026-12-21): `ShowsDownloadTailscale`·`IsDownloadTailscalePrimary`(NotInstalled — [Tailscale 받기], 오류 화면에서 주 버튼). `ShowsRemoteAccessGuide`(늘 보조, NotInstalled·PeerNotFound·PeerOffline·PeerExpired·PeerOnline의 오류 화면)
  - `OpenTailscaleCommand`, `DownloadTailscaleCommand`, `ShowRemoteAccessGuideCommand`
  - `IsReconnectPrimary` = 지금 규칙 && !`IsOpenTailscalePrimary` && !`IsDownloadTailscalePrimary`
- `ISessionActions`에 더한다
  - `Task OpenTailscaleAsync(SessionViewModel session)`: 못 띄우면 그 세션의 창 위에 오류 모달
  - `Task DownloadTailscaleAsync(SessionViewModel session)`: 공식 다운로드 페이지를 기본 브라우저로. 못 열면 그 세션의 창 위에 주소와 [주소 복사](`MessageViewModel.ErrorWithCopy`) — 사용자 결정 반영(2026-12-21)
  - `Task ShowRemoteAccessGuideAsync(SessionViewModel session)`: 설정 모달을 '외부 접속' 섹션으로, 그 세션의 창 위에

### 5.5 App — 화면 (문구·배치는 DESIGN-SYSTEM §2.7·§3.2)

1. **설정 '외부 접속'** (2a, `SettingsSection.RemoteAccess`)
   - `RemoteAccessSettingsViewModel(ITailscaleStatus, IComponentProbe, IRemoteDesktopHostProbe, ISystemLauncher, IDialogService, IClipboardText, Action<string, bool> report)`
   - 설정 VM이 만든다. `OnSelectedSectionChanged`에서 처음 열릴 때 `EnsureLoadedAsync()`를 부른다.
     - 첫 그림: 설치 여부(`IComponentProbe`, 동기)와 이 PC 행(`IRemoteDesktopHostProbe`, 동기)이다.
     - Tailscale 상태는 "확인하는 중…" 뒤에 채운다.
   - 명령: `RecheckCommand`, `OpenTailscaleCommand`, `OpenDownloadCommand`, `OpenRdpGuideCommand`, `OpenWindowsSettingsCommand(WindowsSettingsPage)`.
   - 링크를 열지 못하면 기존 `MessageViewModel.ErrorWithCopy`를 쓴다.
2. **'Tailscale 기기' 모달** (2b, S)
   - `TailscaleDevicesViewModel : ModalViewModel`(`Modal.TailscaleDevices`). Primary = [선택](기기를 골라야 켜짐), Secondary = [취소].
   - 열면 바로 `GetAsync(TimeSpan.Zero)`.
   - 결과: `ChosenAddress`(FQDN 또는 IP 문자열), `ChosenName`(기기 이름). 여는 쪽이 `ShowModalAsync<TailscaleDevicesViewModel>(vm => picker = vm)`가 true일 때 읽는다.
   - 순서는 순수 함수 `internal static IReadOnlyList<TailscaleDevice> Order(IEnumerable<TailscaleDevice>)`(D7)다.
   - `enum TailscaleAddressKind { Name, Ip }`
   - 사용자 결정 반영(2026-12-21): Tailscale 없음 화면은 [다운로드 페이지](못 열면 주소와 [주소 복사])와 [외부 접속 준비](설정 모달을 '외부 접속'으로, 이 모달 위에)다.
3. **편집기·빠른 연결** (2b)
   - ~~`ConnectionEditorViewModel.ShowsTailscalePicker`(RDP이고 `IComponentProbe.Probe(Tailscale).IsInstalled` — 화면을 열 때 한 번)와 `PickTailscaleDeviceCommand`~~ → 리뷰 반영(2026-12-21, m4): `ShowsTailscalePicker` = RDP(Google 원격이 아님)뿐이다. 설치 여부를 감지하지 않는다.
   - ~~`QuickConnectViewModel.ShowsTailscalePicker`와 `PickTailscaleDeviceCommand`~~ → 리뷰 반영(m4): `PickTailscaleDeviceCommand`만 있고 링크는 늘 보인다(`ShowsTailscalePicker`와 생성자의 `IComponentProbe`를 없앴다).
   - Tailscale이 없으면 그 링크가 연 기기 모달이 설치 안내([다운로드 페이지]·[외부 접속 준비])를 보인다. 사용자 요구 "다운로드 링크도 같이 안내"의 두 번째 자리(기기 모달)가 실제로 닿게 하려는 것이다. 전에는 설치됐을 때만 링크가 보여 그 화면에 닿을 길이 거의 없었다.
   - 둘 다 레이블 줄 오른쪽(`FormField.Accessory`)이라 높이가 늘지 않는다.
4. **상태 화면** (2c): `SessionView.xaml` 안내 상자(`SessionStatus.TailscaleHint`)와 버튼 셋(`SessionStatus.OpenTailscale`, `SessionStatus.DownloadTailscale`(사용자 결정 반영 2026-12-21), `SessionStatus.RemoteAccessGuide` — 늘 보조라 한 자리). 버튼 순서와 첫 포커스는 DESIGN-SYSTEM §2.7이다.

#### 5.5A 2단계 구현 확정 (2026-12-21, rv-ui-dev)

§5.4·§5.5의 이름은 그대로다. 계약과 다르거나 계약에 없던 것을 아래처럼 정했다.

- **상태 창구**(`Services/ITailscaleStatus.cs`의 `ITailscaleStatus`·`TailscaleStatusCache(ITailscale, TimeProvider)`)
  - 공유 확인은 늘 `CancellationToken.None`으로 돈다. 요청의 토큰은 그 요청의 기다림(`WaitAsync`)만 멈춘다. 이미 취소된 토큰이면 아무것도 시작하지 않는다.
  - `OpenApp()`은 세대를 올린다. 그때 돌고 있던 확인의 결과는 기다리던 요청에만 가고 캐시되지 않는다. 새 요청은 새 확인을 시작한다.
  - 바로 끝난 확인(완료된 작업)도 결과를 남기고 '실행 중'으로 남지 않는다.
- **DI**(`AppServices`): `ITailscale` → `LocalTailscale`(스위치면 `TestTailscale`), `ITailscaleStatus` → `TailscaleStatusCache`, `IRemoteDesktopHostProbe` → `RemoteDesktopHostProbe`(스위치면 `TestRemoteDesktopHostProbe`), `TailscaleDevicesViewModel`(일시). 컨테이너를 만들 때 아무것도 확인하지 않는다.
- **스위치**(§5.7): 형식은 `TestTailscaleSetting(Mode, StatusFile)`·`TestRdpHostMode`다. 파일 경로는 완전한 경로(`Path.IsPathFullyQualified`)일 때만 파일로 본다. `TestTailscale`의 확인은 스레드 풀에서 하고 로그 한 줄 "Tailscale checked (test switch {Mode}): {Availability}, {Status}"를 남긴다(이름·주소 없음).
  - **`.invalid` 별칭은 `missing`이 아닐 때만 켠다**(`TestSwitches.TailscaleAliasesInvalidHosts`). `AppSession.Launch`의 기본이 `missing`이므로, 그래야 다른 UI 테스트의 `rv-smoke.invalid` 오류 화면에 'Tailscale 없음' 안내가 붙지 않는다(계획의 "기존 스냅샷이 바뀌지 않고"를 지키는 유일한 방법). 그래서 Tailscale 없음의 상태 화면은 UI 테스트가 아니라 단위 테스트가 확인한다.
- **구성 요소 모달**: `ComponentsViewModel.Shown`(WebView2·Edge·Chrome·CRD 호스트)만 감지한다. Tailscale 키는 읽지 않는다.
- **설정 '외부 접속'**(`RemoteAccessSettingsViewModel(ITailscaleStatus, IComponentProbe, IRemoteDesktopHostProbe, ISystemLauncher, IDialogService, IClipboardText)`)
  - `report`(푸터 완료 상태)는 없앴다. 이 섹션에는 푸터에 남길 일이 없다(DESIGN-SYSTEM §3.2).
  - 첫 그림은 섹션을 처음 열 때다(설정 모달을 열 때가 아니다). 원격 데스크톱 행과 설치 여부를 바로 그리고, 설치돼 있으면 "확인하는 중…"(링)을 보인 뒤 확인 결과로 바꾼다. [다시 확인]은 두 행을 다시 읽고 새로 확인한다(그동안 흐림). 설정을 닫은 뒤 온 결과는 보이지 않는다.
  - `RemoteAccessRowState { Ok, Attention, Missing, Optional }`(✔ ⚠ ✖ ○), `RemoteAccessStep(Number, Text, LinkText, LinkCommand, LinkParameter, LinkAutomationId)`, `SecurityTips`(문자열 넷).
  - 표에 없던 경우: Ready인데 `BackendState`가 Unknown이면 ⚠ "알 수 없는 상태 · Tailscale 앱에서 상태를 확인하세요.", 이 PC에 MagicDNS 이름이 없으면 "연결됨 · 이 PC의 Tailscale 주소: {IP}", 둘 다 없으면 "연결됨". 원격 데스크톱이 켜졌는데 포트를 모르면 포트 없는 문구다.
  - Windows 설정을 열지 못하면 주소 복사가 아니라 가는 길("설정 → 시스템 → 원격 데스크톱" 등)을 보이는 오류 모달이다(웹 주소가 아니다).
- **'Tailscale 기기'**(`TailscaleDevicesViewModel(ITailscaleStatus, ISystemLauncher, IDialogService, IClipboardText, TimeProvider)`)
  - `TailscaleDevicesProblem { None, NotInstalled, ServiceNotRunning, Stopped, NeedsLogin, NeedsApproval, Starting, Unreadable, UnknownState, NoDevices }`(UnknownState를 더했다: [Tailscale 열기]·[다시 확인]).
  - `Order`는 MagicDNS 이름도 주소도 없는 기기를 뺀다(넣을 값이 없다). 같은 이름은 대소문자를 가린 순서로 한 번 더 정렬한다.
  - `Choose(device, kind)`는 그 기기에 없는 쪽이면 다른 쪽을 준다(이름 없음 → IP, IP 없음 → 이름). 라디오는 그 기기가 못 쓰는 쪽이 흐리고, 고른 종류는 모달 안에서만 기억한다.
  - 행의 마지막 연결은 `TailscaleText.LastSeen`("오늘 23:10"·"어제 23:10"·"12월 18일 23:10"·다른 해 "2025-12-18", 지역 시간)이다. 상태 화면의 '{시각}'도 같은 함수다.
  - [외부 접속 준비]는 `ShowModalAsync<SettingsViewModel>(… RemoteAccess)`로 이 모달 위에 연다(모달 셋).
- **편집기·빠른 연결**: ~~설치 여부는 화면이 처음 물을 때 한 번 감지한다(지연 계산).~~(리뷰 반영 m4 — 감지하지 않고 늘 보인다, §5.8) 고른 뒤 `TailscaleDevicePicked` 이벤트로 뷰가 포커스를 호스트·주소 칸 끝으로 옮긴다(모달이 닫힌 뒤). `QuickConnectViewModel` 생성자에 ~~`IComponentProbe`·~~`IDialogService`를 더했다.
- **세션 안내**
  - `TailscaleSessionHints(ITailscaleStatus, ILogger, Func<string, bool>)`(리뷰 반영 m1: + `SynchronizationContext?` — 작업 공간의 UI 컨텍스트): 로거는 작업 공간의 것(`ILogger`)을 받는다. 판별은 정적 `IsTailscaleHost(host, invalidHostsToo)`다. 오류(Network·Unknown·없음)로 갈 때는 연결 중 안내를 지우지 않고 새 결과가 바꾼다(깜박임 없음). 예외는 형식 이름만 Warning으로 남긴다.
  - `SessionWorkspace` 생성자: `(…, IKeyboardFocusState focus, ITailscaleStatus tailscale, ISystemLauncher launcher, IClipboardText clipboard, TimeProvider time, ILogger logger, UiThreadContext ui)` — internal 생성자도 같은 순서. `Add`에서 붙이고 `Remove`에서 뗀다.
  - `SessionViewModel`: `TailscaleHint`(internal set), `TailscaleHintText`, `ShowsTailscaleHint`, `ShowsOpenTailscale`·`IsOpenTailscalePrimary`, `ShowsDownloadTailscale`·`IsDownloadTailscalePrimary`, `ShowsRemoteAccessGuide`, `ShowsStatusButtons`(버튼 줄: 끝난 화면·자리표시 또는 연결 중), 명령 셋. `ShowsEdit`는 Tailscale 없음 오류에서 거짓이다(버튼 넷).
  - 상태 화면 XAML: [취소]가 같은 버튼 줄의 끝으로 들어갔다([닫기]는 `ShowsStatusActions`일 때만). 안내가 없으면 연결 중 화면은 전처럼 [취소] 하나다. `FocusContent` 순서: [앱 안에서 다시 열기] [창으로 이동] [구성 요소 확인] [Tailscale 열기] [Tailscale 받기] [다시 연결] [외부 접속 준비] [취소]. 앱이 포커스를 돌려줄 때(모달을 닫을 때·탭을 바꿀 때) 이 순서를 쓰고, 안내가 나중에 와도 포커스를 옮기지는 않는다(지금의 상태 화면 규칙 그대로). 그래서 UI 테스트는 모달을 열었다 닫은 뒤 첫 포커스를 본다.
- **테스트**(App.Tests, 1053 → 1198): `TailscaleStatusCacheTests`(7), `RemoteAccessSettingsViewModelTests`(13), `TailscaleDevicesViewModelTests`(11)·`TailscaleTextTests`(2), `ConnectionEditorTailscaleTests`(3)·`QuickConnectTailscaleTests`(3), `TailscaleSessionHintsTests`(11), `SessionViewModelTailscaleTests`(9), `SessionWorkspaceTailscaleTests`(4), `TestTailscaleTests`(6, Debug), 기존 갱신 `SettingsViewModelTests.Sections_IncludeRemoteAccess_BetweenGoogleRemoteAndShortcuts`, `SystemLauncherTests.OpenSettingsPage_*`(2), `TestSwitchTests.TailscaleSwitches_*`, `AppServicesCompositionTests`, `ComponentsViewModelTests.Detect_ReadsOnlyTheComponentsItShows`, `SessionStatusButtonTests`(새 순서 + `TailscaleButtons_FollowTheViewModel_AndTheHintSitsAboveTheErrorCode`), 설정 섹션 순서 두 개. UiTests(컴파일만): `RemoteAccessTests`(3)·`TailscaleDevicesTests`(3)·`TailscaleHintTests`(2), `TailscaleFixture`, `AppSession.Launch` 기본 스위치 둘.

### 5.6 로그·비밀 정보 정책

| 남긴다 | 남기지 않는다 |
| --- | --- |
| `LocalTailscale` 한 줄(Information): "Tailscale checked: {Availability}, backend {BackendState}, {Peers} devices ({Online} online), MagicDNS {Enabled}, {ElapsedMs} ms" | `status --json` 출력(일부도), 표준 오류 내용 |
| 실패(Warning): "Tailscale status could not be read: {Failure} (exit code {Code}, {Chars} chars)" | 기기 이름·HostName·DNS 이름·IP·tailnet 이름·MagicDNS 접미사·계정·`AuthURL` |
| 앱 실행(Information): "Tailscale app opened" / 실패(Warning): 예외 형식 이름과 오류 코드만 | 실행 파일 전체 경로(파일 이름만) |
| 세션 안내(Information): "Session {SessionId}: Tailscale hint {Hint}" | 그 세션의 호스트(Tailscale 쪽 로그에서. RDP 계층의 기존 "connecting to {Host}" 줄은 그대로다) |
| 설정 링크: 페이지 이름(`RemoteDesktop`) | 클립보드 내용 |

- 화면에는 기기 이름·IP·이 PC의 Tailscale 이름이 보인다. 로컬 표시이므로 괜찮다. 툴팁·접근성 이름도 같다.
- 기기 목록은 메모리에만 있고 저장하지 않는다. 사용자가 저장한 연결의 호스트(그 기기의 이름·IP)는 지금처럼 `connections.json`에 남는다.
- 예외 메시지(예: `JsonException`)는 로그에 넣지 않고 형식 이름만 남긴다. 메시지에 입력 일부가 들어갈 수 있다.

### 5.7 테스트 스위치 (Debug 전용, 켜지면 시작 로그 Warning — 기존 규칙과 같다)

- `REMOTEVIEW_TEST_TAILSCALE=missing|service-stopped|stopped|needs-login|needs-approval|unreadable|<JSON 파일 경로>`
  - `ITailscale`이 `Services/TestTailscale`이 된다. 프로세스를 띄우지 않는다.
  - `<경로>`: 설치됨·서비스 실행 중이고, 파일 내용이 실제 `TailscaleStatusParser`를 거친다(`BackendState`도 파일에서 온다). 그 밖의 값과 없는 파일은 `unreadable`이다.
  - `OpenApp()`은 로그 "Test Tailscale: the app would open" 한 줄을 남기고 true다(`missing`이면 false).
  - `TestComponentProbe`의 Tailscale 감지도 따른다(`missing`이면 없음, 그 밖에는 설치됨, 버전 `1.0.0.0`).
  - 켜져 있으면 `TailscaleSessionHints`가 `.invalid`로 끝나는 호스트도 Tailscale 주소로 본다. 그래서 UI 테스트가 `rv-smoke.invalid`로 안내 화면을 만든다(실제 `ts.net` 이름 조회 없음). 픽스처의 기기 하나는 DNS 이름이 `rv-smoke.invalid`다.
    - **2단계 구현 확정**: 별칭은 `missing`이 아닐 때만이다(§5.5A). 기본값 `missing`인 다른 UI 테스트의 오류 화면은 그대로다.
- `REMOTEVIEW_TEST_RDP_HOST=on|off|home|unknown`: `IRemoteDesktopHostProbe`가 고정값이 된다("Windows 11 Pro"·켬/끔·3389, "Windows 11 Home", 모름).
- `AppSession.Launch`(UiTests)는 모든 UI 테스트에 `REMOTEVIEW_TEST_TAILSCALE=missing`과 `REMOTEVIEW_TEST_RDP_HOST=on`을 기본으로 넣는다(테스트가 덮어쓴다). 그래서 이 PC에 Tailscale이 설치돼 있어도 기존 스냅샷이 바뀌지 않고 실제 CLI가 돌지 않는다.
  - 리뷰 반영(m4) 뒤로는 RDP 편집기와 빠른 연결 스냅샷에 [Tailscale 기기] 링크가 늘 보인다(레이블 줄이라 높이는 그대로).

### 5.8 리뷰 반영 (2026-12-21, rv-ui-dev — M8 리뷰: Blocker 0·Major 0·Minor 4·Nit 10)

위 절들의 해당 줄도 고쳤다(취소선·'리뷰 반영' 표시). 바뀐 문구 원문은 DESIGN-SYSTEM §2.7·§3.2다.

- **m1 — 진단이 `Connect()`보다 먼저 돌던 것**: `TailscaleSessionHints`가 진단 전체를 작업 공간의 UI 컨텍스트(`UiThreadContext`)에 Post한다. 세대는 상태 변경 때 잡고, 그 차례가 왔을 때 이미 지난 세대면 확인을 요청하지 않는다. 그래서 2초 안의 결과를 다시 쓰는 연결 시작도 `Connect()` 뒤에 안내를 세운다(D8, §5.4.2). 컨텍스트가 없으면(UI 스레드 없이 만든 일부 테스트) 전처럼 바로 한다.
- **m2 — 실패 화면의 새 확인이 연결 시작 때의 원인을 덮던 것**: 세션마다 연결 중에 세운 안내를 기억한다(새 Connecting·LoggingOn·Connected 등에서 잊는다). 실패 진단에 그것을 넘기고, Core `Diagnose`가 '이 PC의 원인'(없음·서비스·꺼짐·로그인·승인·연결 중)이었고 지금 Running·상대 온라인이면 `NowRunning`을 낸다(PeerOnline·PeerNameNotResolved 대신). 주 버튼은 [다시 연결]이다. 상대가 없음·오프라인·만료면 그 안내가 이긴다(지금도 사실인 원인).
- **m3 — 상태 창구의 실패**: 설정 '외부 접속'과 'Tailscale 기기'는 `OperationCanceledException`이 아닌 예외를 '상태를 읽지 못함'으로 보인다. 설정은 레지스트리가 설치돼 있지 않다고 하면 '없음'을 그대로 둔다(그 판단에 확인은 필요 없다). [Tailscale 열기]는 앱이 있는지 모르므로 내지 않는다. 확인 중 링이 멈추지 않거나 [다시 확인]이 전역 오류로 가던 일은 없다.
- **m4 — [Tailscale 기기]는 늘 보인다**(사용자 요구 "다운로드 링크도 같이 안내", 결정 (a)): RDP 편집기·빠른 연결의 링크는 Tailscale 설치 여부와 관계없이 있다. 없으면 기기 모달이 설치 안내를 보인다. 편집기·빠른 연결은 Tailscale 감지를 하지 않는다(`QuickConnectViewModel`의 `ShowsTailscalePicker`·`IComponentProbe` 삭제).
- **n1**: 캐시의 결과 나이는 `TimeProvider.GetTimestamp`/`GetElapsedTime`(단조 시계)로 잰다. App.Tests의 `ManualTimeProvider`는 `Advance`만 단조 시계를 움직인다(`Now`를 바꾸는 것은 벽시계 조정이다).
- **n2**: `TailscaleDeviceRow.ToString()` = 그 기기의 로그용 모양("device (windows, online)"). 기기 목록은 키보드 찾기를 이름으로 한다(`TextSearch.TextPath="Name"`).
- **n3**: `IRegistryReader.GetString`은 저장된 그대로 읽는다(`RegistryValueOptions.DoNotExpandEnvironmentNames`). Tailscale `ImagePath`에 `%`가 있으면 버리고 `%ProgramFiles%\Tailscale`로 간다(관리자로 실행할 때 사용자 환경 변수가 실행 파일 위치를 정하지 못한다). App Paths·CRD 호스트 `ImagePath`도 펼치지 않는다 — 환경 변수가 든 값은 전체 경로 검사에서 걸러지고 알려진 위치를 쓴다.
- **n4**: `TailscaleInstallation.Locate(…, readVersion: false)` — [Tailscale 열기]는 파일 버전을 읽지 않는다(서비스 실행 파일의 존재 확인도 하지 않는다).
- **n5**: `WindowsProcessRunnerTests`의 긴 반복을 1억 회에서 6천만 회로 줄였다(이 PC에서 초당 약 200만 회 — 약 30초). 실행기가 트리를 끝내지 못했을 때만 남고, 그때도 시간 단언(10초)에 걸린다.
- **n6**: 기기 모달의 [다시 확인]은 사용자가 고른 주소 종류와, 새 목록에 같은 기기(MagicDNS 이름이나 Tailscale IP가 같은 기기)가 있으면 그 선택을 그대로 둔다. 고르지 않았으면 MagicDNS 켬·끔에 따른 기본값을 다시 정한다.
- **n7**: 설정의 Tailscale 행은 MagicDNS가 꺼져 있으면 "이 PC의 Tailscale 이름" 대신 "이 PC의 Tailscale 주소: {IP}"다(다른 PC가 그 이름을 찾지 못한다).
- 미룬 것(스파이크 뒤): n8 공유받은 기기 용어(S0-3 뒤), n9 끊김 사유 520(S0-5 뒤). n10 스냅샷은 2026-12-24 Full에서 확인했다(§3).

## 6. 위험과 확인 방법

| 위험 | 영향 | 대응·확인 |
| --- | --- | --- |
| `status --json` 형식·키가 바뀐다(공식 안정 API가 아님) | VP-01–03 | 해석을 Core 한 곳에 둔다. 모르는 키는 무시하고, 빠진 키는 기본값으로 둔다. 읽지 못하면 '상태를 읽지 못함'으로 보이고 연결은 그대로 된다. 픽스처 테스트와 S0-3으로 대조한다 |
| 설치 경로·exe 이름·서비스 이름이 다르다 | VP-01·02 | 서비스 `ImagePath`로 폴더를 찾는다. 상수는 한 곳에 둔다. S0-3 |
| 방화벽이 Tailscale 쪽 RDP를 막는다(원격 데스크톱 설정과 방화벽 규칙은 따로다) | 연결 자체 | 준비 순서 4단계와 오류 안내(상대 온라인 → 방화벽 확인)로 대응한다. S0-4 결과로 VP-07을 P1로 올릴지 정한다 |
| 접속받을 PC가 재부팅 뒤 로그인 전에는 오프라인이다(무인 실행 꺼짐) | 연결 자체 | 준비 순서 3단계. S0-6, QA-53 |
| 키 만료(관리 콘솔 기본값) | 연결 자체 | NeedsLogin·PeerExpired 안내. 준비 순서에 '키 만료 끄기' 팁을 둔다(접속받을 PC, 보안과 맞바꿈이라 선택) |
| Microsoft 계정·Windows Hello만 쓰는 PC는 RDP 로그인이 안 된다 | 연결 자체 | 준비 순서 6단계(메일 주소 + 계정 암호, 'Windows Hello만 사용' 끄기). QA-50에서 확인 |
| 100.64.0.0/10을 쓰는 다른 네트워크(CGNAT·회사) | VP-03 오탐 | 안내만 하고 연결을 막지 않는다. 이 대역의 IPv4에는 'Tailscale 없음'·'기기 없음'을 말하지 않는다(D5). 남는 오탐은 Tailscale이 꺼진 PC에서 회사 100.x 호스트로 연결할 때의 "꺼져 있어 연결되지 않을 수 있습니다"뿐이다. 연결되면 사라진다 |
| CLI가 멈춘다·느리다 | UI 멈춤 | UI 스레드에서 기다리지 않는다. 5초 제한, 프로세스 트리 종료, 출력 상한 |
| 다른 실행 파일을 띄운다(경로 바꿔치기) | 보안 | 관리자만 쓸 수 있는 위치(서비스 `ImagePath`·Program Files)에서 찾은 전체 경로만 쓴다. `PATH`·셸 없음, 인수 고정. 리뷰 항목 |
| 다른 Windows 계정이 Tailscale을 쓰고 있다 | VP-01·02 | CLI가 실패 → '상태를 읽지 못함' 문구에 그 가능성을 적는다 |
| UI 테스트가 실제 Tailscale·네트워크를 건드린다 | 테스트 안전 | `AppSession.Launch` 기본 `missing`, 안내 화면은 `.invalid` 별칭, 연결은 `rv-smoke.invalid`만. 기기 모달로 채운 주소로는 연결하지 않는다 |
| 스파이크 기록에 개인 정보가 섞인다 | 비밀 정보 | §2.1 규칙, 명령 S0-3은 키·형식만 출력한다 |

## 7. 열린 질문 (사용자 확인 필요 — PRD §5 Q14–Q19)

1. (Q14) ADR-0007: VPN으로 **Tailscale**을 써도 되는가? 계정(Google·Microsoft 등)으로 로그인하고 개인 무료 플랜을 쓴다. (기본: Tailscale)
2. (Q15) 이미 쓰는 VPN이 있는가(공유기 VPN 서버, ZeroTier, 회사 VPN 등)? 있으면 그 주소로 연결하면 되고, 앱 연동은 Tailscale에만 있다. (기본: 없음)
3. (Q16) 두 집 PC의 Windows 에디션은 무엇인가? 접속받을 PC가 Home이면 RDP로 접속받을 수 없다(그 PC는 Google 원격). (기본: 둘 다 Pro — S0-1에서 확인)
4. (Q17) 회사 PC도 포함하는가? 회사 PC에 개인 VPN을 설치하는 것은 사내 보안 정책을 확인해야 한다. (기본: 개인 PC만)
5. (Q18) 방향은? 집 A ↔ 집 B 양쪽인가, 한쪽인가? 밖(노트북·카페)에서도 쓰는가? (기본: 양쪽 + 밖의 노트북 — 기능은 같다)
6. (Q19) 접속받을 PC의 절전을 꺼도 되는가? 원격 켜기(Wake-on-LAN)는 그 집에 늘 켜진 기기가 있어야 해서 넣지 않았다(VP-06). (기본: 절전 끄기 안내만)

## 8. 문서 갱신

| 문서 | 이번(하네스) | 단계에서 |
| --- | --- | --- |
| PRD | §1·비목표, ST-01, 새 §3.8 VP-01–07, NFR-01 메모, §5 Q14–Q19 | 0단계 뒤 분기 반영, 단계마다 '구현 확정' |
| ADR-0007 | 새로(제안) | 사용자 확인 뒤 '승인' |
| ARCHITECTURE | 머리말, §1 메모, §5B(새 절 — 구성 요소·확인 시점·스레드·로그 규칙·스위치), §7 스레딩 한 줄 | 1a·1b·2a–2c '구현 확정' |
| DESIGN-SYSTEM | §2.7(상태 화면 안내), §3.2(설정 '외부 접속'·'Tailscale 기기'·편집기·빠른 연결) | 2a–2c '구현 확정', 스파이크 문구 |
| ROADMAP | M8 절(M7 다음, M5보다 먼저) | 단계 체크 |
| TESTING | §3 스위치·UI 테스트·스냅샷, §5.2 QA-50–54, §5.3 절차, §5.4 표 | 3단계 다듬기 |
| ADR-0005·0006, RDP-FEATURE-MATRIX | 한 줄 참조 | — |
| PROGRESS | 사용자 확인 대기, 작업 로그 | 단계마다 |
| spikes/VP-S0-results.md | — | 0단계(새 파일) |
