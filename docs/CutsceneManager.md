# Re:Bloom Cutscene Manager

Stage1~3의 기존 연출을 관리하고 단독 Play Mode에서 확인하는 Unity Editor 도구다.
메뉴는 **ReBloom > Cutscene Manager**이며 기존 씬의 CutsceneManager와 등록 ID/참조를 유지한다.
실제 게임은 계속 기존 MissionManager와 컨트롤러를 통해 실행된다.

## 사용 방법

1. 메뉴를 열고 Stage 1 / 2 / 3 탭을 선택한다. 탭 변경은 씬을 열지 않는다.
2. **씬 열기**를 명시적으로 누른다. 저장되지 않은 변경은 Unity의 저장/취소 대화상자로 보호한다.
3. **CutsceneManager 선택**으로 같은 목록의 통합 Inspector를 연다.
4. 설정 수정은 Edit Mode에서 원본 Controller/관련 오브젝트를 선택해 수행한다.
   **Cameras / shots**, **Timelines**는 연결된 실제 촬영점/카메라/Director/Timeline으로 이동한다.
5. 해당 Stage만 직접 Play한다. 멀티플레이 연결이나 XR Origin 프리팹을 생성하지 않는다.
6. **Play Preview**로 개별 연출, **Play All**로 지원 연출 전체를 순차 재생한다.
   한 항목의 상태를 복구한 뒤 다음 항목을 시작한다. 패널 항목은 기존 4개 패널을 순서대로 보여 준다.
7. **Stop / Reset**은 현재 Preview 시작 시점으로 복구한다. 실제 미션 초기화 기능은 아니다.
   Reset은 실행 중에만 사용할 수 있다. 창을 닫거나 Play 종료/어셈블리 재로드/씬 닫기 시에도 정리한다.

Play 중 Preview가 변경한 값은 종료 시 복구된다. 영구 수정은 Edit Mode에서 원본 컨트롤러/씬/에셋에 한다.
NetworkRunner 또는 HardwareRig가 하나라도 있으면 재생을 거부하며 실행 도중 나타나도 중단한다.
기존 다른 컷씬 재생 중, 비활성 컨트롤러, 필수 참조 누락, 일시정지 상태도 재생을 차단한다.

## 23개 등록 항목과 독립 Preview 계약

총 **19개 연출 지원 / 3개 진행 트리거 제외 / 1개 빈 레거시 Timeline 제외**.
지원은 실제 미션을 건너뛰어 완료시키는 의미가 아니라 기존 순수 연출만 재생한다는 뜻이다.

| Stage | 컨트롤러 | 성격 / 기존 연출 | Preview / 진행과 분리하는 방법 |
|---|---|---|---|
| 1 | GeneratorMissionManager | 발전기 완료 판정 트리거 | 제외: Networked 완료 플래그·완료 이벤트만 있으며 자체 컷씬 없음 |
| 1 | ValveMissionManager | 완료 효과음·물 흐르는 소리 | 지원: 실제 Update와 공유하는 PlayClearAudio, 3초 관찰; 완료 플래그/이벤트 호출 안 함 |
| 1 | LeverMissionManager | 건물 복원·기차 조명·문 열기 | 지원: 공유 ApplyRestoreVisualState(bool), 사운드, 3초 지연, 기존 OpenDoorAnimation; Networked 복원/문 플래그 미변경 |
| 1 | Stage1XRCutsceneRigFollower | Stage1ClearTimeline 복원 컷씬 | 지원: 기존 PlayCutscene/Timeline/XR 추종 로직; 완료 보고 이벤트 차단 |
| 1 | TrainDepartureManager | 문 닫기·주행 소리·배경 스크롤·Fade | 지원: 기존 DepartureRoutine; RPC_ReportReady 및 씬 로드 watchdog 전에 종료 |
| 2 | Mission1ClearCutscene | 수로 정화·수위 상승·2개 샷 | 지원: 기존 TryPlay(null), 미션 완료 콜백 미연결 |
| 2 | PlantClearSequence | 식물 완료 판정·Sky 연출 호출 트리거 | 제외: played/미션 이벤트를 건드리지 않고 아래 Sky 항목에서 시각 효과 확인 |
| 2 | Stage2SkyCutscene | 하늘·식생·물고기 복원 | 지원: 기존 TryPlay(PlantClearSequence); 트리거 PlaySequence 호출 안 함 |
| 2 | RootDiscoveryCutscene | 동적 뿌리 발견 안내 이동 | 지원: 기존 Play/경로 계획/카메라 전환; TravelFinished 차단, 임시 데스크톱 뷰 사용 |
| 2 | RootMissionManager | 뿌리 미션 진행·다음 단계 연결 | 제외: 실제 연출은 RootDiscovery와 Stage2Teleporter에 별도 등록되어 있음 |
| 2 | Stage2TeleporterCutscene | Stage3 텔레포터 안내 | 지원: 기존 TryPlay; CutsceneFinished 차단 |
| 3 | SolarPanelRepairCutscene | 4개 패널 복구 샷·광원 효과·사운드 | 지원: 실제 PanelEntry별 StartCutscene, CleanView 표시만 임시 복원; reflector.broken 및 Repair/RPC 미호출 |
| 3 | SolarFacilityClearCutscene | 전체 시설 복원·발광·파티클 | 지원: 기존 EditorTestPlay; ForceRepairAllPanels 없이 표시만 임시 복원 |
| 3 | Stage3TeleporterCutscene | 시설 텔레포터 안내 | 지원: 기존 TryPlay(true); 완료 이벤트 차단 |
| 3 | Stage3RiverCutscene | 강 수위 복원 샷·사운드 | 지원: 기존 DebugPlay; onShotStarted의 기존 RisingWater.Play/AudioSource.Play만 허용, 완료 이벤트 차단 |
| 3 | WaterfrontTeleporterCutscene | 수변 텔레포터 안내 | 지원: 기존 TryPlay(true); 완료 이벤트 차단 |
| 3 | WaterCoreClearCutscene | 물줄기 복원 관찰 | 지원: 기존 SetupPreviewMode + TryPlay(true) 재사용 |
| 3 | PlantCoreClearCutscene | 씨앗 흡수·새싹 성장 | 지원: 기존 SetupPreviewMode + TryPlay(true) 재사용; 씨앗 Press/RPC 호출 안 함 |
| 3 | ElectricityClearEffect | 표시등 순차 점등·코일 발광·소리 | 지원: 기존 PlayPreview, 온실 ElectricityShot에서 3초 관찰 |
| 3 | GreenhouseClearCutscene | 물·꽃·나무·전기 복원 | 지원: 기존 SetupPreviewMode + TryPlay(true); Finished/Grown 이벤트 차단 |
| 3 | Stage3EndingCutscene | 배우·IK·공명·최종 복원 Timeline | 지원: 기존 DebugPlay/EndingActionTrack; 시작/종료 이벤트, 실제 강 보정, 영구 감각 제약 제거 및 크레딧 자동 연결 차단 |
| 3 | EndingCredits | 영상/이미지·텍스트·노래·손 흔들기 | 지원: 기존 Play(Camera); 원본 배우 준비 루틴 재사용, onCreditsFinished 차단; 크레딧은 별도 항목 |
| 3 | EndingScene_DirectorTimeline | 별도 레거시 PlayableDirector | 제외: Animation Track 2개 모두 Binding 없음, 클립 0개, Infinite Clip 없음. 재생할 실제 내용/대상 근거 없음 |

### 이전 21개 제한의 해소

위 계약 표가 각 항목의 기존 제한 원인과 해결 방법이다. 카메라 준비 대기, 미션 완료 이벤트 결합,
환경 영구 변경, 네트워크 완료 보고, 연출 종료 후 다음 연출 자동 실행을 각각 분리했다.
원래 지원하던 물·식물 코어의 로컬 Preview 경로는 그대로 사용하며 같은 공통 복구 세션으로 감싼다.
트리거를 가짜 컷씬으로 만들거나 기존 연출을 복제한 Preview Timeline은 만들지 않는다.

## 구현과 복구 범위

- `Scripts/Cutscenes/CutsceneManager.cs`: 기존 참조 인덱스. 실행 주체가 아니다.
- `CutscenePreviewContext.cs`: Editor Preview 범위. Player 빌드에서는 항상 비활성.
  실제 게임의 Host/Client 권한·RPC 및 완료 동기화 분기는 기존대로 동작한다.
- `CutscenePreviewHost.cs`: Editor에서만 컴파일되는 임시 코루틴 호스트.
- `Editor/Cutscenes/CutscenePreviewSession.cs`: 명시적으로 검토한 19개 타입의 기존 재생 경로와 정리 연결.
  임의의 Play/Repair/MissionClear 메서드를 자동 실행하는 도구가 아니다.
- `CutscenePreviewSnapshot.cs`: 씬 Transform/부모/활성, 컴포넌트 활성, 카메라/Cinemachine/리깅,
  Animator 상태·파라미터, Renderer 머티리얼·PropertyBlock, 재질·볼륨·렌더러 Feature,
  RenderSettings, 오디오, 기존 파티클, Rigidbody, Director, 컨트롤러의 로컬 필드·목록을 저장/복원한다.
  선택 연출 및 그 연출이 소유한 보조 코루틴만 정리한다. 원래 있던 오브젝트는 보존하고 임시 카메라/페이드/효과/추가 컴포넌트를 제거한다.
  실제 씬/에셋을 저장하는 방식의 복구가 아니다.
- RootDiscovery의 렌더 콜백은 Cancel, 태양광 효과는 ForceCleanup/발광 정리,
  크레딧은 StopVideos/EndWaveShot으로 해제한 뒤 공통 상태를 복구한다.
- 기존 XR 프리팹의 ScreenFade/Stage1RestoreFlash 시각 요소만 재사용한다. 실제 HardwareRig/플레이어/Runner는 생성하지 않는다.
  원본 씬의 카메라 구도·샷 포인트·시간·조명·효과 설정은 수정하지 않는다.
  RootDiscovery의 임시 출력 카메라는 Preview에서 MainCamera 태그를 사용하지 않아 다른 XR 초기화 대기를 깨우지 않는다.
  XR poke 추종 컴포넌트는 데스크톱 Preview 동안만 멈추며 원래 활성 상태를 복구한다.
- 시작 시 XR 카메라를 기다리던 컨트롤러는 복구 후 대기를 재개한다. Stage1 Director 이벤트는 중복 구독을 방지한다.
- 600초 제한 및 실패 시 순차 재생 중단을 적용한다. 복구 결과/오류는 Console의 `[CutscenePreview]`와 상태 표시에서 확인한다.

## 원본 연출에 따른 제한

- RootDiscovery는 고정 Timeline이 아니라 실제 시작 시점에서 장애물을 검사하는 동적 경로다.
  데스크톱 초기 눈 위치는 기존 HostSpawnPoint + 1.6m이며 경로·충돌·속도 제한은 원본 그대로다.
  안전한 경로가 없으면 기존 fallback대로 이동을 줄이거나 생략한다. VR 양안 추적 결과를 재현하지 않는다.
- 밸브와 전기는 각각 소리/지속 효과이므로 3초 관찰 후 복구한다. 새로운 컷씬이나 시간을 원본 설정에 추가하지 않는다.
- 강 복원의 onShotStarted는 현재 실제 연결된 RisingWater.Play/AudioSource.Play만 Preview 허용한다.
  향후 다른 UnityEvent 리스너를 추가하면 안전성을 검토해 허용 목록을 갱신해야 한다.
- 엔딩의 감각 제약 영구 해제는 실제 플레이어/오디오 믹서를 위한 게임 동작이므로 Preview에서는 실행하지 않는다.
  엔딩의 원본 Timeline/배우/식생/소리/페이드는 그대로 재생한다.
- 원본 Stage2의 WaterMissionManager는 단독 Play에서 아직 Spawn되지 않은 장애물의 Cleared를 읽는 기존 오류가 있다.
  Preview 동안 Update 판정과 Demo 자동 완료 코루틴의 진행을 격리한다. Preview 밖의 원본 단독 Play 오류와 실제 멀티플레이 회귀는 별도 검증 대상이다.
- 실제 HMD/Quest와 2인 Fusion Host/Client 세션의 실기기 회귀는 이 데스크톱 Preview 검증에 포함되지 않는다.

## 실제 멀티플레이 미션 강제 클리어

`Editor/Cutscenes/MissionDebugControl.cs`가 담당한다. 플레이어 빌드에 포함되지 않는다.
Cutscene Manager 창 또는 Inspector 상단의 **실제 멀티플레이 미션 관리** 섹션에서 사용한다.

### 개요

실제 2인 Photon Fusion 세션에서 테스트 중 미션을 건너뛸 때 사용한다.
"강제 클리어" 버튼은 기존 정상 완료 경로(완료 플래그 → 이벤트 → 컷씬 → 다음 미션 활성화)를 그대로 거친다.
Preview와 달리 상태를 되돌리지 않는다.

### 보호 조건

- **Play Mode 전용**: Edit Mode / 일시정지 상태에서는 비활성.
- **State Authority 전용**: 해당 미션의 `NetworkObject` State Authority를 보유한 피어에서만 실행 가능. Client에서 보이는 버튼은 항상 비활성.
- **순서 보호**: 선행 미션·튜토리얼 완료 대기 조건을 충족해야 활성.
- **Busy 보호**: 현재 연출 재생 중 / 완료 동기화 대기 중이면 비활성.
- **쿨다운**: 2초 중복 명령 방지.

### 미션별 지원 목록

| Stage | 미션 | 강제 완료 방법 | 연출 |
|---|---|---|---|
| 1 | 발전기 수리 | `EditorCompleteWithPresentation()` → RPC 오디오 재생 | 별도 카메라 없음 |
| 1 | 정수 밸브 | `valve.CurrentAngle = 90f` → Update에서 stability 충족 → `isMissionClear` | 별도 카메라 없음 |
| 1 | 배전반 동시 조작 | `leverA/B.CurrentAngle = -170f` → Update에서 activated 충족 → `IsMissionClear` | LeverMissionManager 컷씬 |
| 2 | 수로 개방·연못 정화 | WaterMissionObstacle·SoilLump Despawn → AllCleared → PlaySequence | Mission1ClearCutscene |
| 2 | 수생식물 복원 | 각 PetalRhythmMission.ClearMission() | Stage2SkyCutscene |
| 2 | 나무 뿌리 찾기 | `RootMissionManager.DemoSkipFind()` | RootDiscoveryCutscene |
| 2 | 뿌리 활성화 1~3 | `RootMissionNet.ReportCleared(index)` (순서 엄수) | (마지막에) Stage2TeleporterCutscene |
| 3 | 태양광 패널 정상화 | `SolarMissionManager.EditorCompleteWithPresentation()` | SolarPanelRepairCutscene → SolarFacilityClearCutscene → Stage3TeleporterCutscene |
| 3 | 수변 복원 | `RiverbedMissionNet.DebugClearMission()` | Stage3RiverCutscene → WaterfrontTeleporterCutscene |
| 3 | 최종 장치 · 물 코어 | `WaterValveRotate.ApplyAngle(clearAngle − currentAngle)` → `IsCleared` | WaterCoreClearCutscene |
| 3 | 최종 장치 · 식물 코어 | `PlantCoreSeedButton.Press()` → `IsPressed` | PlantCoreClearCutscene |
| 3 | 최종 장치 · 전기 코어 | `SuccessCount = requiredSuccesses; IsRunning = false; IsClear = true` → 엔딩 체인 | GreenhouseClearCutscene → Stage3EndingCutscene → EndingCredits |

### 버튼 설명

- **현재 진행 미션 자동 식별 · 강제 클리어 + 연출 재생**: 조건을 충족하는 현재 미션이 하나라면 버튼 한 번으로 실행.
- **강제 클리어 + 연출 재생**: 개별 미션 패널의 기본 강제 클리어.
- **강제 클리어 + 연출 생략**: 별도 카메라 컷씬 없는 미션(발전기, 밸브)에서만 활성. 동작은 동일하며 "카메라 전환이 없다"는 명시 표시용이다.

### 한계

- 뿌리 활성화는 1 → 2 → 3 순서를 엄수해야 한다. `ActiveIndex`가 순서를 강제한다.
- 실제 2인 멀티플레이 완전 검증은 수행하지 않았다. VR·Quest 기기와 2인 Fusion 세션에서 별도 검증 필요.
- `MissionDebugAudit.Run()`(EditMode)으로 참조·카운트·차단 조건을 오프라인에서 사전 점검할 수 있다.

## 스테이지 전환 강제 실행

`Editor/Cutscenes/StageTransitionControl.cs`가 담당한다. 플레이어 빌드에 포함되지 않는다.
Cutscene Manager 창 또는 Inspector의 **스테이지 전환 관리** 섹션에서 사용한다.
"실제 멀티플레이 미션 관리" 섹션 아래, "독립 컷씬 Preview" Foldout 위에 위치한다.

### 개요

Stage1~2 테스트 중 선행 미션을 모두 완료한 뒤 다음 스테이지로 넘어가야 할 때 사용한다.
기존 Photon Fusion 씬 전환 경로(RPC → 연출 → `Runner.LoadScene`)를 그대로 거친다.
단순 `SceneManager.LoadScene`으로 우회하지 않는다.

### Stage1 → Stage2 (기차 출발)

- `TrainDepartureManager.BeginDeparture()` 호출. 이미 public API이므로 별도 에디터 메서드 없음.
- 전체 체인: `RPC_BeginDeparture` → `DepartureRoutine` → 문 닫기 → 오디오 → 스크롤 → 페이드 → `RPC_ReportReady` → `Runner.LoadScene("Stage2")`.
- 두 플레이어가 직접 기차에 탑승하지 않아도 강제 실행 가능(`TrainFloor` 탑승 판정 우회).

### Stage2 → Stage3 (텔레포터 전환)

- `Stage2ToStage3T.EditorForceTransition()` (`#if UNITY_EDITOR`) 호출.
- `IsUnlocked = true`, `IsActivated = true` 설정 후 `RPC_BeginTransition()` 직접 호출.
- 전체 체인: `TransitionRoutine` → 문 회전 → 오디오 → 페이드 → `RPC_ReportFaded` → `Runner.LoadScene("Stage3")`.
- `Stage2TeleporterCutscene` 재생 여부·플레이어 감지 영역 진입 여부와 무관하게 강제 실행 가능.

### Stage3 내부 구역 이동

Stage3 미션 관리 섹션 내에 텔레포터 카드가 인라인으로 삽입된다. 별도 "스테이지 전환 관리" 버튼 없음.

**태양광 → 수변 이동 (텔레포터 연출 재생 + 수변 이동)**
- `Stage3TeleporterCutscene.TryPlay()` 호출 → `static event CutsceneFinished` 구독 → 완료 후 `ZoneTeleporter.EditorForceTeleport()` 호출.
- `waterfrontCutsceneCompleted` 조건부 강제 설정, `IsActivated = true`, `RPC_BeginTeleport()` → 기존 `TeleportRoutine` → 두 플레이어 `waterfrontSpawnPoint`로 이동.
- **선행 조건**: 태양광 미션 완료(`SolarMissionManager.IsClear`).

**수변 → 온실 이동 (텔레포터 연출 재생 + 온실 이동)**
- `WaterfrontTeleporterCutscene.TryPlay()` 호출 → `static event CutsceneFinished` 구독 → 완료 후 `ZoneTeleporter.EditorForceTeleport()` 호출.
- `requiredWaterfrontCutscene` 잠금 해제 → `RPC_BeginTeleport()` → 두 플레이어 온실 스폰 위치로 이동.
- **선행 조건**: 수변 복원 미션 완료(`RiverbedMissionNet.missionComplete`).

**Stage3 미션 관리 순서**
1. 태양광 패널 정상화
2. 태양광 → 수변 이동
3. 수변 복원
4. 수변 → 온실 이동
5. 물 코어
6. 식물 코어
7. 전기 코어 → 엔딩

### Stage3 → 엔딩

별도 버튼 없음. 전기 코어 강제 클리어(미션 관리 섹션)가 `GreenhouseClearCutscene → Stage3EndingCutscene → EndingCredits` 엔딩 체인을 그대로 실행한다.

### 보호 조건

| 조건 | 내용 |
|---|---|
| Play Mode 전용 | Edit Mode / 일시정지 상태에서 비활성 |
| State Authority 전용 | Host 피어에서만 실행 가능 |
| 선행 미션 완료 | Stage1: 발전기·밸브·배전반 3개 모두, Stage2: `loadTriggered = false` |
| Busy 보호 | 연출 재생 중 비활성 |
| 쿨다운 | 2초 중복 명령 방지 |

### 한계

- Stage1 선행 미션 개별 완료 여부(발전기·밸브·배전반)를 확인하지만 `TutorialMissionManager` 단계 완료는 별도 확인하지 않는다.
- Stage2 선행 미션(수로·식물·뿌리 활성화)은 `loadTriggered` 가드만 확인한다. 실제 세션에서는 미션 관리 섹션으로 먼저 완료한 뒤 전환 버튼을 누를 것.
- 실제 2인 멀티플레이 완전 검증 미수행. VR·Quest 기기와 2인 Fusion 세션에서 별도 검증 필요.

## 검증 기록 (2026-12-15)

검증 상세는 DEVELOPMENT_STATUS.md의 같은 날짜 독립 Preview 확장 기록을 따른다.
씬 저장 diff는 이번 작업 시작 상태를 기준으로 관리 항목의 Preview 종류/설명만 변경했는지 확인한다.
기존 팀원 변경은 유지하며 commit/push/패키지 설치/버전 변경을 하지 않는다.

| 검증 | Stage1 | Stage2 | Stage3 |
|---|---:|---:|---:|
| 등록 수 | 5 | 6 | 12 |
| 순차 재생 자연 완료 | 4/4 | 4/4 | 11/11 |
| 개별 재생→중단→재재생→중단 | 지원 4개 모두 | 지원 4개 모두 | 지원 11개 모두 |
| 복구 Transform 비교 수 | 729 | 1,130 | 4,809 |
| 최종 Transform / 환경 차이 | 0 / 0 | 0 / 0 | 0 / 0 |
| 복구 예외 | 0 | 0 | 0 |
| 감시한 진행 이벤트 종류 / 발생 | 3종 / 0회 | 4종 / 0회 | 8종 / 0회 |

마지막 순차 검증 구간은 입장 시 기존 로그를 지운 뒤 Console의 신규 오류 0건을 확인했다.
개별 재생/중단 검사는 1배속, 일부 전체 순차 검사는 4배속을 사용했다(종료 후 1로 복구).
전체 19개 완료/복구는 상태·Console 검사이며, 모든 프레임의 시각적 동일성/실제 HMD 감수까지 한 것은 아니다.
로컬 검증 원본 로그는 `Library/CutscenePreview-*-stop-replay.txt`,
`Library/CutscenePreview-*-final-sequence.txt`, `Library/CutscenePreview-*-environment-final.txt`에 남긴다.
해당 Library 파일은 Git 관리 대상이 아니다.
