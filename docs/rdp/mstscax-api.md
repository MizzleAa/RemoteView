# MSTSCAX API 레퍼런스 (자동 생성)

> **손으로 수정하지 말 것.** `scripts/rdp-typelib.ps1 -Mode Dump` 로 재생성한다.
> 원본: `C:\WINDOWS\System32\mstscax.dll` · 파일 버전 10.0.26100.8875 (WinBuild.160101.0800) · 생성일 2026-12-18
> 용도: RDP 속성/메서드/이벤트 이름과 시그니처의 근거. 문서·코드에 쓰는 ActiveX 멤버는 반드시 이 파일에서 확인한다.

## 레지스트리 ProgID → CLSID (이 PC 기준)

| ProgID | CLSID |
| --- | --- |
| MsTscAx.MsTscAx.1 | {A41A4187-5A86-4E26-B40A-856F9035D9CB} |
| MsTscAx.MsTscAx.2 | {7CACBD7B-0D99-468F-AC33-22E495C0AFE5} |
| MsTscAx.MsTscAx.3 | {3523C2FB-4031-44E4-9A3B-F1E94986EE7F} |
| MsTscAx.MsTscAx.4 | {ACE575FD-1FCF-4074-9401-EBAB990FA9DE} |
| MsTscAx.MsTscAx.5 | {6AE29350-321B-42BE-BBE5-12FB5270C0DE} |
| MsTscAx.MsTscAx.6 | {4EB2F086-C818-447E-B32C-C51CE2B30D31} |
| MsTscAx.MsTscAx.7 | {D2EA46A7-C2BF-426B-AF24-E19C44456399} |
| MsTscAx.MsTscAx.8 | {54D38BF7-B1EF-4479-9674-1BD6EA465258} |
| MsTscAx.MsTscAx.9 | {A3BC03A0-041D-42E3-AD22-882B7865C9C5} |
| MsTscAx.MsTscAx.10 | {8B918B82-7985-4C24-89DF-C33AD2BBFBCD} |
| MsTscAx.MsTscAx.11 | {A0C63C30-F08D-4AB4-907C-34905D770C7D} |
| MsTscAx.MsTscAx.12 | {1DF7C823-B2D4-4B54-975A-F2AC5D7CF8B8} |
| MsTscAx.MsTscAx.13 | {3F859AA3-C2D4-4FAA-B0E4-FD0C9C4E5E3A} |

## CoClass (생성 가능한 ActiveX 클래스)

| 이름 | CLSID | 기본 인터페이스 | 이벤트 소스 |
| --- | --- | --- | --- |
| MsRdpClient10 | {C0EFA91A-EEB7-41C7-97FA-F0ED645EFB24} | IMsRdpClient10 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient10NotSafeForScripting | {A0C63C30-F08D-4AB4-907C-34905D770C7D} | IMsRdpClient10 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient11 | {22A7E88C-5BF5-4DE6-B687-60F7331DF190} | IMsRdpClient10 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient11NotSafeForScripting | {1DF7C823-B2D4-4B54-975A-F2AC5D7CF8B8} | IMsRdpClient10 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient12 | {945EE98E-B376-4EC2-B2E5-64C9410F93B7} | IMsRdpClient10 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient12NotSafeForScripting | {3F859AA3-C2D4-4FAA-B0E4-FD0C9C4E5E3A} | IMsRdpClient10 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient2 | {9059F30F-4EB1-4BD2-9FDC-36F43A218F4A} | IMsRdpClient2 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient2NotSafeForScripting | {3523C2FB-4031-44E4-9A3B-F1E94986EE7F} | IMsRdpClient2 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient2a | {971127BB-259F-48C2-BD75-5F97A3331551} | IMsRdpClient2 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient3 | {7584C670-2274-4EFB-B00B-D6AABA6D3850} | IMsRdpClient3 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient3NotSafeForScripting | {ACE575FD-1FCF-4074-9401-EBAB990FA9DE} | IMsRdpClient3 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient3a | {6A6F4B83-45C5-4CA9-BDD9-0D81C12295E4} | IMsRdpClient3 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient4 | {4EDCB26C-D24C-4E72-AF07-B576699AC0DE} | IMsRdpClient4 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient4NotSafeForScripting | {6AE29350-321B-42BE-BBE5-12FB5270C0DE} | IMsRdpClient4 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient4a | {54CE37E0-9834-41AE-9896-4DAB69DC022B} | IMsRdpClient4 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient5 | {4EB89FF4-7F78-4A0F-8B8D-2BF02E94E4B2} | IMsRdpClient5 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient5NotSafeForScripting | {4EB2F086-C818-447E-B32C-C51CE2B30D31} | IMsRdpClient5 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient6 | {7390F3D8-0439-4C05-91E3-CF5CB290C3D0} | IMsRdpClient6 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient6NotSafeForScripting | {D2EA46A7-C2BF-426B-AF24-E19C44456399} | IMsRdpClient6 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient7 | {A9D7038D-B5ED-472E-9C47-94BEA90A5910} | IMsRdpClient7 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient7NotSafeForScripting | {54D38BF7-B1EF-4479-9674-1BD6EA465258} | IMsRdpClient7 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient8 | {5F681803-2900-4C43-A1CC-CF405404A676} | IMsRdpClient8 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient8NotSafeForScripting | {A3BC03A0-041D-42E3-AD22-882B7865C9C5} | IMsRdpClient8 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient9 | {301B94BA-5D25-4A12-BFFE-3B6E7A616585} | IMsRdpClient9 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient9NotSafeForScripting | {8B918B82-7985-4C24-89DF-C33AD2BBFBCD} | IMsRdpClient9 | MSTSCLib.IMsTscAxEvents |
| MsRdpClient | {791FA017-2DE3-492E-ACC5-53C67A2B94D0} | IMsRdpClient | MSTSCLib.IMsTscAxEvents |
| MsRdpClientNotSafeForScripting | {7CACBD7B-0D99-468F-AC33-22E495C0AFE5} | IMsRdpClient | MSTSCLib.IMsTscAxEvents |
| MsTscAx | {1FB464C8-09BB-4017-A2F5-EB742F04392F} | IMsTscAx | MSTSCLib.IMsTscAxEvents |
| MsTscAxNotSafeForScripting | {A41A4187-5A86-4E26-B40A-856F9035D9CB} | IMsTscAx | MSTSCLib.IMsTscAxEvents |
| RemoteDesktopClient | {EAB16C5D-EED1-4E95-868B-0FBA1B42C092} | IRemoteDesktopClient | MSTSCLib.IRemoteDesktopClientEvents |

## 인터페이스

> 각 인터페이스는 '기반(추정)' 인터페이스 대비 **새로 추가된 멤버만** 나열한다. 전체 멤버는 기반 체인을 따라 합친다.

### IMsRdpCameraRedirConfig

- IID: `{09750604-D625-47C1-9FCD-F09F735705D7}` · 종류: IUnknown

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `string FriendlyName { get; }` | 1 |
| 속성 | `string SymbolicLink { get; }` | 2 |
| 속성 | `string InstanceId { get; }` | 3 |
| 속성 | `string ParentInstanceId { get; }` | 4 |
| 속성 | `bool Redirected { get; set; }` | 5 |
| 속성 | `bool DeviceExists { get; }` | 6 |

### IMsRdpCameraRedirConfigCollection

- IID: `{AE45252B-AAAB-4504-B681-649D6073A37A}` · 종류: IUnknown

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `uint Count { get; }` | 2 |
| 속성 | `IMsRdpCameraRedirConfig ByIndex[uint index] { get; }` | 3 |
| 속성 | `IMsRdpCameraRedirConfig BySymbolicLink[string SymbolicLink] { get; }` | 4 |
| 속성 | `IMsRdpCameraRedirConfig ByInstanceId[string InstanceId] { get; }` | 5 |
| 속성 | `bool RedirectByDefault { get; set; }` | 7 |
| 속성 | `bool EncodeVideo { get; set; }` | 8 |
| 속성 | `CameraRedirEncodingQuality EncodingQuality { get; set; }` | 9 |
| 메서드 | `void Rescan()` |  |
| 메서드 | `void AddConfig(string SymbolicLink, bool fRedirected)` |  |

### IMsRdpClient

- IID: `{92B4A539-7115-4B7C-A5A9-E5D9EFC2780A}` · 종류: dual · 기반(추정): `IMsTscAx`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `int ColorDepth { get; set; }` | 100 |
| 속성 | `IMsRdpClientAdvancedSettings AdvancedSettings2 { get; }` | 101 |
| 속성 | `IMsRdpClientSecuredSettings SecuredSettings2 { get; }` | 102 |
| 속성 | `ExtendedDisconnectReasonCode ExtendedDisconnectReason { get; }` | 103 |
| 속성 | `bool FullScreen { get; set; }` | 104 |
| 메서드 | `void SetVirtualChannelOptions(string chanName, int chanOptions)` | 35 |
| 메서드 | `int GetVirtualChannelOptions(string chanName)` | 36 |
| 메서드 | `ControlCloseStatus RequestClose()` | 37 |

### IMsRdpClient10

- IID: `{7ED92C39-EB38-4927-A70A-708AC5A59321}` · 종류: dual · 기반(추정): `IMsRdpClient9`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `ITSRemoteProgram3 RemoteProgram3 { get; }` | 900 |

### IMsRdpClient2

- IID: `{E7E17DC4-3B71-4BA7-A8E6-281FFADCA28F}` · 종류: dual · 기반(추정): `IMsRdpClient`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `IMsRdpClientAdvancedSettings2 AdvancedSettings3 { get; }` | 200 |
| 속성 | `string ConnectedStatusText { get; set; }` | 201 |

### IMsRdpClient3

- IID: `{91B7CBC5-A72E-4FA0-9300-D647D7E897FF}` · 종류: dual · 기반(추정): `IMsRdpClient2`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `IMsRdpClientAdvancedSettings3 AdvancedSettings4 { get; }` | 300 |

### IMsRdpClient4

- IID: `{095E0738-D97D-488B-B9F6-DD0E8D66C0DE}` · 종류: dual · 기반(추정): `IMsRdpClient3`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `IMsRdpClientAdvancedSettings4 AdvancedSettings5 { get; }` | 400 |

### IMsRdpClient5

- IID: `{4EB5335B-6429-477D-B922-E06A28ECD8BF}` · 종류: dual · 기반(추정): `IMsRdpClient4`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `IMsRdpClientTransportSettings TransportSettings { get; }` | 500 |
| 속성 | `IMsRdpClientAdvancedSettings5 AdvancedSettings6 { get; }` | 502 |
| 속성 | `ITSRemoteProgram RemoteProgram { get; }` | 504 |
| 속성 | `IMsRdpClientShell MsRdpClientShell { get; }` | 505 |
| 메서드 | `string GetErrorDescription(uint disconnectReason, uint ExtendedDisconnectReason)` | 503 |

### IMsRdpClient6

- IID: `{D43B7D80-8517-4B6D-9EAC-96AD6800D7F2}` · 종류: dual · 기반(추정): `IMsRdpClient5`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `IMsRdpClientAdvancedSettings6 AdvancedSettings7 { get; }` | 507 |
| 속성 | `IMsRdpClientTransportSettings2 TransportSettings2 { get; }` | 506 |

### IMsRdpClient7

- IID: `{B2A5B5CE-3461-444A-91D4-ADD26D070638}` · 종류: dual · 기반(추정): `IMsRdpClient6`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `IMsRdpClientAdvancedSettings7 AdvancedSettings8 { get; }` | 600 |
| 속성 | `IMsRdpClientTransportSettings3 TransportSettings3 { get; }` | 601 |
| 속성 | `IMsRdpClientSecuredSettings2 SecuredSettings3 { get; }` | 603 |
| 속성 | `ITSRemoteProgram2 RemoteProgram2 { get; }` | 604 |
| 메서드 | `string GetStatusText(uint statusCode)` | 602 |

### IMsRdpClient8

- IID: `{4247E044-9271-43A9-BC49-E2AD9E855D62}` · 종류: dual · 기반(추정): `IMsRdpClient7`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `IMsRdpClientAdvancedSettings8 AdvancedSettings9 { get; }` | 701 |
| 메서드 | `void SendRemoteAction(RemoteSessionActionType actionType)` | 700 |
| 메서드 | `ControlReconnectStatus Reconnect(uint ulWidth, uint ulHeight)` | 702 |

### IMsRdpClient9

- IID: `{28904001-04B6-436C-A55B-0AF1A0883DC9}` · 종류: dual · 기반(추정): `IMsRdpClient8`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `IMsRdpClientTransportSettings4 TransportSettings4 { get; }` | 800 |
| 메서드 | `void SyncSessionDisplaySettings()` | 801 |
| 메서드 | `void UpdateSessionDisplaySettings(uint ulDesktopWidth, uint ulDesktopHeight, uint ulPhysicalWidth, uint ulPhysicalHeight, uint ulOrientation, uint ulDesktopScaleFactor, uint ulDeviceScaleFactor)` | 802 |
| 메서드 | `void attachEvent(string eventName, object callback)` | 803 |
| 메서드 | `void detachEvent(string eventName, object callback)` | 804 |

### IMsRdpClientAdvancedSettings

- IID: `{3C65B4AB-12B3-465B-ACD4-B8DAD3BFF9E2}` · 종류: dual · 기반(추정): `IMsTscAdvancedSettings`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `int SmoothScroll { get; set; }` | 101 |
| 속성 | `int AcceleratorPassthrough { get; set; }` | 102 |
| 속성 | `int ShadowBitmap { get; set; }` | 103 |
| 속성 | `int TransportType { get; set; }` | 104 |
| 속성 | `int SasSequence { get; set; }` | 105 |
| 속성 | `int EncryptionEnabled { get; set; }` | 106 |
| 속성 | `int DedicatedTerminal { get; set; }` | 107 |
| 속성 | `int RDPPort { get; set; }` | 108 |
| 속성 | `int EnableMouse { get; set; }` | 109 |
| 속성 | `int DisableCtrlAltDel { get; set; }` | 110 |
| 속성 | `int EnableWindowsKey { get; set; }` | 111 |
| 속성 | `int DoubleClickDetect { get; set; }` | 112 |
| 속성 | `int MaximizeShell { get; set; }` | 113 |
| 속성 | `int HotKeyFullScreen { get; set; }` | 114 |
| 속성 | `int HotKeyCtrlEsc { get; set; }` | 115 |
| 속성 | `int HotKeyAltEsc { get; set; }` | 116 |
| 속성 | `int HotKeyAltTab { get; set; }` | 117 |
| 속성 | `int HotKeyAltShiftTab { get; set; }` | 118 |
| 속성 | `int HotKeyAltSpace { get; set; }` | 119 |
| 속성 | `int HotKeyCtrlAltDel { get; set; }` | 120 |
| 속성 | `int orderDrawThreshold { get; set; }` | 123 |
| 속성 | `int BitmapCacheSize { get; set; }` | 124 |
| 속성 | `int BitmapVirtualCacheSize { get; set; }` | 125 |
| 속성 | `int ScaleBitmapCachesByBPP { get; set; }` | 175 |
| 속성 | `int NumBitmapCaches { get; set; }` | 126 |
| 속성 | `int CachePersistenceActive { get; set; }` | 127 |
| 속성 | `string PersistCacheDirectory { set; }` | 138 |
| 속성 | `int brushSupportLevel { get; set; }` | 156 |
| 속성 | `int minInputSendInterval { get; set; }` | 157 |
| 속성 | `int InputEventsAtOnce { get; set; }` | 158 |
| 속성 | `int maxEventCount { get; set; }` | 159 |
| 속성 | `int keepAliveInterval { get; set; }` | 160 |
| 속성 | `int shutdownTimeout { get; set; }` | 163 |
| 속성 | `int overallConnectionTimeout { get; set; }` | 164 |
| 속성 | `int singleConnectionTimeout { get; set; }` | 165 |
| 속성 | `int KeyboardType { get; set; }` | 166 |
| 속성 | `int KeyboardSubType { get; set; }` | 167 |
| 속성 | `int KeyboardFunctionKey { get; set; }` | 168 |
| 속성 | `int WinceFixedPalette { get; set; }` | 169 |
| 속성 | `bool ConnectToServerConsole { get; set; }` | 178 |
| 속성 | `int BitmapPersistence { get; set; }` | 182 |
| 속성 | `int MinutesToIdleTimeout { get; set; }` | 183 |
| 속성 | `bool SmartSizing { get; set; }` | 184 |
| 속성 | `string RdpdrLocalPrintingDocName { get; set; }` | 185 |
| 속성 | `string RdpdrClipCleanTempDirString { get; set; }` | 201 |
| 속성 | `string RdpdrClipPasteInfoString { get; set; }` | 202 |
| 속성 | `string ClearTextPassword { set; }` | 186 |
| 속성 | `bool DisplayConnectionBar { get; set; }` | 187 |
| 속성 | `bool PinConnectionBar { get; set; }` | 188 |
| 속성 | `bool GrabFocusOnConnect { get; set; }` | 189 |
| 속성 | `string LoadBalanceInfo { get; set; }` | 190 |
| 속성 | `bool RedirectDrives { get; set; }` | 191 |
| 속성 | `bool RedirectPrinters { get; set; }` | 192 |
| 속성 | `bool RedirectPorts { get; set; }` | 193 |
| 속성 | `bool RedirectSmartCards { get; set; }` | 194 |
| 속성 | `int BitmapVirtualCache16BppSize { get; set; }` | 195 |
| 속성 | `int BitmapVirtualCache24BppSize { get; set; }` | 196 |
| 속성 | `int PerformanceFlags { get; set; }` | 200 |
| 속성 | `IntPtr ConnectWithEndpoint { set; }` | 203 |
| 속성 | `bool NotifyTSPublicKey { get; set; }` | 204 |

### IMsRdpClientAdvancedSettings2

- IID: `{9AC42117-2B76-4320-AA44-0E616AB8437B}` · 종류: dual · 기반(추정): `IMsRdpClientAdvancedSettings`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `bool CanAutoReconnect { get; }` | 205 |
| 속성 | `bool EnableAutoReconnect { get; set; }` | 206 |
| 속성 | `int MaxReconnectAttempts { get; set; }` | 207 |

### IMsRdpClientAdvancedSettings3

- IID: `{19CD856B-C542-4C53-ACEE-F127E3BE1A59}` · 종류: dual · 기반(추정): `IMsRdpClientAdvancedSettings2`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `bool ConnectionBarShowMinimizeButton { get; set; }` | 210 |
| 속성 | `bool ConnectionBarShowRestoreButton { get; set; }` | 211 |

### IMsRdpClientAdvancedSettings4

- IID: `{FBA7F64E-7345-4405-AE50-FA4A763DC0DE}` · 종류: dual · 기반(추정): `IMsRdpClientAdvancedSettings3`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `uint AuthenticationLevel { get; set; }` | 212 |

### IMsRdpClientAdvancedSettings5

- IID: `{FBA7F64E-6783-4405-DA45-FA4A763DABD0}` · 종류: dual · 기반(추정): `IMsRdpClientAdvancedSettings4`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `bool RedirectClipboard { get; set; }` | 213 |
| 속성 | `uint AudioRedirectionMode { get; set; }` | 215 |
| 속성 | `bool ConnectionBarShowPinButton { get; set; }` | 216 |
| 속성 | `bool PublicMode { get; set; }` | 217 |
| 속성 | `bool RedirectDevices { get; set; }` | 218 |
| 속성 | `bool RedirectPOSDevices { get; set; }` | 219 |
| 속성 | `int BitmapVirtualCache32BppSize { get; set; }` | 220 |

### IMsRdpClientAdvancedSettings6

- IID: `{222C4B5D-45D9-4DF0-A7C6-60CF9089D285}` · 종류: dual · 기반(추정): `IMsRdpClientAdvancedSettings5`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `bool RelativeMouseMode { get; set; }` | 221 |
| 속성 | `string AuthenticationServiceClass { get; set; }` | 222 |
| 속성 | `string PCB { get; set; }` | 223 |
| 속성 | `int HotKeyFocusReleaseLeft { get; set; }` | 224 |
| 속성 | `int HotKeyFocusReleaseRight { get; set; }` | 225 |
| 속성 | `bool EnableCredSspSupport { get; set; }` | 17 |
| 속성 | `uint AuthenticationType { get; }` | 226 |
| 속성 | `bool ConnectToAdministerServer { get; set; }` | 227 |

### IMsRdpClientAdvancedSettings7

- IID: `{26036036-4010-4578-8091-0DB9A1EDF9C3}` · 종류: dual · 기반(추정): `IMsRdpClientAdvancedSettings6`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `bool AudioCaptureRedirectionMode { get; set; }` | 228 |
| 속성 | `uint VideoPlaybackMode { get; set; }` | 229 |
| 속성 | `bool EnableSuperPan { get; set; }` | 230 |
| 속성 | `uint SuperPanAccelerationFactor { get; set; }` | 231 |
| 속성 | `bool NegotiateSecurityLayer { get; set; }` | 232 |
| 속성 | `uint AudioQualityMode { get; set; }` | 233 |
| 속성 | `bool RedirectDirectX { get; set; }` | 234 |
| 속성 | `uint NetworkConnectionType { get; set; }` | 235 |

### IMsRdpClientAdvancedSettings8

- IID: `{89ACB528-2557-4D16-8625-226A30E97E9A}` · 종류: dual · 기반(추정): `IMsRdpClientAdvancedSettings7`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `bool BandwidthDetection { get; set; }` | 236 |
| 속성 | `ClientSpec ClientProtocolSpec { get; set; }` | 237 |

### IMsRdpClientNonScriptable

- IID: `{2F079C4C-87B2-4AFD-97AB-20CDB43038AE}` · 종류: IUnknown · 기반(추정): `IMsTscNonScriptable`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 메서드 | `void NotifyRedirectDeviceChange(ulong wParam, long lParam)` |  |
| 메서드 | `void SendKeys(int numKeys, ref bool pbArrayKeyUp, ref int plKeyData)` |  |

### IMsRdpClientNonScriptable2

- IID: `{17A5E535-4072-4FA4-AF32-C8D0D47345E9}` · 종류: IUnknown · 기반(추정): `IMsRdpClientNonScriptable`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `IntPtr UIParentWindowHandle { get; set; }` | 13 |

### IMsRdpClientNonScriptable3

- IID: `{B3378D90-0728-45C7-8ED7-B6159FB92219}` · 종류: IUnknown · 기반(추정): `IMsRdpClientNonScriptable2`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `bool ShowRedirectionWarningDialog { get; set; }` | 14 |
| 속성 | `bool PromptForCredentials { get; set; }` | 15 |
| 속성 | `bool NegotiateSecurityLayer { get; set; }` | 16 |
| 속성 | `bool EnableCredSspSupport { get; set; }` | 17 |
| 속성 | `bool RedirectDynamicDrives { get; set; }` | 21 |
| 속성 | `bool RedirectDynamicDevices { get; set; }` | 20 |
| 속성 | `IMsRdpDeviceCollection DeviceCollection { get; }` | 18 |
| 속성 | `IMsRdpDriveCollection DriveCollection { get; }` | 19 |
| 속성 | `bool WarnAboutSendingCredentials { get; set; }` | 23 |
| 속성 | `bool WarnAboutClipboardRedirection { get; set; }` | 22 |
| 속성 | `string ConnectionBarText { get; set; }` | 24 |

### IMsRdpClientNonScriptable4

- IID: `{F50FA8AA-1C7D-4F59-B15C-A90CACAE1FCB}` · 종류: IUnknown · 기반(추정): `IMsRdpClientNonScriptable3`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `RedirectionWarningType RedirectionWarningType { get; set; }` | 25 |
| 속성 | `bool MarkRdpSettingsSecure { get; set; }` | 28 |
| 속성 | `object PublisherCertificateChain { get; set; }` | 26 |
| 속성 | `bool WarnAboutPrinterRedirection { get; set; }` | 27 |
| 속성 | `bool AllowCredentialSaving { get; set; }` | 29 |
| 속성 | `bool PromptForCredsOnClient { get; set; }` | 30 |
| 속성 | `bool LaunchedViaClientShellInterface { get; set; }` | 31 |
| 속성 | `bool TrustedZoneSite { get; set; }` | 32 |

### IMsRdpClientNonScriptable5

- IID: `{4F6996D5-D7B1-412C-B0FF-063718566907}` · 종류: IUnknown · 기반(추정): `IMsRdpClientNonScriptable4`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `bool UseMultimon { get; set; }` | 33 |
| 속성 | `uint RemoteMonitorCount { get; }` | 35 |
| 속성 | `bool RemoteMonitorLayoutMatchesLocal { get; }` | 37 |
| 속성 | `bool DisableConnectionBar { set; }` | 38 |
| 속성 | `bool DisableRemoteAppCapsCheck { get; set; }` | 39 |
| 속성 | `bool WarnAboutDirectXRedirection { get; set; }` | 40 |
| 속성 | `bool AllowPromptingForCredentials { get; set; }` | 41 |
| 메서드 | `void GetRemoteMonitorsBoundingBox(out int pLeft, out int pTop, out int pRight, out int pBottom)` |  |

### IMsRdpClientNonScriptable6

- IID: `{05293249-B28B-4BD8-BE64-1B2F496B910E}` · 종류: IUnknown · 기반(추정): `IMsRdpClientNonScriptable5`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 메서드 | `void SendLocation2D(double latitude, double longitude)` |  |
| 메서드 | `void SendLocation3D(double latitude, double longitude, int altitude)` |  |

### IMsRdpClientNonScriptable7

- IID: `{71B4A60A-FE21-46D8-A39B-8E32BA0C5ECC}` · 종류: IUnknown · 기반(추정): `IMsRdpClientNonScriptable6`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `IMsRdpCameraRedirConfigCollection CameraRedirConfigCollection { get; }` | 44 |
| 속성 | `IMsRdpClipboard Clipboard { get; }` | 46 |
| 메서드 | `void DisableDpiCursorScalingForProcess()` |  |

### IMsRdpClientNonScriptable8

- IID: `{B2B3FA47-3F11-4148-AD24-DFF8684A16D0}` · 종류: IUnknown · 기반(추정): `IMsRdpClientNonScriptable7`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `Guid CorrelationId { get; }` | 48 |
| 속성 | `bool SupportsWorkspaceReconnect { set; }` | 50 |
| 메서드 | `void StartWorkspaceExtension(bool isWebHosted, string workspaceId, ref byte publisherThumbPrint, uint publisherThumbPrintLength)` |  |

### IMsRdpClientSecuredSettings

- IID: `{605BEFCF-39C1-45CC-A811-068FB7BE346D}` · 종류: dual · 기반(추정): `IMsTscSecuredSettings`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `int KeyboardHookMode { get; set; }` | 4 |
| 속성 | `int AudioRedirectionMode { get; set; }` | 5 |

### IMsRdpClientSecuredSettings2

- IID: `{25F2CE20-8B1D-4971-A7CD-549DAE201FC0}` · 종류: dual · 기반(추정): `IMsRdpClientSecuredSettings`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `string PCB { get; set; }` | 6 |

### IMsRdpClientShell

- IID: `{D012AE6D-C19A-4BFE-B367-201F8911F134}` · 종류: dual

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `string RdpFileContents { get; set; }` | 202 |
| 속성 | `bool IsRemoteProgramClientInstalled { get; }` | 205 |
| 속성 | `bool PublicMode { get; set; }` | 211 |
| 메서드 | `void Launch()` | 201 |
| 메서드 | `void SetRdpProperty(string szProperty, object Value)` | 203 |
| 메서드 | `object GetRdpProperty(string szProperty)` | 204 |
| 메서드 | `void ShowTrustedSitesManagementDialog()` | 212 |

### IMsRdpClientTransportSettings

- IID: `{720298C0-A099-46F5-9F82-96921BAE4701}` · 종류: dual

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `string GatewayHostname { get; set; }` | 210 |
| 속성 | `uint GatewayUsageMethod { get; set; }` | 211 |
| 속성 | `uint GatewayProfileUsageMethod { get; set; }` | 212 |
| 속성 | `uint GatewayCredsSource { get; set; }` | 213 |
| 속성 | `uint GatewayUserSelectedCredsSource { get; set; }` | 216 |
| 속성 | `int GatewayIsSupported { get; }` | 214 |
| 속성 | `uint GatewayDefaultUsageMethod { get; }` | 215 |

### IMsRdpClientTransportSettings2

- IID: `{67341688-D606-4C73-A5D2-2E0489009319}` · 종류: dual · 기반(추정): `IMsRdpClientTransportSettings`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `uint GatewayCredSharing { get; set; }` | 222 |
| 속성 | `uint GatewayPreAuthRequirement { get; set; }` | 217 |
| 속성 | `string GatewayPreAuthServerAddr { get; set; }` | 218 |
| 속성 | `string GatewaySupportUrl { get; set; }` | 219 |
| 속성 | `string GatewayEncryptedOtpCookie { get; set; }` | 220 |
| 속성 | `uint GatewayEncryptedOtpCookieSize { get; set; }` | 221 |
| 속성 | `string GatewayUsername { get; set; }` | 223 |
| 속성 | `string GatewayDomain { get; set; }` | 224 |
| 속성 | `string GatewayPassword { set; }` | 225 |

### IMsRdpClientTransportSettings3

- IID: `{3D5B21AC-748D-41DE-8F30-E15169586BD4}` · 종류: dual · 기반(추정): `IMsRdpClientTransportSettings2`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `uint GatewayCredSourceCookie { get; set; }` | 226 |
| 속성 | `string GatewayAuthCookieServerAddr { get; set; }` | 227 |
| 속성 | `string GatewayEncryptedAuthCookie { get; set; }` | 228 |
| 속성 | `uint GatewayEncryptedAuthCookieSize { get; set; }` | 229 |
| 속성 | `string GatewayAuthLoginPage { get; set; }` | 230 |

### IMsRdpClientTransportSettings4

- IID: `{011C3236-4D81-4515-9143-067AB630D299}` · 종류: dual · 기반(추정): `IMsRdpClientTransportSettings3`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `uint GatewayBrokeringType { set; }` | 231 |

### IMsRdpClipboard

- IID: `{2E769EE8-00C7-43DC-AFD9-235D75B72A40}` · 종류: IUnknown

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 메서드 | `bool CanSyncLocalClipboardToRemoteSession()` |  |
| 메서드 | `void SyncLocalClipboardToRemoteSession()` |  |
| 메서드 | `bool CanSyncRemoteClipboardToLocalSession()` |  |
| 메서드 | `void SyncRemoteClipboardToLocalSession()` |  |

### IMsRdpDevice

- IID: `{60C3B9C8-9E92-4F5E-A3E7-604A912093EA}` · 종류: IUnknown

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `string DeviceInstanceId { get; }` | 222 |
| 속성 | `string FriendlyName { get; }` | 220 |
| 속성 | `string DeviceDescription { get; }` | 221 |
| 속성 | `bool RedirectionState { get; set; }` | 223 |

### IMsRdpDeviceCollection

- IID: `{56540617-D281-488C-8738-6A8FDF64A118}` · 종류: IUnknown

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `IMsRdpDevice DeviceByIndex[uint index] { get; }` | 228 |
| 속성 | `IMsRdpDevice DeviceById[string devInstanceId] { get; }` | 227 |
| 속성 | `uint DeviceCount { get; }` | 225 |
| 메서드 | `void RescanDevices(bool vboolDynRedir)` |  |

### IMsRdpDrive

- IID: `{D28B5458-F694-47A8-8E61-40356A767E46}` · 종류: IUnknown

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `string Name { get; }` | 229 |
| 속성 | `bool RedirectionState { get; set; }` | 230 |

### IMsRdpDriveCollection

- IID: `{7FF17599-DA2C-4677-AD35-F60C04FE1585}` · 종류: IUnknown

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `IMsRdpDrive DriveByIndex[uint index] { get; }` | 231 |
| 속성 | `uint DriveCount { get; }` | 233 |
| 메서드 | `void RescanDrives(bool vboolDynRedir)` |  |

### IMsRdpExtendedSettings

- IID: `{302D8188-0052-4807-806A-362B628F9AC5}` · 종류: IUnknown

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `object Property[string bstrPropertyName] { get; set; }` | 1 |

### IMsRdpPreferredRedirectionInfo

- IID: `{FDD029F9-9574-4DEF-8529-64B521CCCAA4}` · 종류: IUnknown

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `bool UseRedirectionServerName { get; set; }` | 1 |

### IMsTscAdvancedSettings

- IID: `{809945CC-4B3B-4A92-A6B0-DBF9B5F2EF2D}` · 종류: dual

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `int Compress { get; set; }` | 121 |
| 속성 | `int BitmapPeristence { get; set; }` | 122 |
| 속성 | `int allowBackgroundInput { get; set; }` | 161 |
| 속성 | `string KeyBoardLayoutStr { set; }` | 162 |
| 속성 | `string PluginDlls { set; }` | 170 |
| 속성 | `string IconFile { set; }` | 171 |
| 속성 | `int IconIndex { set; }` | 172 |
| 속성 | `int ContainerHandledFullScreen { get; set; }` | 173 |
| 속성 | `int DisableRdpdr { get; set; }` | 174 |

### IMsTscAx

- IID: `{8C11EFAE-92C3-11D1-BC1E-00C04FA31489}` · 종류: dual

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `string Server { get; set; }` | 1 |
| 속성 | `string Domain { get; set; }` | 2 |
| 속성 | `string UserName { get; set; }` | 3 |
| 속성 | `string DisconnectedText { get; set; }` | 4 |
| 속성 | `string ConnectingText { get; set; }` | 5 |
| 속성 | `short Connected { get; }` | 6 |
| 속성 | `int DesktopWidth { get; set; }` | 12 |
| 속성 | `int DesktopHeight { get; set; }` | 13 |
| 속성 | `int StartConnected { get; set; }` | 16 |
| 속성 | `int HorizontalScrollBarVisible { get; }` | 17 |
| 속성 | `int VerticalScrollBarVisible { get; }` | 18 |
| 속성 | `string FullScreenTitle { set; }` | 19 |
| 속성 | `int CipherStrength { get; }` | 20 |
| 속성 | `string Version { get; }` | 21 |
| 속성 | `int SecuredSettingsEnabled { get; }` | 22 |
| 속성 | `IMsTscSecuredSettings SecuredSettings { get; }` | 97 |
| 속성 | `IMsTscAdvancedSettings AdvancedSettings { get; }` | 98 |
| 속성 | `IMsTscDebug Debugger { get; }` | 99 |
| 메서드 | `void Connect()` | 30 |
| 메서드 | `void Disconnect()` | 31 |
| 메서드 | `void CreateVirtualChannels(string newVal)` | 33 |
| 메서드 | `void SendOnVirtualChannel(string chanName, string ChanData)` | 34 |

### IMsTscAxEvents

- IID: `{336D5562-EFA8-482E-8CB3-C5C0FC7A7DB6}` · 종류: dispinterface

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 메서드 | `void OnConnecting()` | 1 |
| 메서드 | `void OnConnected()` | 2 |
| 메서드 | `void OnLoginComplete()` | 3 |
| 메서드 | `void OnDisconnected(int discReason)` | 4 |
| 메서드 | `void OnEnterFullScreenMode()` | 5 |
| 메서드 | `void OnLeaveFullScreenMode()` | 6 |
| 메서드 | `void OnChannelReceivedData(string chanName, string data)` | 7 |
| 메서드 | `void OnRequestGoFullScreen()` | 8 |
| 메서드 | `void OnRequestLeaveFullScreen()` | 9 |
| 메서드 | `void OnFatalError(int errorCode)` | 10 |
| 메서드 | `void OnWarning(int warningCode)` | 11 |
| 메서드 | `void OnRemoteDesktopSizeChange(int width, int height)` | 12 |
| 메서드 | `void OnIdleTimeoutNotification()` | 13 |
| 메서드 | `void OnRequestContainerMinimize()` | 14 |
| 메서드 | `void OnConfirmClose(out bool pfAllowClose)` | 15 |
| 메서드 | `void OnReceivedTSPublicKey(string publicKey, out bool pfContinueLogon)` | 16 |
| 메서드 | `void OnAutoReconnecting(int disconnectReason, int attemptCount, out AutoReconnectContinueState pArcContinueStatus)` | 17 |
| 메서드 | `void OnAuthenticationWarningDisplayed()` | 18 |
| 메서드 | `void OnAuthenticationWarningDismissed()` | 19 |
| 메서드 | `void OnRemoteProgramResult(string bstrRemoteProgram, RemoteProgramResult lError, bool vbIsExecutable)` | 20 |
| 메서드 | `void OnRemoteProgramDisplayed(bool vbDisplayed, uint uDisplayInformation)` | 21 |
| 메서드 | `void OnRemoteWindowDisplayed(bool vbDisplayed, ref _RemotableHandle hwnd, RemoteWindowDisplayedAttribute windowAttribute)` | 29 |
| 메서드 | `void OnLogonError(int lError)` | 22 |
| 메서드 | `void OnFocusReleased(int iDirection)` | 23 |
| 메서드 | `void OnUserNameAcquired(string bstrUserName)` | 24 |
| 메서드 | `void OnMouseInputModeChanged(bool fMouseModeRelative)` | 26 |
| 메서드 | `void OnServiceMessageReceived(string serviceMessage)` | 28 |
| 메서드 | `void OnConnectionBarPullDown()` | 30 |
| 메서드 | `void OnNetworkStatusChanged(uint qualityLevel, int bandwidth, int rtt)` | 32 |
| 메서드 | `void OnDevicesButtonPressed()` | 35 |
| 메서드 | `void OnAutoReconnected()` | 33 |
| 메서드 | `void OnAutoReconnecting2(int disconnectReason, bool networkAvailable, int attemptCount, int maxAttemptCount)` | 34 |

### IMsTscDebug

- IID: `{209D0EB9-6254-47B1-9033-A98DAE55BB27}` · 종류: dual

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `int HatchBitmapPDU { get; set; }` | 200 |
| 속성 | `int HatchSSBOrder { get; set; }` | 201 |
| 속성 | `int HatchMembltOrder { get; set; }` | 202 |
| 속성 | `int HatchIndexPDU { get; set; }` | 203 |
| 속성 | `int LabelMemblt { get; set; }` | 204 |
| 속성 | `int BitmapCacheMonitor { get; set; }` | 205 |
| 속성 | `int MallocFailuresPercent { get; set; }` | 206 |
| 속성 | `int MallocHugeFailuresPercent { get; set; }` | 207 |
| 속성 | `int NetThroughput { get; set; }` | 208 |
| 속성 | `string CLXCmdLine { get; set; }` | 209 |
| 속성 | `string CLXDll { get; set; }` | 210 |
| 속성 | `int RemoteProgramsHatchVisibleRegion { get; set; }` | 211 |
| 속성 | `int RemoteProgramsHatchVisibleNoDataRegion { get; set; }` | 212 |
| 속성 | `int RemoteProgramsHatchNonVisibleRegion { get; set; }` | 213 |
| 속성 | `int RemoteProgramsHatchWindow { get; set; }` | 214 |
| 속성 | `int RemoteProgramsStayConnectOnBadCaps { get; set; }` | 215 |
| 속성 | `uint ControlType { get; }` | 216 |
| 속성 | `bool DecodeGfx { set; }` | 217 |

### IMsTscNonScriptable

- IID: `{C1E6743A-41C1-4A74-832A-0DD06C1C7A0E}` · 종류: IUnknown

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `string ClearTextPassword { set; }` | 1 |
| 속성 | `string PortablePassword { get; set; }` | 2 |
| 속성 | `string PortableSalt { get; set; }` | 3 |
| 속성 | `string BinaryPassword { get; set; }` | 4 |
| 속성 | `string BinarySalt { get; set; }` | 5 |
| 메서드 | `void ResetPassword()` |  |

### IMsTscSecuredSettings

- IID: `{C9D65442-A0F9-45B2-8F73-D61D2DB8CBB6}` · 종류: dual

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `string StartProgram { get; set; }` | 1 |
| 속성 | `string WorkDir { get; set; }` | 2 |
| 속성 | `int FullScreen { get; set; }` | 3 |

### IRemoteDesktopClient

- IID: `{57D25668-625A-4905-BE4E-304CAA13F89C}` · 종류: dual

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `IRemoteDesktopClientSettings Settings { get; }` | 710 |
| 속성 | `IRemoteDesktopClientActions Actions { get; }` | 711 |
| 속성 | `IRemoteDesktopClientTouchPointer TouchPointer { get; }` | 712 |
| 메서드 | `void Connect()` | 701 |
| 메서드 | `void Disconnect()` | 702 |
| 메서드 | `void Reconnect(uint width, uint height)` | 703 |
| 메서드 | `void DeleteSavedCredentials(string serverName)` | 704 |
| 메서드 | `void UpdateSessionDisplaySettings(uint width, uint height)` | 705 |
| 메서드 | `void attachEvent(string eventName, object callback)` | 706 |
| 메서드 | `void detachEvent(string eventName, object callback)` | 707 |

### IRemoteDesktopClientActions

- IID: `{7D54BC4E-1028-45D4-8B0A-B9B6BFFBA176}` · 종류: dual

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 메서드 | `void SuspendScreenUpdates()` | 730 |
| 메서드 | `void ResumeScreenUpdates()` | 731 |
| 메서드 | `void ExecuteRemoteAction(RemoteActionType remoteAction)` | 732 |
| 메서드 | `string GetSnapshot(SnapshotEncodingType snapshotEncoding, SnapshotFormatType snapshotFormat, uint snapshotWidth, uint snapshotHeight)` | 733 |

### IRemoteDesktopClientEvents

- IID: `{079863B7-6D47-4105-8BFE-0CDCB360E67D}` · 종류: dispinterface

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 메서드 | `void OnConnecting()` | 750 |
| 메서드 | `void OnConnected()` | 751 |
| 메서드 | `void OnLoginCompleted()` | 752 |
| 메서드 | `void OnDisconnected(int disconnectReason, int ExtendedDisconnectReason, string disconnectErrorMessage)` | 753 |
| 메서드 | `void OnStatusChanged(int statusCode, string statusMessage)` | 754 |
| 메서드 | `void OnAutoReconnecting(int disconnectReason, int ExtendedDisconnectReason, string disconnectErrorMessage, bool networkAvailable, int attemptCount, int maxAttemptCount)` | 755 |
| 메서드 | `void OnAutoReconnected()` | 756 |
| 메서드 | `void OnDialogDisplaying()` | 757 |
| 메서드 | `void OnDialogDismissed()` | 758 |
| 메서드 | `void OnNetworkStatusChanged(uint qualityLevel, int bandwidth, int rtt)` | 759 |
| 메서드 | `void OnAdminMessageReceived(string adminMessage)` | 760 |
| 메서드 | `void OnKeyCombinationPressed(int keyCombination)` | 761 |
| 메서드 | `void OnRemoteDesktopSizeChanged(int width, int height)` | 762 |
| 메서드 | `void OnTouchPointerCursorMoved(int x, int y)` | 800 |

### IRemoteDesktopClientSettings

- IID: `{48A0F2A7-2713-431F-BBAC-6F4558E7D64D}` · 종류: dual

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 메서드 | `void ApplySettings(string RdpFileContents)` | 722 |
| 메서드 | `string RetrieveSettings()` | 723 |
| 메서드 | `object GetRdpProperty(string propertyName)` | 721 |
| 메서드 | `void SetRdpProperty(string propertyName, object Value)` | 720 |

### IRemoteDesktopClientTouchPointer

- IID: `{260EC22D-8CBC-44B5-9E88-2A37F6C93AE9}` · 종류: dual

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `bool Enabled { get; set; }` | 740 |
| 속성 | `bool EventsEnabled { get; set; }` | 741 |
| 속성 | `uint PointerSpeed { get; set; }` | 742 |

### ITSRemoteProgram

- IID: `{FDD029F9-467A-4C49-8529-64B521DBD1B4}` · 종류: dual

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `bool RemoteProgramMode { get; set; }` | 200 |
| 메서드 | `void ServerStartProgram(string bstrExecutablePath, string bstrFilePath, string bstrWorkingDirectory, bool vbExpandEnvVarInWorkingDirectoryOnServer, string bstrArguments, bool vbExpandEnvVarInArgumentsOnServer)` | 201 |

### ITSRemoteProgram2

- IID: `{92C38A7D-241A-418C-9936-099872C9AF20}` · 종류: dual · 기반(추정): `ITSRemoteProgram`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 속성 | `string RemoteApplicationName { set; }` | 202 |
| 속성 | `string RemoteApplicationProgram { set; }` | 203 |
| 속성 | `string RemoteApplicationArgs { set; }` | 204 |

### ITSRemoteProgram3

- IID: `{4B84EA77-ACEA-418C-881A-4A8C28AB1510}` · 종류: dual · 기반(추정): `ITSRemoteProgram2`

| 구분 | 시그니처 | DISPID |
| --- | --- | --- |
| 메서드 | `void ServerStartApp(string bstrAppUserModelId, string bstrArguments, bool vbExpandEnvVarInArgumentsOnServer)` | 205 |

## 열거형

### AutoReconnectContinueState

- `autoReconnectContinueAutomatic` = 0
- `autoReconnectContinueStop` = 1
- `autoReconnectContinueManual` = 2

### CameraRedirEncodingQuality

- `encodingQualityLow` = 0
- `encodingQualityMedium` = 1
- `encodingQualityHigh` = 2

### ClientSpec

- `FullMode` = 0
- `ThinClientMode` = 1
- `SmallCacheMode` = 2

### ControlCloseStatus

- `controlCloseCanProceed` = 0
- `controlCloseWaitForEvents` = 1

### ControlReconnectStatus

- `controlReconnectStarted` = 0
- `controlReconnectBlocked` = 1

### ExtendedDisconnectReasonCode

- `exDiscReasonNoInfo` = 0
- `exDiscReasonAPIInitiatedDisconnect` = 1
- `exDiscReasonAPIInitiatedLogoff` = 2
- `exDiscReasonServerIdleTimeout` = 3
- `exDiscReasonServerLogonTimeout` = 4
- `exDiscReasonReplacedByOtherConnection` = 5
- `exDiscReasonOutOfMemory` = 6
- `exDiscReasonServerDeniedConnection` = 7
- `exDiscReasonServerDeniedConnectionFips` = 8
- `exDiscReasonServerInsufficientPrivileges` = 9
- `exDiscReasonServerFreshCredsRequired` = 10
- `exDiscReasonRpcInitiatedDisconnectByUser` = 11
- `exDiscReasonLogoffByUser` = 12
- `exDiscReasonShutdown` = 25
- `exDiscReasonReboot` = 26
- `exDiscReasonSessionLockedDueToAAD` = 28
- `exDiscReasonLicenseInternal` = 256
- `exDiscReasonLicenseNoLicenseServer` = 257
- `exDiscReasonLicenseNoLicense` = 258
- `exDiscReasonLicenseErrClientMsg` = 259
- `exDiscReasonLicenseHwidDoesntMatchLicense` = 260
- `exDiscReasonLicenseErrClientLicense` = 261
- `exDiscReasonLicenseCantFinishProtocol` = 262
- `exDiscReasonLicenseClientEndedProtocol` = 263
- `exDiscReasonLicenseErrClientEncryption` = 264
- `exDiscReasonLicenseCantUpgradeLicense` = 265
- `exDiscReasonLicenseNoRemoteConnections` = 266
- `exDiscReasonLicenseCreatingLicStoreAccDenied` = 267
- `exDiscReasonRdpEncInvalidCredentials` = 768
- `exDiscReasonProtocolRangeStart` = 4096
- `exDiscReasonProtocolRangeEnd` = 32767

### RedirectionWarningType

- `RedirectionWarningTypeDefault` = 0
- `RedirectionWarningTypeUnsigned` = 1
- `RedirectionWarningTypeUnknown` = 2
- `RedirectionWarningTypeUser` = 3
- `RedirectionWarningTypeThirdPartySigned` = 4
- `RedirectionWarningTypeTrusted` = 5
- `RedirectionWarningTypeMax` = 5

### RemoteActionType

- `RemoteActionCharms` = 0
- `RemoteActionAppbar` = 1
- `RemoteActionSnap` = 2
- `RemoteActionStartScreen` = 3
- `RemoteActionAppSwitch` = 4

### RemoteProgramResult

- `remoteAppResultOk` = 0
- `remoteAppResultLocked` = 1
- `remoteAppResultProtocolError` = 2
- `remoteAppResultNotInWhitelist` = 3
- `remoteAppResultNetworkPathDenied` = 4
- `remoteAppResultFileNotFound` = 5
- `remoteAppResultFailure` = 6
- `remoteAppResultHookNotLoaded` = 7

### RemoteSessionActionType

- `RemoteSessionActionCharms` = 0
- `RemoteSessionActionAppbar` = 1
- `RemoteSessionActionSnap` = 2
- `RemoteSessionActionStartScreen` = 3
- `RemoteSessionActionAppSwitch` = 4
- `RemoteSessionActionActionCenter` = 5
- `RemoteSessionActionTaskManager` = 6

### RemoteWindowDisplayedAttribute

- `remoteAppWindowNone` = 0
- `remoteAppWindowDisplayed` = 1
- `remoteAppShellIconDisplayed` = 2

### SnapshotEncodingType

- `SnapshotEncodingDataUri` = 0

### SnapshotFormatType

- `SnapshotFormatPng` = 0
- `SnapshotFormatJpeg` = 1
- `SnapshotFormatBmp` = 2

### __MIDL_IMsRdpClient8_0001

- `controlReconnectStarted` = 0
- `controlReconnectBlocked` = 1

### __MIDL_IMsRdpClientNonScriptable4_0001

- `RedirectionWarningTypeDefault` = 0
- `RedirectionWarningTypeUnsigned` = 1
- `RedirectionWarningTypeUnknown` = 2
- `RedirectionWarningTypeUser` = 3
- `RedirectionWarningTypeThirdPartySigned` = 4
- `RedirectionWarningTypeTrusted` = 5
- `RedirectionWarningTypeMax` = 5

### __MIDL_IMsRdpClient_0001

- `controlCloseCanProceed` = 0
- `controlCloseWaitForEvents` = 1

### __MIDL_IRemoteDesktopClientActions_0001

- `RemoteActionCharms` = 0
- `RemoteActionAppbar` = 1
- `RemoteActionSnap` = 2
- `RemoteActionStartScreen` = 3
- `RemoteActionAppSwitch` = 4

### __MIDL_IRemoteDesktopClientActions_0002

- `SnapshotEncodingDataUri` = 0

### __MIDL_IRemoteDesktopClientActions_0003

- `SnapshotFormatPng` = 0
- `SnapshotFormatJpeg` = 1
- `SnapshotFormatBmp` = 2

### __MIDL___MIDL_itf_mstsax_0000_0000_0001

- `exDiscReasonNoInfo` = 0
- `exDiscReasonAPIInitiatedDisconnect` = 1
- `exDiscReasonAPIInitiatedLogoff` = 2
- `exDiscReasonServerIdleTimeout` = 3
- `exDiscReasonServerLogonTimeout` = 4
- `exDiscReasonReplacedByOtherConnection` = 5
- `exDiscReasonOutOfMemory` = 6
- `exDiscReasonServerDeniedConnection` = 7
- `exDiscReasonServerDeniedConnectionFips` = 8
- `exDiscReasonServerInsufficientPrivileges` = 9
- `exDiscReasonServerFreshCredsRequired` = 10
- `exDiscReasonRpcInitiatedDisconnectByUser` = 11
- `exDiscReasonLogoffByUser` = 12
- `exDiscReasonShutdown` = 25
- `exDiscReasonReboot` = 26
- `exDiscReasonSessionLockedDueToAAD` = 28
- `exDiscReasonLicenseInternal` = 256
- `exDiscReasonLicenseNoLicenseServer` = 257
- `exDiscReasonLicenseNoLicense` = 258
- `exDiscReasonLicenseErrClientMsg` = 259
- `exDiscReasonLicenseHwidDoesntMatchLicense` = 260
- `exDiscReasonLicenseErrClientLicense` = 261
- `exDiscReasonLicenseCantFinishProtocol` = 262
- `exDiscReasonLicenseClientEndedProtocol` = 263
- `exDiscReasonLicenseErrClientEncryption` = 264
- `exDiscReasonLicenseCantUpgradeLicense` = 265
- `exDiscReasonLicenseNoRemoteConnections` = 266
- `exDiscReasonLicenseCreatingLicStoreAccDenied` = 267
- `exDiscReasonRdpEncInvalidCredentials` = 768
- `exDiscReasonProtocolRangeStart` = 4096
- `exDiscReasonProtocolRangeEnd` = 32767

### __MIDL___MIDL_itf_mstsax_0000_0000_0003

- `FullMode` = 0
- `ThinClientMode` = 1
- `SmallCacheMode` = 2

### __MIDL___MIDL_itf_mstsax_0000_0000_0004

- `RemoteSessionActionCharms` = 0
- `RemoteSessionActionAppbar` = 1
- `RemoteSessionActionSnap` = 2
- `RemoteSessionActionStartScreen` = 3
- `RemoteSessionActionAppSwitch` = 4
- `RemoteSessionActionActionCenter` = 5
- `RemoteSessionActionTaskManager` = 6

### __MIDL___MIDL_itf_mstsax_0000_0008_0001

- `encodingQualityLow` = 0
- `encodingQualityMedium` = 1
- `encodingQualityHigh` = 2

### __MIDL___MIDL_itf_mstsax_0000_0044_0001

- `autoReconnectContinueAutomatic` = 0
- `autoReconnectContinueStop` = 1
- `autoReconnectContinueManual` = 2

### __MIDL___MIDL_itf_mstsax_0000_0058_0001

- `remoteAppResultOk` = 0
- `remoteAppResultLocked` = 1
- `remoteAppResultProtocolError` = 2
- `remoteAppResultNotInWhitelist` = 3
- `remoteAppResultNetworkPathDenied` = 4
- `remoteAppResultFileNotFound` = 5
- `remoteAppResultFailure` = 6
- `remoteAppResultHookNotLoaded` = 7

### __MIDL___MIDL_itf_mstsax_0000_0058_0002

- `remoteAppWindowNone` = 0
- `remoteAppWindowDisplayed` = 1
- `remoteAppShellIconDisplayed` = 2

## 구조체

### _RemotableHandle

- `int fContext`
- `__MIDL_IWinTypes_0009 u`

### __MIDL_IWinTypes_0009

- `int hInproc`
- `int hRemote`

