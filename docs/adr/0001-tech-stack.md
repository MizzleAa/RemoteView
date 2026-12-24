# ADR-0001: 기술 스택 — .NET 10 + WPF + WPF-UI

- 상태: 승인 (M0 결과로 재확인)
- 날짜: 2026-12-18

## 맥락

- Windows 전용이며 mstsc와 같은 수준의 RDP 기능이 필요하다. 따라서 Windows 내장 RDP ActiveX(mstscax.dll)를 호스팅할 수 있는 UI 기술이어야 한다(ADR-0002).
- 사용자는 매우 가볍고 예쁜 디자인을 원한다(ADR-0005).
- 2026-12 기준 지원 중인 LTS는 .NET 10(2028-11까지)이다. .NET 8은 2026-11에 지원이 끝났다.

## 결정

| 영역 | 선택 | 비고 |
| --- | --- | --- |
| 런타임 | .NET 10 (`net10.0-windows`), x64 | Core만 `net10.0` |
| UI | WPF | ActiveX는 WinForms `AxHost`를 `WindowsFormsHost`에 넣어 호스팅 |
| 스타일 | WPF-UI 4.x (MIT, net10.0-windows 대상) | Fluent·Mica·SymbolIcon. 4.2.0 이하는 deprecated이므로 4.3.0 이상 |
| MVVM | CommunityToolkit.Mvvm | 소스 생성기 방식이라 런타임 부담이 적다 |
| DI | Microsoft.Extensions.DependencyInjection | Generic Host는 쓰지 않는다(시작 비용) |
| 로깅 | Serilog + Serilog.Sinks.File (+ Serilog.Extensions.Logging) | |
| 테스트 | xUnit v3, FlaUI.UIA3 | 어설션은 xUnit 기본 기능만 쓴다 |

## 대안

- WinUI 3: ActiveX를 호스팅할 방법이 없고, HWND 에어스페이스 제약이 더 크며, 배포가 복잡하다 → 기각
- WinForms 단독: 호스팅은 가장 쉽지만 '예쁜' Fluent 디자인을 만드는 비용이 크다 → 기각
- Avalonia: 네이티브 컨트롤을 호스팅할 수는 있지만 ActiveX까지 가는 경로가 길고, Windows 전용이라면 얻는 이점이 적다 → 기각
- Electron/Tauri + FreeRDP: 무겁고 mstsc와 기능 차이가 있다 → 기각
- WPF 내장 Fluent 테마(`ThemeMode`, .NET 9+ 실험적 API): 의존성이 없다는 장점이 있다. WPF-UI에 문제가 생기면 첫 번째 대안이다.

## 결과

- (+) 검증된 ActiveX 호스팅 경로, Fluent 외관, 적은 의존성
- (−) WPF와 HWND 사이의 에어스페이스 제약 → 모달 셸(ADR-0005)과 상태 화면 규칙으로 피한다
- (−) WPF-UI에는 버그 이력이 있다 → 버전을 고정하고, 업데이트할 때 UI 스냅샷으로 회귀를 확인한다

## 추가 (2026-12-19): Google 원격

Google 원격 데스크톱 지원([ADR-0006](0006-google-remote-desktop.md))은 이 스택 위에 올린다. 브라우저 창 방식은 새 패키지가 없다. 앱 안 방식은 GR-S0 결과로 넣기로 하면 App만 `Microsoft.Web.WebView2`를 참조한다(WPF 컨트롤, 약 0.8MB).
