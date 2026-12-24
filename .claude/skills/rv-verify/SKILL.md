---
name: rv-verify
description: RemoteView 빌드·테스트 검증을 실행하고, 실패하면 원인을 진단해 고친다. 코드를 바꾼 뒤, 완료를 보고하기 전, "검증해줘/빌드 확인/테스트 돌려줘" 요청 때 사용한다.
---

# 검증

## 실행

| 상황 | 명령 |
| --- | --- |
| 기본 (빌드 + 단위 테스트) | `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1` |
| UI를 바꿨을 때 (+ 포맷 + UI 스모크·스냅샷) | `… scripts/verify.ps1 -Mode Full` |
| 빌드만 | `… scripts/verify.ps1 -Mode Build` |
| 특정 테스트만 | `… scripts/verify.ps1 -Filter "FullyQualifiedName~Layout"` |
| 실 RDP 통합 (수동) | `dotnet test --filter Category=Integration` (`RV_TEST_RDP_*` 환경 변수 필요) |

솔루션이 아직 없으면(M1 이전) verify는 SKIP하고 0으로 끝난다.

## 실패 진단

- **빌드 오류**: 출력에 나온 `파일(줄,열): error CODE` 위치를 고친다. 전체 로그는 `artifacts/logs/verify-build.log`에 있다.
- **경고=오류**: 경고를 억제하지 말고 원인을 고친다. 억제가 정말 필요하면 범위를 최소로 하고 사유를 주석으로 남긴다.
- **파일 잠김 (MSB3021/MSB3027)**: 실행 중인 RemoteView.App(Debug)이 원인이다. 사용자의 실제 RDP 세션일 수 있으므로 **임의로 종료하지 않는다.** 사용자에게 앱을 닫아 달라고 요청한다.
- **테스트 실패**: `artifacts/logs/verify-test.log`에서 실패한 테스트와 메시지를 확인하고 원인을 고친다. 테스트를 약화·Skip·삭제해서 통과시키지 않는다.
- **포맷**: `dotnet format RemoteView.slnx`를 실행한 뒤 다시 검증한다.
- **UI 테스트**: 데스크톱 세션이 잠겨 있으면 실패할 수 있다. 사용자에게 알리고 Fast 결과로 보고한다.

## 보고

실행한 명령, 결과(빌드 OK/FAIL, 테스트 통과·실패·건너뜀 수), 남은 문제, 사용자가 직접 확인할 항목을 적는다.
