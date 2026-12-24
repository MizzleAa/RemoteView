# RemoteView

가볍고 예쁜 원격 연결 관리자로, mRemoteNG를 대체하는 것이 목표다. Windows 원격 데스크톱(RDP)과 Google 원격 데스크톱(Chrome 원격 데스크톱)을 연다.

- 세션을 탭으로 모으거나, 화면을 분할하거나, 다시 탭으로 합칠 수 있다.
- 왼쪽 사이드바 버튼이 모든 기능의 입구이며, 누르면 모달 창이 열린다.
- 클립보드·드라이브·오디오·전체 화면 등 mstsc와 같은 RDP 기능을 제공한다. Windows 내장 RDP 엔진을 그대로 쓰기 때문이다.
- Google 원격 데스크톱도 앱 안(WebView2)의 탭·분할·분리 창에서 연다. 로그인은 앱 안의 Google 페이지에서 한 번 하면 저장된다. 필요한 구성 요소가 없으면 공식 다운로드 페이지를 안내한다.
- 떨어져 있는 PC(예: 두 집)는 VPN인 Tailscale로 묶어 RDP로 접속한다. 앱은 이 PC의 준비 상태를 점검하고, 접속할 기기를 고르게 해 주고, 준비 순서를 안내한다. Tailscale 자체는 사용자가 설치하고 로그인한다.

## 상태

MVP(M1–M3), M4(연결 목록 기능, mRemoteNG·.rdp 가져오기와 .rdp 내보내기), M7(Google 원격), M8(외부 접속)을 구현했다. 실제 서버·Google 계정·두 집 PC가 있어야 하는 수동 QA가 남아 있다. 다음은 M5(mstsc의 나머지 기능)와 M6(마감)이다.
진행 상황은 [docs/PROGRESS.md](docs/PROGRESS.md)에서 볼 수 있다.

## 실행

- 개발 실행: `dotnet run --project src/RemoteView.App`
- 실행 파일: `artifacts\publish\RemoteView.App.exe` (`dotnet publish src/RemoteView.App -c Release -r win-x64 --self-contained false -o artifacts/publish`)
- 데이터: `%APPDATA%\RemoteView` (연결 목록·설정). 로그: `%LOCALAPPDATA%\RemoteView\logs`

## 요구 사항

Windows 10 22H2 또는 11 (x64), .NET 10 SDK

## Claude Code 하네스 사용법

| 하고 싶은 것 | 입력 |
| --- | --- |
| 현재 상태와 다음 할 일 보기 | `/rv-feature` |
| 마일스톤 진행 | `/rv-feature M0` |
| 특정 기능 구현 | `/rv-feature SS-06` |
| 빌드·테스트 검증 | `/rv-verify` |
| RDP 옵션 추가 | `/rv-rdp-setting 클립보드` |

| 구성 | 위치 |
| --- | --- |
| 규칙 (매 세션 로드) | [CLAUDE.md](CLAUDE.md) |
| 요구사항·설계·디자인·로드맵 | [docs/](docs/) |
| 에이전트 6개 | [.claude/agents/](.claude/agents/) |
| 워크플로 스킬 4개 | [.claude/skills/](.claude/skills/) |
| Stop 검증 훅·권한 | [.claude/settings.json](.claude/settings.json), [.claude/hooks/](.claude/hooks/) |
| 검증·RDP API 덤프 스크립트 | [scripts/](scripts/) |
