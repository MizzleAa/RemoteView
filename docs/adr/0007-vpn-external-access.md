# ADR-0007: 외부 접속 — VPN(Tailscale)으로 PC를 묶고 지금의 RDP로 접속한다

- 상태: **승인** (2026-12-21 사용자가 선택지에서 'Tailscale 사용'을 골랐다. 두 집 PC는 모두 Windows Pro다). 'VPN 형식으로 외부 접속'이라는 방향도 사용자 결정이다(PROGRESS 2026-12-21). 사용자가 가로채기 같은 보안 위험을 물어 답했다(종단 간 WireGuard 암호화, 개인 키는 기기 밖으로 나가지 않음, 중계 서버도 해독 불가, 실제 위험은 로그인 계정 탈취 → 2단계 인증 권장).
- 날짜: 2026-12-21
- 관련: [plans/VPN.md](../plans/VPN.md), PRD §3.8(VP-01–07), [ADR-0001](0001-tech-stack.md)(가벼움)·[0002](0002-rdp-activex-hosting.md)(RDP ActiveX)·[0005](0005-sidebar-and-modal-shell.md)(셸)·[0006](0006-google-remote-desktop.md)(Home PC 대안)

## 맥락

- 사용자 질문(2026-12-21): "Parsec처럼 자체적으로 외부에서 접속 가능하게도 할 수 있나요?" 선택지(VPN 먼저 / 자체 스트리밍 / VPN만)를 받고 이렇게 답했다: "엄청 세부적인 건 아니고, 집이 2곳이라 VPN 형식으로 나가게 해서 접근해서 들어오게 하고 싶음".
  - 그래서 범위는 **두 집(과 밖)의 PC를 VPN으로 묶고 지금의 RDP로 접속하는 것**이다.
  - Parsec형 자체 스트리밍(호스트 서비스, 영상 인코딩, WebRTC, 신호 서버)은 범위 밖이다.
- 집 PC는 보통 공유기 NAT 뒤에 있고, 통신사에 따라 공인 IP가 없다(CGNAT). 그래서 포트를 열지 않고 서로 닿는 방법이 필요하다.
- RDP 포트(3389)를 인터넷에 직접 여는 것은 위험하다. 무차별 암호 대입과 RDP 취약점의 표적이 된다.
- 지켜야 할 원칙
  - 가볍게: 새 패키지·새 계층은 꼭 필요할 때만(CLAUDE.md 규칙 9)
  - 사이드바 → 모달(ADR-0005)
  - 비밀 정보를 다루지 않는다(규칙 1)
  - RDP 계층은 그대로 둔다(ADR-0002)
- 확인한 사실 (2026-12-21, 웹·이 PC)
  - Tailscale 공식 문서 'Access remote desktops using Windows RDP'(<https://tailscale.com/kb/1095/secure-rdp-windows>)
    - Tailscale로 RDP를 쓰면 공유기 포트를 열 필요가 없다.
    - 관련 방화벽 규칙은 'Remote Desktop — User Mode' 인바운드다.
    - Tailscale이 설치될 때 Windows Defender에서 Private 네트워크로만 허용될 수 있다(스파이크 VP-S0 S0-4에서 확인).
  - `tailscale status --json`은 `ipnstate.Status`를 낸다(<https://pkg.go.dev/tailscale.com/ipn/ipnstate>)
    - `BackendState`: NoState / NeedsLogin / NeedsMachineAuth / Stopped / Starting / Running
    - `Self`, `Peer` 맵(`HostName`, `DNSName`, `TailscaleIPs`, `Online`, `OS` 등), `MagicDNSSuffix`
  - 개발 PC에서 확인한 것
    - Tailscale이 없는 PC에는 서비스 키도 `C:\Program Files\Tailscale`도 없다.
    - Windows 11 Pro(빌드 26300)의 `EditionID`는 Professional이고, 레지스트리 `ProductName`은 "Windows 10 Pro"로 남아 있다(알려진 특성).
    - 원격 데스크톱 설정(`fDenyTSConnections`)과 방화벽 규칙 'Remote Desktop - User Mode (TCP-In/UDP-In)'은 따로 켜지고 꺼진다. 설정이 켜져 있어도 규칙이 꺼져 있으면 RDP 접속을 받지 못할 수 있다.
  - RDP **호스트**(접속받는 쪽)는 Windows Pro·Enterprise·Education 계열만 된다. Home 에디션은 접속할 수만 있다.

## 결정

1. **RemoteView는 VPN·터널·스트리밍을 만들지 않는다.**
   - 외부 접속은 사용자가 설치한 VPN이 맡는다. RemoteView는 VPN 주소로 지금의 RDP 연결을 연다.
   - 연결 모델·RDP 계층·저장 스키마는 바뀌지 않는다. 호스트 칸에 VPN 주소가 들어갈 뿐이다.
2. **권장하고 연동하는 VPN은 Tailscale 하나다** (사용자 확인 필요).
   - Tailscale은 WireGuard 기반 메시 VPN이다. 두 PC에 설치하고 같은 계정으로 로그인하면, 공유기 설정 없이 `100.x.y.z` 주소나 MagicDNS 이름(`<기기>.<tailnet>.ts.net`)으로 서로 닿는다. 개인 무료 플랜이 있다. 한도·가격은 바뀔 수 있어 문서에 적지 않는다.
   - **앱 코드 없이도 지금 쓸 수 있다.** 두 PC에 Tailscale을 설치하고 연결의 호스트에 그 이름이나 IP를 넣으면 된다. 그래서 앱이 하는 일은 편의와 안내다.
     - 이 PC의 Tailscale 점검(VP-01)
     - Tailscale 기기에서 연결 만들기(VP-02)
     - 연결 중·실패 때 원인 안내(VP-03)
     - 외부 접속 준비 안내(VP-04)
   - 다른 VPN(공유기 VPN 서버, ZeroTier, 회사 VPN 등)도 호스트에 그 주소를 넣으면 그대로 쓴다. 다만 앱 연동(기기 고르기·상태 안내)은 없다.
3. **연동은 읽기 전용이다.**
   - 앱이 하는 일
     - 설치 확인: 서비스 키·파일을 읽는다.
     - 서비스 상태 확인: SCM에 묻는다.
     - `tailscale status --json`을 한 번 실행한다. 창을 띄우지 않고, 제한 시간과 출력 크기 상한을 두며, 인수는 고정이다.
   - 앱은 상태를 바꾸는 명령(`up`·`down`·`login`·`logout`·`set`·`switch`·`serve`·`funnel`·`file` 등)을 실행하지 않는다.
   - [Tailscale 열기]는 Tailscale 앱(GUI) 실행 파일을 인수 없이 띄우는 것뿐이다. 켜기·로그인은 사용자가 그 앱에서 한다.
   - 실행 파일은 서비스 등록 경로나 `%ProgramFiles%\Tailscale`에서 찾은 전체 경로만 쓴다. `PATH` 검색과 셸 실행은 쓰지 않는다.
4. **비밀 정보**
   - 앱은 Tailscale 계정·인증 키·로그인 링크(`AuthURL`)를 받지도 저장하지도 않는다. 파서도 그 필드를 읽지 않는다.
   - 기기 이름·IP는 화면에만 보인다. 로그에는 상태와 개수만 남긴다(plans/VPN.md §5.6).
5. **가볍게**
   - 새 NuGet 패키지가 없다: `System.Text.Json`(공유 프레임워크), P/Invoke(`advapi32`).
   - 새 프로젝트가 없다.
   - 파서·모델·진단은 Core(순수), 프로세스·레지스트리·서비스는 Infrastructure, 화면은 App에 둔다.
   - 앱 시작 때나 주기적으로 Tailscale을 확인하지 않는다. 사용자가 그 화면을 열거나 Tailscale 주소로 연결할 때만 확인한다.
6. **셸**: 사이드바 버튼을 늘리지 않는다(ADR-0005). 들어가는 곳은 아래뿐이다.
   - 설정의 새 섹션 '외부 접속'
   - RDP 연결 편집의 호스트 칸과 빠른 연결 주소 칸 옆 [Tailscale 기기] → 'Tailscale 기기' 모달
   - 세션 상태 화면의 안내와 버튼
7. **접속받을 PC가 Home 에디션이면** RDP로는 접속받을 수 없다. 앱은 이것을 알리고 그 PC에는 Google 원격(ADR-0006)을 쓰라고 안내한다.

## 대안

| 대안 | 판단 |
| --- | --- |
| 자체 VPN 구현(WireGuard 내장, 자체 조정·중계 서버) | NAT 통과·키 배포·중계 서버 운영·보안 책임이 모두 앱 몫이 된다. 가벼움과 범위(편의와 안내)에 맞지 않는다 → 기각 |
| WireGuard 직접(공유기 포트 포워딩 + DDNS) | 공유기 설정과 키 배포를 손으로 해야 한다. CGNAT(공인 IP 없음)이면 아예 안 된다. "엄청 세부적인 건 아니고"와 맞지 않는다 → 권장 기각. 이미 쓰고 있으면 그 주소로 연결하면 된다(연동 없음) |
| ZeroTier | 비슷한 메시 VPN이고 무료 플랜이 있다. 하지만 네트워크 ID 가입과 관리 콘솔 승인을 따로 해야 한다. Tailscale의 MagicDNS 이름·공식 RDP 안내·`status --json` 같은 연동 근거도 적다 → 보류(사용자가 이미 쓰면 주소만 넣는다) |
| Headscale(자체 조정 서버) + Tailscale 클라이언트 | 늘 켜진 공개 서버를 사용자가 운영해야 한다 → 기각 |
| RDP 포트(3389)를 공유기에서 인터넷에 직접 공개 | 무차별 대입·RDP 취약점에 그대로 노출된다. 앱이 안내하지도 않는다 → 기각 |
| Parsec형 자체 스트리밍(호스트 서비스·영상 인코딩·WebRTC) | 사용자가 지금 범위가 아니라고 정했다. 호스트 프로그램·신호 서버·코덱까지 새로 만들어야 한다 → 기각(지금은) |
| Cloudflare Tunnel(cloudflared + Access) | RDP는 접속하는 쪽에도 `cloudflared access rdp` 로컬 포워딩이 필요하다. 도메인과 Zero Trust 설정도 필요하다. 두 집 PC에는 과하다 → 기각 |
| RD 게이트웨이(Windows Server) | 서버와 인증서가 필요하다 → 기각(RD-06은 회사 환경용으로 남는다) |
| Google 원격만 쓰기(이미 지원) | 앱 안에서 되지만 mstsc 동등 기능(클립보드 파일, 드라이브, 동적 해상도)이 약하다 → Home 에디션 PC의 대안으로만 안내한다 |
| (Tailscale 연동) LocalAPI(명명된 파이프)를 직접 호출 | 공개 계약이 아니고 버전·권한에 묶인다 → 기각. CLI `status --json`도 안정 API는 아니므로 해석을 Core 한 곳(`TailscaleStatusParser`)에 모은다 |
| (Tailscale 연동) tsnet(Go 라이브러리)으로 앱 자체를 tailnet 노드로 | Go 런타임을 묶어야 하고 자체 VPN에 가깝다 → 기각 |
| (Tailscale 연동) 앱이 `tailscale up`·`login`으로 켜기·로그인을 대신 | 상태를 바꾸는 명령이다. 계정·권한·브라우저 로그인 흐름을 앱이 떠맡게 된다 → 기각. [Tailscale 열기]로 Tailscale 앱을 띄울 뿐이다 |

## 결과

- (+) 공유기·포트 설정 없이 두 집 PC 사이에 지금의 RDP(mstsc 동등 기능 전부)를 쓴다. 앱 변경이 작다. RDP 계층·저장 형식은 그대로다.
- (+) 앱이 없어도 동작하는 구성이라, 앱 기능은 실패해도 연결을 막지 않는다. 안내는 뒤에서 하고 연결을 늦추지 않는다.
- (−) 사용자가 Tailscale 계정을 만들고 두 PC에 설치해야 한다. 조정 서버(Tailscale)가 기기 메타데이터를 안다. 트래픽은 WireGuard로 종단 간 암호화된다.
- (−) `tailscale status --json` 형식·설치 경로·서비스 이름이 바뀌면 연동이 영향을 받는다. 그래서 해석과 경로 규칙을 한 곳에 두고, 모르는 필드는 무시하고, 실패하면 '상태를 읽지 못함'으로 둔다.
- (−) 접속받을 PC에 따로 할 일이 있다. 앱은 안내만 한다.
  - Pro 이상 에디션, 원격 데스크톱 켜기
  - 방화벽, 절전 끄기
  - Tailscale 무인 실행(재부팅 뒤 로그인 전에도 연결)
  - 키 만료
- (−) 100.64.0.0/10은 통신사 CGNAT 대역이기도 하다. 그래서 Tailscale 주소 판별은 안내에만 쓰고 연결을 막지 않는다.
- 위험과 확인 방법: VP-S0 스파이크(plans/VPN.md §2), 위험 표(§6).
- 후속
  - 사용자가 확인하면 이 ADR의 상태를 '승인'으로 바꾼다.
  - 스파이크 결과로 plans/VPN.md의 분기(§2.3)를 정한다.
  - 다른 VPN을 이미 쓴다는 답이면(PRD §5 Q15) VP-01–03을 보류하고 VP-04를 일반 VPN 안내로 줄인다.
- **사용자 확인 필요**: Tailscale 선택(이 ADR), PRD §5 Q14–Q19.
