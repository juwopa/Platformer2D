# Platformer2D

Unity 6 기반 2D 플랫포머 프로젝트.
플레이어 이동/점프, 목숨, 점수, 함정을 구현했습니다.

## 기본 로직 : 이동 & 점프 (PlayerMotorPlatformer2D.cs)

- **좌우 이동**: 새 Input System 기반(WASD/방향키/게임패드), 가속/감속 적용
- **점프**: 코요테 타임 + 점프 버퍼 지원, `Max Jump Speed`로 최고 상승 속도 상한 고정, 점프 버튼을 누른 정도로 속도를 조절해서 점프, `Air Move Multiplier`로 공중에서의 도약 거리 조절
- **벽 붙음 방지**: 마찰 0인 Physics Material 2D를 코드로 자동 적용해, 벽에 붙어 안 떨어지는 문제 해결

## 목숨 & 게임오버 / 클리어

- **목숨 시스템**: 시작 목숨(기본 3개), Deadline에 닿아 죽으면 1개 감소 후 시작 지점에서 재시작
- **게임오버**: 목숨을 모두 소진하면 GameOverUI 표시, 이동/조작 잠금
- **재시작(R키)**: 게임오버 상태에서 R키를 누르면 씬을 다시 불러와 점수/목숨/메달 등 전부 초기화해서 재시작
- **게임 클리어**: ClearSpot에 닿으면 GameClearUI 표시. R로 재시작 가능

## 점수 & 메달 (ScoreManager.cs / Medal.cs)

- **ScoreManager**: 싱글톤으로 점수를 관리하고 TextMeshProUGUI에 실시간 표시
- **Medal**: 플레이어가 닿으면 점수 추가 후 메달 오브젝트 제거

## 함정 - 가시 (Spike.cs)

- 정해진 주기로 튀어나왔다 들어갔다 반복 (Kinematic Rigidbody2D + MovePosition으로 이동해 물리 트리거 감지 보장)
- 튀어나와 있는 동안에만 피격 판정 활성화
- 맞으면 **경직(Hitstun)** + **좌우 넉백** 적용 (플레이어가 가시 위에 서 있다가 튀어나오는 경우까지 감지)
