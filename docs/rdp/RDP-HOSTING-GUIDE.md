# RDP ActiveX 호스팅 가이드

> 대상: rv-rdp-dev(구현), rv-ui-dev(호스트 배치), rv-reviewer(검토).
> 멤버 이름과 시그니처의 근거는 [mstscax-api.md](mstscax-api.md)다. 이 PC의 mstscax.dll에서 자동 생성했다.
> **(M0 검증)** 표시는 스파이크로 확인해야 하는 가정이다. 확인하면 표시를 지우고 결과·날짜·mstscax 버전을 적는다.
> Google 원격(M7)의 브라우저 창·WebView2 호스팅은 이 가이드의 범위 밖이다. [../ARCHITECTURE.md](../ARCHITECTURE.md) §5A와 [../adr/0006-google-remote-desktop.md](../adr/0006-google-remote-desktop.md)를 본다. 에어스페이스·세션 보존 규칙은 같다.
>
> **로컬 확인 환경 (2026-12-18, MVP 2단계)**: Windows 11 Pro 10.0.26300, mstscax.dll 10.0.26100.10248(바이너리 버전. 파일의 버전 문자열은 10.0.26100.8875, 컨트롤의 `Version` 속성은 "10.0.26100"), .NET 10.0.11 x64. 실 서버 없이 존재하지 않는 호스트 `rv-smoke.invalid`로만 연결했다. 결과 요약은 [../spikes/M0-results.md](../spikes/M0-results.md)에 있다.

## 1. 구성

### 1.1 인터롭과 호스트 클래스

- 인터롭은 `scripts/rdp-typelib.ps1 -Mode Interop`으로 만든다. 결과는 `lib/interop/MSTSCLib.dll`(네임스페이스 `MSTSCLib`)이며 커밋한다. 새 멤버가 필요할 때만 다시 생성한다.
  - 확인됨(2026-12-18): 참조 어셈블리는 mscorlib 하나뿐이다(stdole 없음). net10.0-windows에서 HintPath 참조(EmbedInteropTypes=false, 출력 복사)로 경고 없이 빌드된다.
- AxImp가 생성하는 래퍼는 쓰지 않는다. `AxHost`를 직접 상속한다.

```csharp
internal sealed class RdpAxHost : AxHost
{
    public RdpAxHost(RdpClientClass clientClass, RdpEventSink sink, ILogger logger) : base(clientClass.Clsid) { }
    // AttachInterfaces(): GetOcx() as IMsRdpClient9 — 폴백 대상 클래스가 모두 구현하는 공통 인터페이스다
    // CreateSink()/DetachSink(): AxHost.ConnectionPointCookie로 IMsTscAxEvents 싱크를 연결하고 해제한다
}
```

- 이벤트 싱크는 `IMsTscAxEvents`(dispinterface)를 구현하는 `[ComVisible(true)][ClassInterface(ClassInterfaceType.None)]` 클래스다. 쓰지 않는 이벤트도 빈 메서드로 구현한다.
  - 확인됨(2026-12-18): .NET 10에서 `AxHost.ConnectionPointCookie` + **internal** 싱크 클래스로 이벤트가 UI 스레드에 들어온다. MSTSCLib 타입을 공개 API에 노출할 필요가 없다.
- COM 호출 경계: RdpSession은 `IRdpControl`(internal)로만 ActiveX를 다룬다. MSTSCLib를 호출하는 곳은 `RdpAxControl`과 `RdpSettingsApplier`뿐이고, RdpSession이 모든 호출을 UI 스레드에서 감싸고 로그를 남긴다. 단위 테스트는 가짜 `IRdpControl`로 상태 머신을 검증한다.

### 1.2 CLSID 폴백 (이 PC 기준)

| 순서 | CoClass | CLSID | 기본 인터페이스 |
| --- | --- | --- | --- |
| 1 | MsRdpClient12NotSafeForScripting | {3F859AA3-C2D4-4FAA-B0E4-FD0C9C4E5E3A} | IMsRdpClient10 |
| 2 | MsRdpClient11NotSafeForScripting | {1DF7C823-B2D4-4B54-975A-F2AC5D7CF8B8} | IMsRdpClient10 |
| 3 | MsRdpClient10NotSafeForScripting | {A0C63C30-F08D-4AB4-907C-34905D770C7D} | IMsRdpClient10 |
| 4 | MsRdpClient9NotSafeForScripting | {8B918B82-7985-4C24-89DF-C33AD2BBFBCD} | IMsRdpClient9 |

- 반드시 *NotSafeForScripting* 클래스를 쓴다. 스크립팅 안전 클래스는 암호나 리디렉션 같은 속성 일부가 제한된다.
- 생성에 실패하면(클래스 미등록 등) 다음 CLSID를 시도한다. 어떤 CLSID로 생성됐는지 로그에 남긴다.
- 확인됨(2026-12-18):
  - 실패는 `AxHost` 생성자가 아니라 **핸들 생성 시점**(CreateControl 또는 Handle 접근)에 `COMException`으로 난다. 그래서 핸들 생성까지 try 안에서 하고, 실패하면 패널에서 제거·Dispose한 뒤 다음 클래스를 시도한다.
  - **MsRdpClient12NotSafeForScripting은 등록되어 있지만 `CLASS_E_CLASSNOTAVAILABLE`(0x80040111)로 실패한다.** 이 PC에서는 **MsRdpClient11NotSafeForScripting**으로 생성된다. 미등록 CLSID는 `REGDB_E_CLASSNOTREG`(0x80040154)다.

### 1.3 설정 접근 경로 (IMsRdpClient9 기준)

| 접근 | 타입 | 주요 멤버 |
| --- | --- | --- |
| 클라이언트 | IMsRdpClient9 | Server, UserName, Domain, DesktopWidth, DesktopHeight, ColorDepth, FullScreen, FullScreenTitle, Connected(short), Connect(), Disconnect(), RequestClose(), GetErrorDescription(), ExtendedDisconnectReason, Reconnect(w,h), UpdateSessionDisplaySettings(7개 인자), SyncSessionDisplaySettings() |
| `AdvancedSettings9` | IMsRdpClientAdvancedSettings8 | RDPPort, ClearTextPassword(쓰기 전용), SmartSizing, RedirectDrives/Printers/Ports/SmartCards/Clipboard/POSDevices, AudioRedirectionMode, AudioCaptureRedirectionMode, AudioQualityMode, PerformanceFlags, BitmapPersistence, Compress, EnableAutoReconnect, MaxReconnectAttempts, AuthenticationLevel, EnableCredSspSupport, NegotiateSecurityLayer, ConnectToAdministerServer, NetworkConnectionType, BandwidthDetection, DisplayConnectionBar, PinConnectionBar, ConnectionBarShowMinimizeButton/RestoreButton/PinButton, GrabFocusOnConnect, HotKeyFullScreen, HotKeyFocusReleaseLeft/Right, ContainerHandledFullScreen, LoadBalanceInfo, RelativeMouseMode |
| `SecuredSettings3` | IMsRdpClientSecuredSettings2 | KeyboardHookMode, AudioRedirectionMode, StartProgram, WorkDir |
| `TransportSettings4` | IMsRdpClientTransportSettings4 | GatewayHostname, GatewayUsageMethod, GatewayProfileUsageMethod, GatewayCredsSource, GatewayCredSharing, GatewayUsername, GatewayDomain, GatewayPassword(쓰기 전용) |
| `(IMsRdpClientNonScriptable5)GetOcx()` (IUnknown) | NonScriptable 3–8 | SendKeys, PromptForCredentials, AllowPromptingForCredentials, UseMultimon, RemoteMonitorCount, RedirectDynamicDrives, RedirectDynamicDevices, DriveCollection, DeviceCollection, CameraRedirConfigCollection(7), DisableConnectionBar, ConnectionBarText, ShowRedirectionWarningDialog, WarnAboutClipboardRedirection, WarnAboutPrinterRedirection, WarnAboutSendingCredentials |
| `(IMsRdpExtendedSettings)GetOcx()` | IMsRdpExtendedSettings | 문자열 키를 받는 `Property`. C#에서는 `get_Property(name)` / `set_Property(name, ref value)`로 호출한다. 키 목록은 [Microsoft Learn: IMsRdpExtendedSettings::Property](https://learn.microsoft.com/windows/win32/termserv/imsrdpextendedsettings-property)(2026-04-14 갱신본 확인) |

- tlbimp 인터롭은 상속 멤버를 파생 인터페이스에 모두 펼쳐 둔다. 따라서 `AdvancedSettings9` 하나로 하위 버전 AdvancedSettings의 멤버까지 접근할 수 있다(덤프의 '기반(추정)' 참고).
- `SecuredSettings3.AudioRedirectionMode`와 `AdvancedSettings9.AudioRedirectionMode`는 같은 값이다(한쪽을 바꾸면 다른 쪽도 바뀐다, 2026-12-18).
- ExtendedSettings 확인됨(2026-12-18):
  - `DesktopScaleFactor`, `DeviceScaleFactor`: 읽기·쓰기 가능(VT_UI4, 기본 0). 실제 배율 반영은 실 서버 확인 필요.
  - `AllowAxToContainerEvents`, `RedirectionWarningDialogVersion`, `RedirectedAuthentication`, `RestrictedLogon`, `EnableHardwareMode`: **쓰기 전용**이다. 읽으면 `E_UNEXPECTED`(0x8000FFFF).
  - 모르는 키는 읽기·쓰기 모두 `E_UNEXPECTED`다.

## 2. 수명 주기

1. 세션을 만들 때(`RdpSessionFactory.Create`) RdpHostPanel을 만든다. App은 이것을 WindowsFormsHost.Child로 둔다. 이 패널은 세션이 끝날 때까지 유지한다.
2. 연결할 때:
   - RdpAxHost를 만들어 `RdpHostPanel.Controls.Add`(Dock=Fill)로 붙인다.
   - 패널 핸들을 먼저 확보하고(`panel.Handle`), `CreateControl()` 뒤에도 핸들이 없으면 `Handle`을 읽어 강제로 만든다.
   - 확인됨(2026-12-18, V7 WinForms 수준): **`CreateControl()`은 보이지 않는 컨트롤에서 아무것도 하지 않는다.** 한 번도 표시되지 않은 폼의 패널과 부모가 없는 패널(WinForms 파킹 창)에서 `Handle`을 강제로 만들면 ActiveX가 생성되고 연결·이벤트가 정상이다. WPF의 Collapsed WindowsFormsHost 안에서의 동작은 4단계 UI 테스트로 확인한다.
3. 설정을 적용한다(§3). 그다음 `Connect()`를 호출한다.
   - 측정(2026-12-18): 프로세스에서 **첫 `Connect()` 호출은 UI 스레드를 0.8–2초 막는다**(mstscax 초기화). 이후 연결은 35–70ms, ActiveX 생성은 첫 회 약 60ms, 이후 약 13ms다.
4. 이벤트에 따라 상태를 바꾼다(§4).
5. 종료(`CloseAsync`). 근거(2026-12-19 확인): Learn [RequestClose](https://learn.microsoft.com/windows/win32/termserv/imsrdpclient-requestclose), [ControlCloseStatus](https://learn.microsoft.com/windows/win32/termserv/controlclosestatus), [OnConfirmClose](https://learn.microsoft.com/windows/win32/termserv/imstscaxevents-onconfirmclose), [Disconnect](https://learn.microsoft.com/windows/win32/termserv/imstscax-disconnect), MS-RDPBCGR [1.3.1.4.1 User-Initiated on Client](https://learn.microsoft.com/openspecs/windows_protocols/ms-rdpbcgr/27915739-8f77-487e-9927-55008af7fd68)·[3.2.5.4.2](https://learn.microsoft.com/openspecs/windows_protocols/ms-rdpbcgr/3a6c7d80-62b1-4ca6-b2c2-410e61990041)
   - `RequestClose()`를 호출한다. 컨트롤은 서버에 종료 요청(Shutdown Request PDU)을 보낸다. 로그인한 사용자가 있으면 서버가 거절하고 컨트롤이 컨테이너에 묻는다(OnConfirmClose). 로그인한 사용자가 없으면 서버가 바로 연결을 닫는다(MS-RDPBCGR 1.3.1.4.1).
   - `controlCloseCanProceed`면 `Disconnect()`를 호출한다.
   - `controlCloseWaitForEvents`면 OnDisconnected 또는 OnConfirmClose를 기다린다(ControlCloseStatus 문서).
   - **OnConfirmClose에 allowClose=true를 돌려주면 컨트롤이 스스로 연결을 끊는다.** MCS Disconnect Provider Ultimatum PDU를 보내고 연결을 닫는다(MS-RDPBCGR 3.2.5.4.2). App이 이미 사용자 확인을 받았으므로 true를 돌려준다. `Disconnect()`는 부르지 않는다. 세션은 Disconnecting으로 바꾸고 OnDisconnected를 기다린다.
     - 실 서버 관찰(2026-12-19, 원격 Windows 10, 로그인한 세션을 앱 종료로 닫음, 클라이언트 mstscax 10.0.26100.10248): 이전 구현은 OnConfirmClose 직후 `Disconnect()`를 불렀고 **E_FAIL(0x80004005)** 을 받았다. 이것을 '연결 없음'으로 처리해, OnDisconnected를 받기 전에 상태를 Disconnected로 바꾸고 ActiveX를 해제했다(로그에 `disconnected: reason` 줄이 없음). 그러면 끊김 사유가 사라지고, 서버에서는 정상 종료가 아니라 끊김으로 보일 수 있다.
     - `RdpSession.ConfirmedCloseGrace`(2초) 안에 OnDisconnected가 오지 않으면 `Connected`를 본다. 아직 연결을 보고하면(0이 아님, 또는 읽기 실패) 끊김이 시작되지 않은 것으로 보고 그때 `Disconnect()`를 호출한다. 0이면 호출하지 않는다. 이 `Disconnect()`가 실패해도 닫기를 끝내지 않는다. 그 뒤로는 OnDisconnected 또는 닫기 제한 시간이 닫기를 끝낸다.
     - 실 서버 재확인 필요: OnConfirmClose 뒤에 OnDisconnected가 오는지, 사유·확장 사유, 걸린 시간, 그 사이의 `Connected` 값. 세션 로그(`closing, RequestClose returned … (Connected …)`, `close confirmed`, `disconnected: reason …`)와 `RdpRealServerTests`(닫기가 OnDisconnected로 끝났는지 단언하고 닫기 로그를 출력한다)로 확인한다.
   - 확인됨(2026-12-18): **연결 중(로그인 전)에는 `RequestClose()`가 `controlCloseWaitForEvents`를 돌려주지만 OnConfirmClose는 오지 않는다.** 그래서 로그인 전(Connecting·LoggingOn)이면 상태와 관계없이 바로 `Disconnect()`를 호출한다. 그러면 `OnDisconnected(1)`(확장 사유 0)이 온다. 연결 전에는 `controlCloseCanProceed`다. LoggingOn(원격 로그온 화면)에서의 `RequestClose()` 결과는 실 서버 확인 필요(어느 쪽이든 바로 끊는다).
   - `Disconnect()`가 실패했을 때(2026-12-19 수정): 문서는 연결되어 있지 않을 때 실패한다고 한다. 하지만 컨트롤이 이미 스스로 끊는 중일 때도 E_FAIL이다(위 관찰). 그래서 실패 직후 `Connected`를 읽는다.
     - 0(또는 읽기 실패): 연결이 없다. OnDisconnected도 오지 않으므로 바로 끝낸다(LocalUser). 연결 전 `Disconnect()`가 이 경우다(E_FAIL, 2026-12-18).
     - 0이 아님: 아직 끊는 중이다. Disconnecting을 유지하고 OnDisconnected를 기다린다. 사유는 그 이벤트의 값을 쓴다. 닫는 중이면 닫기 제한 시간까지, 아니면 `RdpSession.DisconnectFailureGrace`(2초)까지 기다린다. 그때까지 오지 않으면 LocalUser로 끝낸다.
   - OnDisconnected를 받은 뒤 정리한다. 어느 경로든 사유(`LastDisconnect`)와 `disconnected: reason …` 로그가 남은 다음에 해제한다. 제한 시간(기본은 App이 정함, 권장 5초) 안에 오지 않으면 경고 로그를 남기고 강제로 정리한다.
   - (리뷰 수정, 2026-12-18) 제한 시간이 지났는데 **컨트롤이 아직 연결되어 있으면** 연결된 ActiveX를 그대로 해제하지 않는다. 먼저 `Disconnect()`를 호출하고 `RdpSession.CloseDisconnectGrace`(2초) 더 기다린 뒤 정리한다. 확인 대기(OnConfirmClose)가 오지 않은 경우가 대표적이다. 이 `Disconnect()`가 실패해도 컨트롤이 아직 연결을 보고하면 2초를 다 기다린다(2026-12-19). 가장 오래 걸리는 경우는 그대로 제한 시간 + 2초다.
     - 연결 여부는 `IMsTscAx.Connected`(short, 읽기 전용)로 본다: 0 연결 안 됨, 1 연결됨, 2 연결하는 중([Learn](https://learn.microsoft.com/windows/win32/termserv/imstscax-connected), 2026-12-18 확인). 0이 아니면 연결된 것으로 본다. 읽기에 실패하면 세션 상태로 판단한다(아직 Disconnect 전이면 연결됨).
     - 확인됨(2026-12-18, mstscax 10.0.26100.10248): `Connect()` 직후 2, DNS 실패(OnDisconnected 260) 뒤 0이다(스모크 `ConnectionStateAndMonitor_ReadFromTheRealControl`). 로그인한 연결에서 1이 되는지와 `Disconnect()` 직후의 값은 실 서버 확인 필요(닫기 로그와 `RdpRealServerTests` 출력에 남긴다).
6. 정리: 싱크 해제 → 패널에서 제거 → `Dispose()` 순서로, UI 스레드에서 한다. ActiveX 이벤트 콜백 안에서는 정리하지 않고 메시지 큐에 넣어 콜백이 끝난 뒤 한다.

재연결:

- 확인됨(2026-12-18): DNS 실패로 끊긴 **같은 인스턴스에 `Connect()`를 다시 호출할 수 있다**(OnConnecting → OnDisconnected가 다시 온다). 그래서 `Reconnect()`는 기존 RdpAxHost를 재사용하고, `Connect()`가 실패하면 한 번만 새 인스턴스로 다시 시도한다. 실제 로그인했던 세션이 끊긴 뒤의 재사용은 실 서버 확인 필요.
- `OnFatalError` 이후에는 반드시 RdpAxHost를 새로 만든다. 확인됨(2026-12-18): **같은 RdpHostPanel 안에서 RdpAxHost를 Dispose하고 새로 만들기를 반복해도 된다**(패널 핸들은 유지된다).
- ActiveX 이벤트 핸들러(예: StateChanged) 안에서 호출한 명령(Connect·Reconnect·Disconnect·CloseAsync 등)은 콜백이 끝난 뒤 실행한다(재진입 방지).

## 3. 설정 적용 순서 (Connect 전)

1. `Server`, `AdvancedSettings9.RDPPort` — 실패하면 연결하지 않는다(필수).
2. `UserName`, `Domain`, `AdvancedSettings9.ClearTextPassword`. 암호는 연결 직전에 복호화해 설정하고, 계획(plan)에서도 즉시 지운다. 복호화에 실패하면(다른 사용자·PC) 암호를 넣지 않고 Windows가 묻게 한다(`AllowPromptingForCredentials`=true).
3. `DesktopWidth`/`DesktopHeight`를 호스트 패널의 **물리 픽셀** 크기로 설정한다. `ColorDepth`, `SmartSizing`도 설정한다.
   - 확인됨(2026-12-18): 너비는 **짝수, 200–8192**, 높이는 200–8192로 맞춘다(MS-RDPEDISP 2.2.2.2.1 DISPLAYCONTROL_MONITOR_LAYOUT). 속성 자체는 홀수(1023)와 199도 받아들이고 8192 초과만 8192로 자른다. 한쪽이 0이면 컨트롤 크기를 쓴다.
4. DPI: IMsRdpExtendedSettings의 DesktopScaleFactor/DeviceScaleFactor(VT_UI4)를 모니터 배율에서 계산해 설정한다(§5).
5. 리디렉션·오디오·키보드(`SecuredSettings3.KeyboardHookMode` 등). 드라이브 '전체'는 .rdp `drivestoredirect:s:*`와 같게 `RedirectDrives`와 `NonScriptable.RedirectDynamicDrives`(나중에 연결하는 드라이브)를 함께 켠다.
6. 성능: `NetworkConnectionType`, `BandwidthDetection`, `PerformanceFlags`, `BitmapPersistence`.
   - 자동 감지는 `NetworkConnectionType = 7` + `BandwidthDetection = true`다. 7은 Learn 문서 표(1–6)에는 없지만 컨트롤 기본값이고 설정도 성공한다(2026-12-18).
   - `BandwidthDetection`은 연결 전에 **쓰기는 되지만 읽기는 0x8345000A로 실패**한다(2026-12-18).
7. 보안: `AuthenticationLevel`, `EnableCredSspSupport`, `ConnectToAdministerServer`
8. 게이트웨이: `TransportSettings4.*`. 게이트웨이를 쓰지 않으면(모델 None) 건드리지 않는다(컨트롤 기본값: GatewayUsageMethod 0, ProfileUsageMethod 0, CredsSource 4, CredSharing 1). MVP에서는 매퍼만 있다(UI는 M5).
9. 동작:
   - `EnableAutoReconnect`, `MaxReconnectAttempts`(0–200. 초과하면 E_INVALIDARG)
   - `GrabFocusOnConnect`=**false**(§7, 2026-12-18 리뷰 수정), `HotKeyFocusReleaseLeft/Right`(VK_LEFT/VK_RIGHT), **ExtendedSettings `AllowAxToContainerEvents`=true**(§7)
   - `DisplayConnectionBar`, `PinConnectionBar`, `ConnectionBarShowMinimize/RestoreButton`(mstsc 기본값 고정, 연결별 설정은 RD-D06), `ContainerHandledFullScreen`=0, `FullScreenTitle`(연결 이름)
10. 리디렉션 경고 대화상자: `NonScriptable.ShowRedirectionWarningDialog`=false로 명시한다. mstsc에 컴퓨터 이름을 직접 입력해 연결할 때처럼 경고를 띄우지 않는다.
    - 확인됨(2026-12-18): 컨트롤 기본값은 ShowRedirectionWarningDialog=False, WarnAboutSendingCredentials/ClipboardRedirection/PrinterRedirection/DirectXRedirection=True다. Warn* 값은 경고 대화상자를 띄울 때만 쓰이고, 2026년 4월 보안 업데이트 이후의 새 대화상자(ExtendedSettings `RedirectionWarningDialogVersion` 기본 2)에서는 무시된다(Learn 문서). P0 리디렉션을 모두 켜고 연결해도 연결 전 대화상자가 뜨지 않았다(스모크 테스트).

컨트롤 기본값(관찰, 2026-12-18)은 mstsc 기본 동작과 다르다. 그래서 모든 P0 값을 명시적으로 설정한다.

| 속성 | 컨트롤 기본값 | RemoteView 기본(= mstsc) |
| --- | --- | --- |
| ColorDepth | 16 | 32 |
| AuthenticationLevel | 0 (경고 없이 연결) | 2 (경고) |
| EnableCredSspSupport | False | True (NLA) |
| RedirectPrinters / RedirectSmartCards | False / False | True / True |
| MaxReconnectAttempts | 5 | 20 |
| RedirectClipboard, KeyboardHookMode, Sec.AudioRedirectionMode | True, 2, 0 | 같음 |
| NetworkConnectionType, BitmapPersistence, EnableAutoReconnect | 7, 1, True | 같음 |
| HotKeyFocusReleaseLeft/Right | 37/39 | 같음 |
| GrabFocusOnConnect | True | **False** (§7: 숨은 세션이 포커스를 빼앗지 않게. mstsc와 다르다) |
| PromptForCredentials / AllowPromptingForCredentials | False / True | 모드에 따라(§3-2) |

PerformanceFlags 비트(TS_PERF_*)는 [Microsoft Learn: PerformanceFlags](https://learn.microsoft.com/windows/win32/termserv/imsrdpclientadvancedsettings-performanceflags)로 확인했다(2026-12-18). 모델에 개별 시각 효과 필드가 생기기 전(RD-E02, M5)까지는 연결 유형별 mstsc 경험 탭 프리셋을 쓴다(`RdpSettingsMapper.PerformanceFlags`, mstsc와 비교 확인 필요).

| 비트 | 의미 |
| --- | --- |
| 0x1 | 바탕화면 배경 끄기 |
| 0x2 | 창을 끄는 동안 내용 표시 끄기 |
| 0x4 | 메뉴 애니메이션 끄기 |
| 0x8 | 테마 끄기 |
| 0x10 | 향상된 그래픽 켜기 |
| 0x20 | 커서 그림자 끄기 |
| 0x40 | 커서 깜빡임 설정 끄기 |
| 0x80 | 글꼴 다듬기 켜기 |
| 0x100 | 데스크톱 컴퍼지션 켜기 |

## 4. 이벤트 처리 (IMsTscAxEvents)

| 이벤트 | 처리 |
| --- | --- |
| OnConnecting | 상태를 Connecting으로 |
| OnConnected | 전송 계층만 연결된 상태다(로그인 전). Connecting이면 상태를 **LoggingOn**으로 바꾼다(2026-12-18 리뷰 수정). 원격 로그온 화면(NLA를 쓰지 않는 연결, 로그온 배너, 암호 변경)이 이때부터 보이므로 App은 원격 화면을 보여 주고 키보드 입력·Ctrl+Alt+Del을 받게 한다. 다른 상태(크기 재연결·자동 재연결 중)에서는 상태를 바꾸지 않는다 |
| OnLoginComplete | 상태를 Connected로 바꾼다. **Connecting·LoggingOn·Reconnecting에서만** 바꾸고(2026-12-18 재리뷰 수정), 동적 해상도를 켜고 연결 시간을 재기 시작한다. Connected에서 오면 크기 재연결(`Reconnect(w, h)`)이 끝난 것이므로 그사이 들어온 크기만 맞춘다. 그 밖의 상태(Idle·Disconnecting·Disconnected·Error — 늦게 도착한 이벤트)에서는 로그만 남기고 상태를 바꾸지 않는다 |
| OnDisconnected(discReason) | `ExtendedDisconnectReason`과 `GetErrorDescription(discReason, ext)`로 DisconnectInfo를 만든다. 1·2·3(로컬 사용자, 원격 사용자, 서버에 의한 종료)은 오류가 아니다(Disconnected), 나머지는 Error |
| OnFatalError(errorCode) | Error 상태(복구 불가)로. 다음 연결에는 새 RdpAxHost를 쓴다 |
| OnAutoReconnecting2(reason, networkAvailable, attempt, max) | Reconnecting(attempt/max). 이전 이벤트 OnAutoReconnecting은 out 값만 '자동 계속'으로 채운다 |
| OnAutoReconnected | Connected |
| OnLogonError, OnWarning | 로그를 남긴다 |
| OnRequestGoFullScreen, OnRequestLeaveFullScreen, OnEnterFullScreenMode, OnLeaveFullScreenMode | 전체 화면 상태를 맞춘다. 들어가면 동적 해상도일 때 원격 해상도를 그 모니터에 맞춘다(§6). 해제되면 원래 패널로 돌아가 포커스를 주고 해상도를 한 번 맞춘다. OnRequest*는 ContainerHandledFullScreen=0이면 오지 않는다 |
| OnRequestContainerMinimize | 메인 창을 최소화한다(MinimizeRequested, 콜백이 끝난 뒤 Post) |
| OnFocusReleased(direction) | WPF로 포커스를 옮긴다(FocusReleased, 콜백이 끝난 뒤 Post). §7의 AllowAxToContainerEvents가 필요하다 |
| OnConfirmClose(out allowClose) | 종료 흐름(§2-5). true를 돌려준다. 닫는 중이면 Disconnecting으로 바꾸고 OnDisconnected를 기다린다(컨트롤이 스스로 끊는다). `Disconnect()`는 2초 안에 이벤트가 없고 컨트롤이 아직 연결을 보고할 때만 부른다(2026-12-19 실 서버 관찰로 수정). 닫는 중이 아니면 true만 돌려준다 |
| OnRemoteDesktopSizeChange(w, h) | 세션 정보를 갱신한다. 연결을 시작할 때 요청한 크기로 한 번 온다(2026-12-18) |
| OnNetworkStatusChanged(quality, bandwidth, rtt) | (P2) 지금은 디버그 로그만 |
| OnAuthenticationWarningDisplayed/Dismissed | 로그. 인증서 경고가 떠 있는 동안에는 연결 시간 초과 판단을 보류한다(시간 초과 로직이 생길 때) |

- 이벤트는 UI 스레드에서 들어온다. 핸들러의 예외가 COM으로 새지 않도록 모든 핸들러를 try/catch로 감싸고 로그를 남긴다.
- .NET 이벤트(`StateChanged` 등)를 내는 규칙(2026-12-18 리뷰 수정). 구독자(App)의 예외나 재진입이 상태 머신을 반쯤 멈춘 채로 두지 않게 하기 위해서다.
  1. 상태와 후처리를 먼저 끝내고 이벤트는 마지막에 낸다. 후처리는 닫기 마무리 예약, 재연결 예약, 해상도 갱신 예약, `CloseAsync` 완료, 연결 정보 정리다. `Disconnect()` 호출도 Disconnecting을 알리기 전에 한다.
  2. 구독자마다 try/catch로 격리하고 실패는 Error 로그(`… subscriber failed`)로 남긴다. 한 구독자의 예외가 다른 구독자, 상태 머신, 호출자에게 번지지 않는다.
  3. `FocusReleased`·`MinimizeRequested`는 ActiveX 콜백 안에서 내지 않고 UI 스레드에 Post한다. 핸들러가 포커스를 옮기거나 창을 최소화하는 동안 ActiveX가 자기 입력 처리를 먼저 끝내게 한다. 세션이 그 사이 Dispose되면 내지 않는다.
  4. 콜백 안에서 구독자가 부른 명령(Connect·Reconnect·Disconnect·CloseAsync 등)은 지금처럼 콜백이 끝난 뒤 실행한다(§2 재연결).
- 끊김 사유 코드는 [Microsoft Learn: IMsTscAxEvents::OnDisconnected](https://learn.microsoft.com/windows/win32/termserv/imstscaxevents-ondisconnected) 표를 따른다. 분류는 `DisconnectClassifier`(1 LocalUser, 2 RemoteUser, 3 Server(확장 11·12는 RemoteUser), 네트워크 12종 Network, SSL_ERR_*(하위 바이트 0x07) Authentication, 라이선스 Server, 그 밖 Unknown, 확장 사유가 있으면 확장 사유 우선)다.
- 사용자에게 보여 주는 문구는 `GetErrorDescription`이 돌려주는 OS 지역화 문구를 우선 쓴다. 확인됨(2026-12-18):
  - DNS 실패(`rv-smoke.invalid`): **이벤트 순서 OnRemoteDesktopSizeChange → OnConnecting → OnDisconnected(260)**, ExtendedDisconnectReason 0, 문구 "원격 데스크톱에서 "rv-smoke.invalid" 컴퓨터를 찾을 수 없습니다. …". `Connect()` 반환 후 약 30ms 안에 온다.
  - **정상 종료 코드에는 쓸 만한 문구가 없다.** `GetErrorDescription(1, 0)`, `(2, 0)`, `(2, 11)`, `(2, 12)`는 일반 문구 "내부 오류가 발생했습니다."(= `GetErrorDescription(0, 0)`)를 돌려준다. 그래서 정상 종료(1·2·3)에서 문구가 이 일반 문구와 같으면 Description을 비운다. App은 Kind로 한 줄 요약을 만든다.
  - 2055(로그온 실패), 6151은 **빈 문자열**을 돌려준다. 그 밖의 코드별 문구는 M0-results.md에 있다.
  - 게이트웨이 '자동 감지'로 연결하면 사유가 0x3000008(문구 "원격 리소스에 연결하는 동안 문제가 발생했습니다…")로 바뀐다. 게이트웨이 사유 체계는 M5에서 정리한다(지금은 Unknown).

## 5. 동적 해상도 (SS-06)

- `OnLoginComplete` 이후에만 동작한다. 확인됨(2026-12-18): 로그인 전에는 `UpdateSessionDisplaySettings`와 `SyncSessionDisplaySettings`가 `E_UNEXPECTED`, `Reconnect(w, h)`가 `controlReconnectBlocked`를 돌려준다. 그래서 연결 중(Connecting·LoggingOn)에 들어온 크기는 저장했다가 로그인 직후 한 번 적용한다.
- 호스트 크기가 바뀌면 300ms 디바운스 뒤 물리 픽셀 크기를 계산해 `UpdateSessionDisplaySettings(w, h, physW, physH, 0, desktopScale, deviceScale)`를 호출한다.
  - 크기: 너비 짝수 200–8192, 높이 200–8192(MS-RDPEDISP).
  - physical 크기(mm) = 픽셀 × 25.4 / (96 × 배율/100). 10–10000mm를 벗어나면 서버가 무시하므로 0을 보낸다.
  - 방향은 0(가로).
- 실패하면 `Reconnect(w, h)`를 시도한다(`controlReconnectStarted`인지 확인). 재연결이 끝날 때(OnLoginComplete)까지 다음 크기는 기다린다. 그래도 안 되면 그 세션 동안 `SmartSizing`으로 대체한다. 한 번 실패한 단계로는 돌아가지 않는다.
- 최소화되었거나 숨겨진(크기 0) 상태에서는 갱신하지 않는다. 다시 보일 때 App이 UpdateDisplay를 호출하면 한 번 갱신한다.
- 배율: 모니터 DPI 96/120/144/168/192는 DesktopScaleFactor 100/125/150/175/200에 대응한다(100–500으로 제한). DeviceScaleFactor는 100/140/180 중 DesktopScaleFactor를 넘지 않는 가장 큰 값이다(125→100, 150·175→140, 200 이상→180). DeviceScaleFactor가 이 세 값이 아니면 서버가 DesktopScaleFactor도 무시한다(MS-RDPEDISP).
- **M0 검증(실 서버)**: 서버가 S_OK를 돌려주고 해상도를 바꾸지 않는 경우(구형 서버)의 감지, `Reconnect(w, h)` 중 이벤트 순서, 호출 빈도 제한, 배율 반영.

## 6. 전체 화면 (SS-08, SS-09)

- `FullScreen = true`로 설정하면 ActiveX가 자체 전체 화면 창으로 바꾸고 연결 바를 보여 준다(`DisplayConnectionBar`, `PinConnectionBar`, `ConnectionBarShow*Button`).
  - 확인됨(2026-12-18): 연결되지 않은 상태에서 `FullScreen = true`는 무시된다(False 유지). 그래서 Connected에서만 호출한다. IsFullScreen은 OnEnter/OnLeaveFullScreenMode로 바꾼다.
- 진입(`OnEnterFullScreenMode`, 2026-12-18 리뷰 수정): 크기 변경 방식이 동적 해상도면 원격 해상도를 **그 모니터의 물리 크기와 배율**로 맞춘다. 그러지 않으면 패널 크기의 원격 화면이 모니터 가운데에 검은 여백과 함께 보인다.
  - 모니터는 `Screen.FromControl(호스트 패널)`, 배율은 패널의 `DeviceDpi`(Per-Monitor V2에서 그 창이 있는 모니터의 DPI)로 구한다(`IRdpControl.GetMonitorDisplay`). Per-Monitor V2 프로세스에서 `Screen.Bounds`는 물리 픽셀이다. ActiveX가 같은 모니터에 전체 화면 창을 띄운다고 가정한다(실 서버 확인: QA-08).
  - 로컬 확인(2026-12-18): 이 PC(모니터 1대, 1920×1080, 100%)에서 실제 컨트롤의 `GetMonitorDisplay`가 1920×1080·100%를 돌려준다(스모크). 150% 배율, 다중 모니터, 창이 두 모니터에 걸친 경우는 QA-08·QA-17로 확인한다.
  - 콜백이 끝난 뒤(Post) §5와 같은 경로(UpdateSessionDisplaySettings → Reconnect(w, h) → SmartSizing)로 한 번 적용한다. 전체 화면인 동안 들어오는 패널 크기(`UpdateDisplay`)는 저장만 하고 원격 해상도는 모니터 크기를 유지한다. Connected가 아니면(로그온 화면에서 Ctrl+Alt+Break) 로그인 직후 적용한다.
  - 모니터 정보를 얻지 못하면 해상도를 바꾸지 않는다(경고 로그). 확대/축소·그대로 두기 방식에서는 바꾸지 않는다.
- 연결 바의 복원 버튼이나 Ctrl+Alt+Break로 해제하면 `OnLeaveFullScreenMode`가 온다. 원래 패널로 돌아왔는지 확인하고 동적 해상도를 한 번 갱신한다(마지막으로 받은 패널 크기로).
- 다중 모니터는 `UseMultimon`(NonScriptable5)을 연결 전에 설정해야 하며, 전체 화면에서만 의미가 있다 **(M0 검증)**.
- `ContainerHandledFullScreen = 0`으로 둔다. 전체 화면은 ActiveX가 처리한다.

## 7. 키보드·포커스

- `SecuredSettings3.KeyboardHookMode`: 0은 로컬, 1은 원격, 2는 전체 화면에서만(mstsc 기본)이다.
- `HotKeyFocusReleaseLeft/Right`(기본 Ctrl+Alt+← / →)를 누르면 `OnFocusReleased`가 온다.
- **Windows 11 22H2부터는 ExtendedSettings `AllowAxToContainerEvents`의 기본값이 false라서 Ctrl+Alt+화살표가 원격으로 전달되고 OnFocusReleased가 오지 않는다**([Learn 문서](https://learn.microsoft.com/windows/win32/termserv/imsrdpextendedsettings-property)). 그래서 연결 전에 true로 설정한다(쓰기 전용, 설정 성공 확인 2026-12-18). 원격에서 Ctrl+Alt+화살표를 쓸 수 없게 되는 대신 포커스 해제가 동작한다. 실제 동작은 실 서버 확인 필요(V9).
- `GrabFocusOnConnect = false`로 둔다(2026-12-18 리뷰 수정. 컨트롤 기본값은 true). true면 연결될 때 ActiveX가 스스로 포커스를 가져가서, 숨겨진 탭이나 다른 패널의 세션이 연결을 마칠 때 사용자가 입력하던 곳(다른 세션, 모달)의 포커스를 빼앗는다.
  - 포커스는 App이 **활성 세션에만** 준다(`FocusSession` → RdpAxHost.Focus): 탭을 활성화하거나 모달이 닫힌 뒤, 그리고 활성 세션이 LoggingOn·Connected가 됐을 때(메인 창이 활성일 때만). `FocusSession`은 상태와 관계없이 컨트롤이 있으면 동작한다.
  - 실제로 연결 직후 포커스가 원격으로 가는지는 실 서버 확인 필요(QA-24, QA-23).
- WindowsFormsHost가 포커스를 가진 동안 WPF InputBinding이 동작하지 않는 것은 정상이다.
- Ctrl+Alt+Del은 로컬 OS가 가로챈다. 다음 중 실제로 동작하는 방식을 고른다 **(M0 검증)**:
  - (a) `IMsRdpClientNonScriptable.SendKeys`로 스캔 코드를 보낸다. **구현됨**: 포커스를 준 뒤 Ctrl(0x1D)·Alt(0x38)·Del(0x53) 누름/뗌 6개를 보낸다. 인터롭이 배열 인자를 `ref bool`/`ref int`로 선언해서 VARIANT_BOOL 배열은 첫 요소만 전달되므로 **키를 한 번에 하나씩** 보낸다. 연결 전 호출은 E_FAIL(2026-12-18). 원격 전달 여부는 실 서버 확인 필요(V10).
    - Connected와 **LoggingOn**에서 보낸다(2026-12-18 리뷰 수정). 로그온 배너가 "Ctrl+Alt+Del을 누르세요"를 요구하거나 원격 로그온 화면에서 암호를 바꿀 때 필요하다. LoggingOn에서의 전달도 실 서버 확인 필요(QA-23).
  - (b) Ctrl+Alt+End를 쓰도록 사용자에게 안내한다.

## 8. WPF 통합 주의

- AllowsTransparency=True 창에는 WindowsFormsHost를 넣지 않는다. 렌더링되지 않는다.
- WindowsFormsHost를 시각적 트리에서 빼면 HwndHost가 HWND를 임시 부모로 옮긴다. 그래서 탭 전환에 트리 제거/추가를 쓰지 말고 Visibility를 쓴다.
- 호스트 체인에서 WinForms `RecreateHandle()`을 일으키는 속성(RightToLeft 등)을 바꾸지 않는다. 핸들이 재생성되면 ActiveX도 재생성되고 연결이 끊긴다.
- Rdp 프로젝트는 WinForms 전역 using을 끈다. `System.Windows.Forms.ColorDepth`가 Core의 `ColorDepth`와 이름이 겹치기 때문이다.
- 접근성 이름(2026-12-18 리뷰 수정): RdpHostPanel은 UI 문자열을 갖지 않는다(하드코딩한 영어 이름을 지웠다). App이 세션을 만든 뒤 리소스 문자열로 `((IRdpSessionView)session).HostControl.AccessibleName`(필요하면 `AccessibleDescription`)을 설정한다. 예: 연결 이름이 들어간 "원격 화면: web-01". 이 속성은 핸들을 다시 만들지 않는다(단위 테스트 `RdpHostPanelTests`로 확인).
- HostControl을 WindowsFormsHost에 붙이고 레이아웃이 끝난 뒤 `UpdateDisplay`와 `Connect`를 호출하는 것을 권장한다. 붙이기 전에 연결해도 동작하지만(파킹 창), 그때는 설정의 기본 크기(1920x1080)로 연결한 뒤 로그인 후에 맞춘다.
- **M0 검증**: Per-Monitor V2 환경에서 WindowsFormsHost 안 WinForms 컨트롤의 DPI 동작, 그리고 모니터를 옮길 때의 크기 계산.
- **M0 측정**: 세션 하나당 메모리 사용량(NFR-01/02의 근거).

## 9. 오류 처리

- 모든 COM 호출은 `RdpSession` 안에서 감싼다(설정 적용은 `RdpSettingsApplier`가 속성마다 감싼다). 로그에는 HRESULT와 멤버 이름을 남기고, 비밀 값은 남기지 않는다. 사용자에게는 한국어 요약을 보여 준다(App).
- 확인됨(2026-12-18): COM 실패가 항상 `COMException`으로 오지는 않는다. E_INVALIDARG는 `ArgumentException`(MaxReconnectAttempts 500), E_NOTIMPL은 `NotImplementedException`(RedirectDirectX 읽기), 해제된 컨트롤은 `InvalidComObjectException`이다. `ComErrors.IsComFailure`가 이것들을 함께 잡는다. 연결 전 `Disconnect()`는 E_FAIL(0x80004005)이다.
- 속성 설정 실패는 둘로 나눈다. 연결을 막지 않는 것은 경고로, 연결을 막는 것은 오류로 처리한다. 필수 속성(Server, 포트) 설정 실패는 오류다. 모든 P0 값을 바꿔 적용해도 실패가 없었다(스모크 테스트, 2026-12-18).

## 10. 참고 구현

- [royalapplications/royalapps-community-rdp](https://github.com/royalapplications/royalapps-community-rdp) (MIT): 크기 조정(SmartReconnect)과 키보드·포커스 처리를 참고한다. 코드를 빌려 오면 출처를 표기한다. 패키지 자체는 쓰지 않는다(Devolutions.MsRdpEx가 필수 의존이라서 — ADR-0002).
- mRemoteNG (GPL-2.0): 동작만 참고하고 코드는 복사하지 않는다(라이선스).
