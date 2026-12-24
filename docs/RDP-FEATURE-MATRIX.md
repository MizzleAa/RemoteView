# RDP 기능 매트릭스 (mstsc 동등성)

한 행이 하나의 RDP 옵션이다. 옵션을 추가하거나 바꿀 때는 `/rv-rdp-setting` 절차를 따른다. 이 표는 RDP만 다룬다. Google 원격(M7)은 [PRD](PRD.md) §3.7과 [ADR-0006](adr/0006-google-remote-desktop.md)을 본다(Google 원격 연결은 .rdp로 내보내지 않는다). 외부 접속(M8, VPN — [ADR-0007](adr/0007-vpn-external-access.md))은 RDP 옵션이 아니라 이 표에 행이 없다. 호스트(RD-C01)에 Tailscale 주소를 넣을 뿐이고 ActiveX 설정은 같다.

- **ActiveX**: [rdp/mstscax-api.md](rdp/mstscax-api.md)에서 확인한 멤버다. 접근 경로는 [RDP-HOSTING-GUIDE](rdp/RDP-HOSTING-GUIDE.md) §1.3을 본다. `Adv` = `AdvancedSettings9`, `Sec` = `SecuredSettings3`, `Trn` = `TransportSettings4`, `NS` = NonScriptable 캐스트, `Ext` = IMsRdpExtendedSettings.
- **.rdp**: mstsc .rdp 파일의 키다. 2026-12-19(M4 2단계)에 가져오기·내보내기 키를 확정했다(`RdpFileMapper`, 매핑 표는 [plans/M4.md](plans/M4.md) §4.7). mstsc 왕복(내보내기 → `mstsc /edit`)은 QA-30으로 확인한다.
  - 근거: **(L)** Microsoft Learn "Supported RDP properties" 원본 include(M4 부록 A.4), **(S)** Learn에 없고 이 PC의 mstsc.exe·mstscax.dll(10.0.26100) 문자열로만 확인한 키(의미는 QA-30으로 확인).
  - **내보냄** = RemoteView가 내보내기에서 항상 명시적으로 쓰는 키. 표시가 없는 키는 가져오기에서만 읽는다(또는 경고만). 키가 없으면 mstsc 기본 동작(= RemoteView 기본값)으로 본다.
  - mstsc 기본값이 RemoteView와 다른 키: `screen mode id`(기본 2 = 전체 화면), `authentication level`(기본 3). 그래서 내보내기는 모든 키를 명시한다.
- **mRemoteNG**: confCons.xml `Node` 요소의 속성 이름이다. 2026-12-19(M4 4단계)에 mRemoteNG 소스(1.76.20·1.77.2·1.78.2 개발판, 형식만 참고)와 공개 테스트 파일로 확정했다(`MremoteNgMapper`, 매핑 표는 [plans/M4.md](plans/M4.md) §4.6). 상속 플래그는 `Inherit<속성>`이고 예외는 행에 적었다. 최상위 노드는 상속 플래그를 무시한다. 괄호 안은 변환 규칙이다. 사용자 실제 파일 확인은 QA-29다.
- **상태**: ☐ 미구현 · ◐ 구현(실 서버 확인 대기) · ☑ 실 서버 확인 완료
  - 2026-12-18(MVP 2단계): ◐는 Rdp 계층(매퍼 → 적용 → 세션)까지 구현하고 매퍼 단위 테스트와 로컬 스모크(모든 값이 ActiveX에 오류 없이 적용됨)를 통과한 상태다. 편집 UI는 App 단계와 M5에서 붙는다.
  - 2026-12-18(MVP 3단계): 연결 편집 모달에 편집 UI를 붙였다 — 기본(RD-C01–C04), 디스플레이(RD-D01 창에 맞춤/고정 크기, RD-D02, RD-D03), 로컬 리소스(RD-R01, R02, R04, R05, R06, R08, R09, R13), 보안(RD-S01 서버 인증, RD-S02 NLA, RD-C05 관리 세션). 디스플레이·로컬 리소스·보안은 '상위 설정 사용'(그룹 단위 상속)을 지원한다. 상태 기호는 그대로다(실 서버 확인 대기). 환경·게이트웨이 UI는 M5다.

## 연결·자격 증명

| ID | 기능 | 모델 | ActiveX | .rdp | mRemoteNG | P | 상태 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| RD-C01 | 호스트·포트 | Connection.Host / Port | `Server`, `Adv.RDPPort` | `full address:s:` (L, 내보냄: `host`, `host:port`, `[v6]`, `[v6]:port`. 3389면 포트 생략), `alternate full address:s:` (L, full address가 없을 때), `server port:i:` (S, full address에 포트가 없을 때만) | `Hostname`, `Port` (`InheritPort`. Hostname의 `host:port`는 나눠 쓴다. 0·없음 → 3389, 범위 밖 → 3389 + 경고) | P0 | ☑ (2026-12-19 실서버) |
| RD-C02 | 사용자·도메인 | Credentials.UserName / Domain | `UserName`, `Domain` | `username:s:`, `domain:s:` (L, 내보냄: 값이 있을 때) | `Username`, `Domain` (`InheritUsername`, `InheritDomain`) | P0 | ☑ (2026-12-19 실서버) |
| RD-C03 | 암호 | Credentials.Password (ProtectedSecret) | `Adv.ClearTextPassword` (쓰기 전용) | 내보내지 않음. 가져올 때 `password 51:b:` (S) 등 암호 키는 읽지 않고 경고 | `Password` (AES-GCM·구형 CBC·DPAPI, `InheritPassword`. 해독 실패·`ExternalCredentialProvider`≠None → 가져오지 않고 경고) | P0 | ☑ (2026-12-19 실서버) |
| RD-C04 | 연결 시 자격 증명 묻기 | Credentials.Mode = Prompt | `NS.AllowPromptingForCredentials`, `NS.PromptForCredentials` | `prompt for credentials:i:` (S, 내보냄: 묻기 = 1, 직접 입력·프로필 = 0) | 암호가 없으면 묻기(사용자 이름·도메인 유지) | P0 | ◐ |
| RD-C05 | 관리 세션 (/admin) | Security.AdminSession | `Adv.ConnectToAdministerServer` | `administrative session:i:` (S, 내보냄) | `ConnectToConsole` (상속 플래그는 `InheritUseConsoleSession`) | P1 | ◐ |

## 디스플레이

| ID | 기능 | 모델 | ActiveX | .rdp | mRemoteNG | P | 상태 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| RD-D01 | 크기 모드 (패널 맞춤 / 고정 / 전체 화면) | Display.SizeMode, Width, Height | `DesktopWidth`, `DesktopHeight`, `FullScreen` | `screen mode id:i:` (L, 1 창, 2 전체 화면, **기본 2** → 내보내기는 항상 1, 가져온 2는 탭에서 열고 경고), `desktopwidth:i:`, `desktopheight:i:` (L, 내보냄: 모델의 Width·Height) | `Resolution` + `AutomaticResize` (FitToWindow → 창에 맞춤(AutomaticResize로 동적/유지), SmartSize → 스마트 크기, Fullscreen → 창에 맞춤 + 경고, 1.76–1.77 `Res<W>x<H>` → 고정 크기) | P0 | ☑ (2026-12-19 실서버) |
| RD-D02 | 색 깊이 | Display.ColorDepth | `ColorDepth` | `session bpp:i:` (S, 내보냄. 15·16·24·32 밖은 32 + 경고) | `Colors` (Colors15Bit·16Bit·24Bit·32Bit, Colors256 → 16 + 경고, 없음 → 32) | P0 | ◐ |
| RD-D03 | 크기 변경 방식 (동적 해상도 / 스마트 크기 / 스크롤) | Display.ResizeMode | `UpdateSessionDisplaySettings`, `Reconnect`, `Adv.SmartSizing` | `dynamic resolution:i:` (L, 기본 1), `smart sizing:i:` (L) (내보냄: 창에 맞춤 + 동적 = dynamic 1, 스마트 크기 = smart sizing 1. 가져오기: smart sizing 1 → 고정 크기 + 스마트 크기, dynamic 0 → 고정 크기 + 유지) | `AutomaticResize` (2.5 미만 파일은 켬), `Resolution`=SmartSize | P0 | ☑ (2026-12-19 실서버) |
| RD-D04 | DPI 배율 | (모델 없음: 모니터 배율, SessionDisplay.ScalePercent) | `Ext.Property["DesktopScaleFactor"]`, `["DeviceScaleFactor"]` (키 존재·읽기·쓰기 확인 2026-12-18) | `desktopscalefactor:i:`, `devicescalefactor:i:` | — | P0 | ◐ |
| RD-D05 | 다중 모니터 | Display.UseMultimon | `NS.UseMultimon` | `use multimon:i:` | — | P1 | ☐ |
| RD-D06 | 연결 바 (표시 / 고정 / 버튼) | Display.ConnectionBar | `Adv.DisplayConnectionBar`, `Adv.PinConnectionBar`, `Adv.ConnectionBarShowMinimizeButton`, `Adv.ConnectionBarShowRestoreButton` | `displayconnectionbar:i:`, `pinconnectionbar:i:` | — | P1 | ☐ (mstsc 기본값 고정 적용, 모델 필드 없음) |

## 로컬 리소스

| ID | 기능 | 모델 | ActiveX | .rdp | mRemoteNG | P | 상태 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| RD-R01 | 클립보드 (텍스트·이미지·파일) | Resources.Clipboard | `Adv.RedirectClipboard` | `redirectclipboard:i:` (L, 내보냄) | `RedirectClipboard` (없으면(2.7 미만) 켬) | P0 | ◐ |
| RD-R02 | 드라이브 — 전체 | Resources.Drives = All | `Adv.RedirectDrives`, `NS.RedirectDynamicDrives` (`*`는 나중에 연결하는 드라이브 포함) | `drivestoredirect:s:*` (L, 내보냄: 전체 = `*`, 없음 = 빈 값. 가져오기: 키가 없고 `redirectdrives:i:1` (S)이면 전체) | `RedirectDiskDrives` (2.8 미만 bool, 이후 None·Local·All·Custom. true·Local·All → 전체) | P0 | ◐ |
| RD-R03 | 드라이브 — 선택 / 나중에 연결하는 드라이브 | Resources.Drives = Selected, SelectedDrives, DynamicDrives | `NS.DriveCollection`, `NS.RedirectDynamicDrives` | `drivestoredirect:s:C:\;DynamicDrives` (L). 가져오기는 '없음' + 경고(선택 드라이브는 M5) | `RedirectDiskDrives`=Custom + `RedirectDiskDrivesCustom` → 없음 + 경고(선택 드라이브는 M5) | P1 | ☐ |
| RD-R04 | 프린터 | Resources.Printers | `Adv.RedirectPrinters` | `redirectprinters:i:` (L, 내보냄) | `RedirectPrinters` | P0 | ◐ |
| RD-R05 | 오디오 재생 (이 컴퓨터 / 원격 / 재생 안 함) | Resources.Audio | `Sec.AudioRedirectionMode` (0 / 1 / 2) | `audiomode:i:` (L, 내보냄) | `RedirectSound` (BringToThisComputer → 이 컴퓨터, LeaveAtRemoteComputer → 원격, DoNotPlay → 재생 안 함) | P0 | ◐ |
| RD-R06 | 마이크 | Resources.Microphone | `Adv.AudioCaptureRedirectionMode` | `audiocapturemode:i:` (L, 내보냄) | `RedirectAudioCapture` | P0 | ◐ |
| RD-R07 | 오디오 품질 | Resources.AudioQuality | `Adv.AudioQualityMode` | `audioqualitymode:i:` | `SoundQuality` (Dynamic 외 값이면 경고만) | P2 | ☐ |
| RD-R08 | 스마트 카드 | Resources.SmartCards | `Adv.RedirectSmartCards` | `redirectsmartcards:i:` (L, 내보냄) | `RedirectSmartCards` | P1 | ◐ |
| RD-R09 | 직렬 포트 | Resources.Ports | `Adv.RedirectPorts` | `redirectcomports:i:` (L, 내보냄) | `RedirectPorts` | P1 | ◐ |
| RD-R10 | POS 장치 | Resources.PosDevices | `Adv.RedirectPOSDevices` | `redirectposdevices:i:` | — | P2 | ☐ |
| RD-R11 | 플러그 앤 플레이 장치 | Resources.PnpDevices | `NS.DeviceCollection`, `NS.RedirectDynamicDevices` | `devicestoredirect:s:` | — | P2 | ☐ |
| RD-R12 | 웹캠 | Resources.Cameras | `NS.CameraRedirConfigCollection` (NonScriptable7) | `camerastoredirect:s:` | — | P2 | ☐ |
| RD-R13 | Windows 키 조합 (로컬 / 원격 / 전체 화면에서만) | Resources.Keyboard | `Sec.KeyboardHookMode` (0 / 1 / 2) | `keyboardhook:i:` (L, 내보냄. 3은 RemoteApp 전용이라 가져올 때 '전체 화면에서만' + 경고) | `RedirectKeys` (M4 D12: true → 원격 컴퓨터, false → 전체 화면에서만) | P0 | ◐ |

## 환경 (성능)

| ID | 기능 | 모델 | ActiveX | .rdp | mRemoteNG | P | 상태 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| RD-E01 | 연결 유형·자동 감지 | Experience.ConnectionType | `Adv.NetworkConnectionType` (자동 감지 = 7), `Adv.BandwidthDetection` | `connection type:i:` (S), `networkautodetect:i:`, `bandwidthautodetect:i:` (L) (내보냄: 자동 감지 = 7·1·1, 그 밖 = 유형·0·0. 가져오기: `networkautodetect:i:1`이면 자동 감지, 아니면 유형 1–7) | `NetworkConnectionType` (2.9. Modem·BroadbandLow·Satellite·BroadbandHigh·Wan·Lan·AutoDetect → 같은 번호, 없으면 자동 감지) | P1 | ◐ |
| RD-E02 | 시각 효과 (배경화면·창 끌기·메뉴 애니메이션·테마·커서 그림자·글꼴 다듬기·컴포지션) | Experience.* | `Adv.PerformanceFlags` (TS_PERF_* 비트, 가이드 §3) | `disable wallpaper:i:`, `disable full window drag:i:`, `disable menu anims:i:`, `disable themes:i:`, `disable cursor setting:i:`, `allow font smoothing:i:`, `allow desktop composition:i:` | DisplayWallpaper, DisableFullWindowDrag, DisableMenuAnimations, DisplayThemes, DisableCursorShadow, EnableFontSmoothing, EnableDesktopComposition (M4 가져오기에서는 무시, 연결 유형 기본값) | P1 | ☐ (연결 유형 프리셋으로만 적용, 개별 설정은 M5) |
| RD-E03 | 영구 비트맵 캐시 | Experience.BitmapCaching | `Adv.BitmapPersistence` | `bitmapcachepersistenable:i:` (S, 내보냄) | `CacheBitmaps` | P1 | ◐ |
| RD-E04 | 자동 재연결 | Experience.AutoReconnect, MaxReconnectAttempts | `Adv.EnableAutoReconnect`, `Adv.MaxReconnectAttempts` (0–200) | `autoreconnection enabled:i:` (L), `autoreconnect max retries:i:` (S) (내보냄, 횟수는 0–200으로 자름) | — (가져올 때는 물려받을 값) | P0 | ◐ |
| RD-E05 | 압축 | Experience.Compression | `Adv.Compress` | `compression:i:` | — | P2 | ☐ |

## 보안·고급

| ID | 기능 | 모델 | ActiveX | .rdp | mRemoteNG | P | 상태 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| RD-S01 | 서버 인증 (연결 / 연결 안 함 / 경고) | Security.ServerAuth | `Adv.AuthenticationLevel` (0 / 1 / 2) | `authentication level:i:` (L, **기본 3** → 내보내기는 항상 0·1·2, 가져온 3·없음은 '경고'(Warn = 2)로) | `RDPAuthenticationLevel` (NoAuth·AuthRequired·WarnOnFailedAuth → 연결·연결 안 함·경고, 없음 → 연결) | P0 | ◐ |
| RD-S02 | NLA (CredSSP) | Security.Nla | `Adv.EnableCredSspSupport` | `enablecredsspsupport:i:` (L, 내보냄) | `UseCredSsp` (2.4 미만 파일은 켬) | P0 | ☑ (2026-12-19 실서버) |
| RD-S03 | 보안 계층 협상 | Security.NegotiateSecurityLayer | `Adv.NegotiateSecurityLayer` | `negotiate security layer:i:` | — | P2 | ☐ |
| RD-S04 | 제한된 관리 모드 | Security.RestrictedAdmin | `Ext.Property["RestrictedLogon"]` (쓰기 전용, Learn) | (확인 필요) | `UseRestrictedAdmin` (true면 경고만) | P2 | ☐ |
| RD-S05 | Remote Credential Guard | Security.RemoteCredentialGuard | `Ext.Property["RedirectedAuthentication"]` (쓰기 전용, Learn) | (확인 필요) | `UseRCG` (true면 경고만) | P2 | ☐ |
| RD-S06 | 시작 프로그램·작업 폴더 | Security.StartProgram, WorkDir | `Sec.StartProgram`, `Sec.WorkDir` | `alternate shell:s:` (L), `shell working directory:s:` (S). 가져올 때 값이 있으면 경고(모델 없음) | `StartProgram`, `StartProgramWorkDir` (속성 이름에 RDP 접두사가 없고 상속되지 않는다. 값이 있으면 경고만) | P2 | ☐ |
| RD-S07 | 로드 밸런스 정보 | Security.LoadBalanceInfo | `Adv.LoadBalanceInfo` | `loadbalanceinfo:s:` (S). 가져올 때 값이 있으면 경고(모델 없음) | `LoadBalanceInfo` (값이 있으면 경고만) | P2 | ☐ |

## RD 게이트웨이

| ID | 기능 | 모델 | ActiveX | .rdp | mRemoteNG | P | 상태 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| RD-G01 | 게이트웨이 서버·사용 방식·로컬 주소 우회 | Gateway.Host, Usage | `Trn.GatewayHostname`, `Trn.GatewayUsageMethod` (Always → 1 DIRECT, Detect → 2 DETECT), `Trn.GatewayProfileUsageMethod` (1 EXPLICIT) | `gatewayhostname:s:`, `gatewayusagemethod:i:` (L, 1 항상 / 2 감지 / 0·4 사용 안 함 / 3 기본 설정 → 사용 안 함 + 경고), `gatewayprofileusagemethod:i:1` (L) (내보냄. 사용 안 함이면 `gatewayusagemethod:i:0`·`gatewayprofileusagemethod:i:1`만) | `RDGatewayHostname`, `RDGatewayUsageMethod` (Never·Always·Detect → 사용 안 함·항상·감지) | P1 | ☐ (매퍼·적용만, UI는 M5) |
| RD-G02 | 게이트웨이 자격 증명 (동일 / 별도 / 묻기) | Gateway.Credentials, UserName, Domain, Password | `Trn.GatewayCredsSource`, `Trn.GatewayCredSharing`, `Trn.GatewayUsername`, `Trn.GatewayDomain`, `Trn.GatewayPassword` (쓰기 전용) | `gatewaycredentialssource:i:4` (L, 내보냄 고정), `promptcredentialonce:i:` (L, 내보냄: 동일 = 1, 그 밖 = 0. 가져오기: 0 → 묻기, 1·없음 → 동일) | `RDGatewayUseConnectionCredentials` (Yes → 동일, No → 별도(`RDGatewayUsername`·`RDGatewayDomain`·`RDGatewayPassword`, 암호는 보호해 저장), SmartCard·ExternalCredentialProvider·AccessToken → 묻기 + 경고) | P1 | ☐ (매퍼·적용만, UI는 M5) |

## 세션 동작 (런타임)

| ID | 기능 | ActiveX | App (4단계) | P | 상태 |
| --- | --- | --- | --- | --- | --- |
| RD-B01 | 전체 화면 전환 | `FullScreen`, 이벤트 OnRequestGoFullScreen / OnRequestLeaveFullScreen / OnEnterFullScreenMode / OnLeaveFullScreenMode. 들어가면 동적 해상도일 때 원격 해상도를 그 모니터의 물리 크기·배율로 맞추고(`Screen.FromControl` + `DeviceDpi`, 2026-12-18 리뷰 수정), 나오면 패널 크기로 | 사이드바 [전체 화면]·F11·세션 작업 모달 → `SetFullScreen(true)`(연결됨일 때만 사용 가능). 연결 바 최소화 → 메인 창 최소화(`MinimizeRequested`, 콜백 뒤 Post) | P0 | ◐ |
| RD-B02 | 포커스 해제 핫키 | `Adv.HotKeyFocusReleaseLeft/Right`, `Ext.Property["AllowAxToContainerEvents"]`=true (Windows 11 22H2+), 이벤트 OnFocusReleased. `Adv.GrabFocusOnConnect`=false(숨은 세션이 연결될 때 포커스를 빼앗지 않게, 2026-12-18 리뷰 수정) | `FocusReleased`(콜백 뒤 Post) → 첫 사이드바 버튼에 WPF 포커스. 탭 전환·모달 닫힘 뒤, 그리고 활성 세션이 LoggingOn·Connected가 될 때 `FocusSession()` | P0 | ◐ |
| RD-B03 | Ctrl+Alt+Del 전송 | `NS.SendKeys` (스캔 코드, 키 하나씩. 전달은 V10 실 서버 확인). Connected·LoggingOn(원격 로그온 화면)에서 보낸다 | 세션 작업 모달 → 모달이 닫힌 뒤(포커스 복귀 후) `SendCtrlAltDel()` | P0 | ◐ |
| RD-B04 | 종료 확인 흐름 | `RequestClose()`, 이벤트 OnConfirmClose. 제한 시간이 지났는데 `Connected`≠0이면 `Disconnect()` 후 2초 더 기다린다(2026-12-18 리뷰 수정) | 탭 닫기·앱 종료: `CloseAsync(5초)` → WindowsFormsHost.Child 분리 → `Dispose`. 종료 전 확인 "활성 세션 n개를 닫고 종료할까요?"(로컬 UI 테스트 통과) | P0 | ☑ (2026-12-19 실서버) |
| RD-B05 | 끊김 사유 | 이벤트 OnDisconnected, `ExtendedDisconnectReason`, `GetErrorDescription` | 상태 화면: 종류별 한국어 한 줄 요약 + Windows 설명 + "오류 코드 n", 사용자 종료·원격 로그오프는 오류와 구분(260은 로컬 UI 테스트 확인) | P0 | ◐ |
| RD-B06 | 자동 재연결 상태 표시 | 이벤트 OnAutoReconnecting2, OnAutoReconnected | 재연결 중에는 ActiveX 화면을 그대로 두고 탭·목록의 상태 점만 연결 중 색 | P0 | ◐ |
| RD-B07 | 동적 해상도 갱신 | `UpdateSessionDisplaySettings`, 폴백 `Reconnect(w,h)` → `Adv.SmartSizing` | SessionView 크기·DPI 변경 → 물리 픽셀 `UpdateDisplay`(숨은 탭은 패널 크기, 크기 0은 무시) | P0 | ☑ (2026-12-19 실서버) |
