---
name: rv-rdp-setting
description: RDP 연결 옵션 하나(예: 클립보드, 드라이브, 오디오, 게이트웨이, 해상도, 키보드)를 모델, 상속, 편집 UI, ActiveX 적용, .rdp, mRemoteNG 가져오기, 테스트, 매트릭스까지 끝까지 추가하거나 수정하는 절차. "OO 옵션 추가", "OO 리디렉션 지원" 같은 요청에 사용한다.
argument-hint: "<옵션 이름 또는 매트릭스 ID>"
---

# RDP 옵션 추가 절차: $ARGUMENTS

아래 10단계를 **모두** 끝내야 완료다. 레이어별 작업은 담당 에이전트(Core는 rv-core-dev, Rdp는 rv-rdp-dev, UI는 rv-ui-dev)에게 맡겨도 된다. 맡길 때는 포그라운드에서 순차로 실행한다.

1. **근거 확인**: docs/rdp/mstscax-api.md에서 ActiveX 멤버의 소속 인터페이스, 타입, get/set 가능 여부를 확인한다. 접근 경로는 AdvancedSettings9, SecuredSettings3, TransportSettings4, NonScriptable, ExtendedSettings 중 하나다. 연결 후에 바꿀 수 있는지는 RDP-HOSTING-GUIDE에서 확인하고, 모르면 "연결 전 적용"으로 두고 (실험 필요)라고 표시한다.
2. **매트릭스**: docs/RDP-FEATURE-MATRIX.md에 행을 추가하거나 고친다(모델 필드, ActiveX, .rdp 키, mRemoteNG 속성, 우선순위). 상태는 ☐로 둔다.
3. **모델 (Core)**: 해당 설정 그룹 record에 필드를 추가한다. 기본값은 mstsc 기본 동작과 같게 하고, 전역 기본값(Defaults)에도 반영한다. 스키마가 바뀌면 schemaVersion 마이그레이션과 테스트를 만든다.
4. **검증·상속 (Core)**: 값 범위 검증을 넣고, InheritanceResolver에 미치는 영향을 확인한다. 단위 테스트를 붙인다.
5. **매핑 (Rdp)**: RdpSettingsMapper가 RdpConnectPlan 필드를 채우게 하고 테스트한다. RdpSettingsApplier에서는 `Connect()` 전에 적용하고, try/catch와 로그를 넣는다.
6. **.rdp (Core)**: 직렬화·파싱 키를 추가하고 왕복 테스트를 만든다.
7. **mRemoteNG**: 속성 매핑을 추가하고 샘플 XML로 테스트한다.
8. **UI (App)**: 연결 편집 모달의 해당 섹션에 컨트롤을 넣는다. 폼 패턴과 Strings.resx를 쓰고, AutomationId는 `Modal.ConnectionEditor.<Field>` 형식으로 붙인다. 상속 토글 동작을 확인하고 스냅샷을 갱신한다.
9. **QA**: 실 서버 확인이 필요하면 docs/TESTING.md §5에 항목을 추가한다.
10. **검증**: verify.ps1을 통과시킨다(UI를 바꿨으면 `-Mode Full`). 그다음 매트릭스 상태를 ◐로 바꾼다. 실 서버로 확인하면 ☑로 바꾼다.
