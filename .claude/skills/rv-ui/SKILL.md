---
name: rv-ui
description: RemoteView WPF 화면을 구현하는 규칙과 패턴. 사이드바 버튼, 모달 창(S/M/L, 딤 레이어), 폼 행, 상속 토글, 탭·패널, 상태 화면, 토큰·테마, 에어스페이스, UI 스냅샷 시각 검토를 다룬다. RemoteView의 화면·컨트롤·스타일을 만들거나 고칠 때 사용한다.
---

# UI 구현 규칙

근거 문서는 docs/DESIGN-SYSTEM.md다. 이 스킬은 그 요약과 구현 절차다.

## 새 모달 추가

1. **ViewModel**: `XxxModalViewModel`(공통 기반: 제목, 크기 S/M/L, 기본 동작 명령, 변경 사항이 있으면 닫기 전 확인)
2. **View**: `XxxModalView.xaml`(UserControl)에는 본문만 둔다. 헤더와 푸터 틀은 ModalWindow가 제공한다.
3. **연결**: DataTemplate으로 ViewModel 타입과 View를 잇는다.
4. **진입점**: 사이드바 버튼이나 다른 모달의 버튼에서 `IDialogService.ShowModalAsync<XxxModalViewModel>()`을 호출한다.
5. **단축키**: 있다면 MainWindow InputBindings에 추가하고 툴팁에도 적는다.
6. **AutomationId**: 모달은 `Modal.Xxx`, 필드는 `Modal.Xxx.<Field>` 형식으로 붙인다.
7. **스냅샷**: UI 스냅샷 테스트에 이 화면을 추가한다(라이트/다크).

## 사이드바 버튼 추가

- 항목은 아이콘, 레이블 리소스 키, 명령, 단축키 표시, 그룹(Connect / View / System)으로 등록한다.
- 아이콘은 WPF-UI SymbolRegular 20px이다. 활성 상태에는 Filled 변형을 쓴다.
- 새 기능을 넣을 때는 사이드바 → 모달 경로로 접근할 수 있게 한다. 버튼을 늘리기 전에 기존 모달에 넣을 수 있는지 먼저 검토한다(사이드바는 짧게 유지한다).

## 폼 행 패턴

```xml
<StackPanel Style="{StaticResource RV.FormField}">
  <TextBlock Style="{StaticResource RV.FormLabel}" Text="{x:Static res:Strings.Editor_Host}" />
  <ui:TextBox AutomationProperties.AutomationId="Modal.ConnectionEditor.Host"
              Text="{Binding Host, UpdateSourceTrigger=PropertyChanged, ValidatesOnNotifyDataErrors=True}" />
</StackPanel>
```

필드 간격 12와 섹션 간격 24는 스타일이 처리한다. 레이블은 위, 입력은 아래, 오류 메시지는 입력 아래에 둔다.

## 상속 섹션

섹션 헤더 오른쪽에 ToggleSwitch "상위 설정 사용"을 둔다(IsInherited). 켜지면 필드를 비활성으로 하고 상속된 값을 보여 주며, "← {출처 이름}" 캡션을 붙인다.

## 금지

- 세션 영역 위의 WPF 오버레이(ContentDialog, Snackbar, Adorner). Popup과 ToolTip은 별도 창이므로 써도 된다.
- 하드코딩한 색·글꼴 크기·여백. 토큰(`RV.Color.*`, `RV.Type.*`, `RV.Space.*`)을 쓴다.
- 상시 패널·툴바·상태 표시줄 추가(ADR-0005).
- code-behind 로직. 호스팅 브리지, 포커스 처리, 드래그 처리만 예외다.
- SessionView 재생성, 탭 전환을 위한 시각적 트리 제거/추가.

## 시각 검토 루프

1. `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1 -Mode Full`을 실행한다(UI 스냅샷이 생성된다).
2. `artifacts/screenshots/*.png`를 Read로 열어 정렬, 여백 리듬, 대비, 잘림, 다크 모드 색을 확인한다.
3. DESIGN-SYSTEM §7 점검표 결과를 보고에 적는다. 고칠 곳이 있으면 고치고 다시 찍는다.
