# ADR-0002: RDP 엔진 — Windows 내장 RDP ActiveX 직접 호스팅

- 상태: 승인 (M0 스파이크로 검증)
- 날짜: 2026-12-18

## 맥락

mstsc와 같은 기능(클립보드 파일 복사, 리디렉션, NLA, 게이트웨이, 동적 해상도 등)을 가장 확실하게 얻는 방법은 mstsc.exe가 쓰는 엔진, 즉 mstscax.dll ActiveX를 그대로 쓰는 것이다. 이 PC에는 10.0.26100.8875가 설치되어 있고 MsRdpClient12NotSafeForScripting까지 등록되어 있다.

## 결정

1. mstscax.dll ActiveX를 자체 `AxHost` 파생 클래스로 호스팅한다. CLSID는 12 → 11 → 10 → 9 순으로 폴백하며, 모두 NotSafeForScripting 클래스다.
2. `dotnet build`는 COMReference를 지원하지 않는다(MSB4803). 그래서 인터롭 어셈블리를 `scripts/rdp-typelib.ps1 -Mode Interop`(TypeLibConverter)으로 미리 생성해 `lib/interop/MSTSCLib.dll`로 커밋한다.
3. 설정 매핑(순수 코드, 테스트 가능)과 COM 적용(얇은 계층)을 분리한다.
4. 이 PC의 typelib에서 생성한 `docs/rdp/mstscax-api.md`를 멤버 이름의 유일한 근거로 삼는다.

## 대안

| 대안 | 판단 |
| --- | --- |
| RoyalApps.Community.Rdp.WinForms 2.1.1 (MIT, net10/net11) | Devolutions.MsRdpEx가 필수 의존이다. 게이트웨이를 쓰면 임베디드 세션에서도 MsRdpEx 후킹을 자동으로 로드하고, 외부 모드에서는 네이티브 mstscex.exe와 MsRdpEx.dll을 추출해 실행한다. 리디렉션 설정 문서도 확인되지 않았다. 가벼움, 통제권, 기업 보안 정책(API 후킹 탐지) 때문에 **채택하지 않는다**. 크기 조정과 키보드 처리 코드는 참고한다(MIT) |
| FreeRDP | 네이티브 빌드와 배포가 무겁고 mstsc와 기능 차이가 있다 → 기각 |
| mstsc.exe를 실행하고 창을 임베딩(SetParent) | 포커스·크기·수명 관리가 불안정하다 → 기각 |
| AxImp / COMReference | dotnet CLI로 빌드할 수 없다 → 기각(미리 생성한 인터롭으로 대체) |

## 결과

- (+) 외부 의존이 없다(OS 구성요소). mstsc와 같은 엔진이므로 오류 메시지도 같다(`GetErrorDescription`이 OS 언어로 지역화된 문구를 준다).
- (−) ActiveX의 수명·포커스·DPI·전체 화면을 직접 처리해야 한다 → RDP-HOSTING-GUIDE와 M0 검증 항목으로 관리한다.
- (−) mstscax 버전마다 쓸 수 있는 인터페이스가 다르다 → CLSID와 인터페이스를 폴백한다.
