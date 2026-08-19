using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using TMPro;

// PlayerDash/PlayerJump도 같은 Rigidbody2D의 속도를 FixedUpdate에서 건드리므로,
// 이 모터가 항상 먼저 실행되도록 순서를 고정한다(먼저 실행돼야 MovementLocked에 의한
// 강제 정지가 대시/점프의 속도 설정보다 먼저 처리되고, 나중에 덮어쓰이지 않는다).
/// <summary>
/// 플레이어의 2D 좌우 이동과 접지(바닥) 판정, 바라보는 방향을 담당하는 핵심 이동 컴포넌트.
/// 다른 컴포넌트(PlayerDash, AttackGuardMovementLock 등)가 공유할 수 있는 소스 기반
/// 이동 잠금(LockMovement/UnlockMovement)과 배율 시스템을 제공하여, 실수로 다른 시스템의
/// 잠금을 해제하는 버그를 원천 차단한다.
/// 입력은 새 Unity Input System을 통해 이 컴포넌트가 직접 읽어 MoveX에 반영하며,
/// 점프(코요테 타임 + 점프 버퍼 포함)도 여기서 함께 처리한다.
/// </summary>
[DefaultExecutionOrder(-100)]
[RequireComponent(typeof(Rigidbody2D))] // Rigidbody2D 자동 추가
public class PlayerMotorPlatformer2D : MonoBehaviour
{
    [Header("Move")]
    [SerializeField] private float moveSpeed = 8f; // 최대 이동 속도
    [SerializeField] private float accel = 60f; // 가속도 (목표 속도로 빨리 도달)
    [SerializeField] private float decel = 70f; // 감속도 (입력 없을 때 멈추는 속도)
    [Range(0f, 1f)]
    [SerializeField] private float airMoveMultiplier = 0.6f; // 공중에서의 기본 이동 배율 (1보다 낮추면 점프 도약 거리가 짧아짐)

    [Header("Ground Check")]
    [SerializeField] private Transform groundCheck; // 바닥 체크 위치
    [SerializeField] private LayerMask groundMask;  // 바닥으로 판정할 레이어
    [SerializeField] private float groundCheckRadius = 0.12f; // 체크 반지름

    [Header("Jump")]
    [SerializeField] private float jumpForce = 14f; // 점프 시 즉시 적용할 Y속도
    [SerializeField] private float maxJumpSpeed = 14f; // 점프 상승 속도의 최대 한도. jumpForce가 이보다 커도 이 값을 넘지 않음
    [SerializeField][Range(0f, 1f)] private float jumpCutMultiplier = 0.5f; // 점프 버튼을 일찍 떼면(숏 점프) 상승 속도에 곱해줄 배율
    [SerializeField] private float coyoteTime = 0.1f; // 바닥에서 떨어진 직후에도 점프를 허용하는 유예시간(초)
    [SerializeField] private float jumpBufferTime = 0.1f; // 착지 직전 미리 누른 점프 입력을 기억해두는 시간(초)

    [Header("Debug")]
    [Tooltip("이동/점프 디버그용 Debug.Log를 콘솔에 출력할지 여부. 문제 원인을 찾은 뒤에는 꺼두세요.")]
    [SerializeField] private bool enableDebugLogs = true;

    [Header("Game Over")]
    [Tooltip("Deadline에 닿았을 때 활성화할 게임오버 UI. 씬에 미리 만들어두고 평소엔 비활성화 상태로 두세요.")]
    [SerializeField] private GameObject gameOverUI;

    [Header("Game Clear")]
    [SerializeField] private GameObject gameClearUI;

    [Header("Lives")]
    [Tooltip("시작 목숨 개수. Dead 상태가 되면 1씩 줄어들고, 0이 되면 진짜 게임오버가 됩니다.")]
    [SerializeField] private int startingLives = 3;
    [Tooltip("죽었을 때(목숨이 남아있는 경우) 되돌아갈 시작 지점. 비워두면 씬 시작 시 플레이어의 처음 위치를 그대로 사용합니다.")]
    [SerializeField] private Transform spawnPoint;
    [Tooltip("남은 목숨을 표시할 TMP 텍스트 (선택사항)")]
    [SerializeField] private TextMeshProUGUI livesText;
    [Tooltip("남은 목숨 앞에 붙일 접두어")]
    [SerializeField] private string livesPrefix = "Lives: ";

    private int currentLives;
    private Vector3 spawnPosition;

    private bool isDead; // 목숨을 모두 소진해 완전히 게임오버 상태가 되었는지 (중복 실행 방지용)
    private bool movementLockLogged; // MovementLocked 로그가 매 프레임 반복 출력되는 것을 막기 위한 플래그

    [Header("Hitstun / Knockback")]
    [Tooltip("가시 등에 맞았을 때 이동/점프 입력을 무시하는 경직 시간(초)")]
    [SerializeField] private float hitstunDuration = 0.3f;

    private float hitstunTimer; // 0보다 크면 경직 중 (입력 무시, 넉백 속도는 그대로 물리에 맡김)

    [Header("Input (New Input System)")]
    [Tooltip("프로젝트에 Input Actions 에셋이 있다면 Vector2 타입의 Move 액션을 여기에 연결하세요. " +
             "비워두면 WASD/방향키/게임패드 좌스틱을 자동으로 바인딩한 내장 액션을 사용합니다.")]
    [SerializeField] private InputActionReference moveActionReference;

    [Tooltip("프로젝트에 Input Actions 에셋이 있다면 Button 타입의 Jump 액션을 여기에 연결하세요. " +
             "비워두면 스페이스바/게임패드 A(South) 버튼을 자동으로 바인딩한 내장 액션을 사용합니다.")]
    [SerializeField] private InputActionReference jumpActionReference;

    private InputAction moveAction;
    private bool ownsMoveAction; // 내장 액션을 직접 생성했는지 여부 (Dispose 책임 판단용)

    private InputAction jumpAction;
    private bool ownsJumpAction;
    private float coyoteTimer;      // 0보다 크면 "아직 점프 가능한 유예시간 중"
    private float jumpBufferTimer;  // 0보다 크면 "최근에 점프 입력이 들어왔음"

    public Rigidbody2D Rb { get; private set; } // 외부에서 읽기만 가능, 내부에서만 세팅

    public float MoveX { get; set; }    // Input System에서 읽은 값이 매 프레임 채워짐. 필요 시 외부에서 강제로 덮어쓸 수도 있음(예: 컷씬)

    [SerializeField] private float maxMoveMultiplier = 3f;  // 배율 최대값을 인스펙터에서 조절 가능하게 함

    // [초급자 유지보수 개선: 소스 기반 잠금 관리]
    // 잠금을 건 주체(소스 객체)들을 Set으로 보관하여, 모든 주체가 잠금을 해제해야만 이동이 풀립니다.
    private readonly HashSet<object> movementLockSources = new();
    private bool legacyMovementLocked; // 하위 호환용 레거시 플래그

    /// <summary>
    /// 이동 잠금 여부. 소스 기반 LockMovement/UnlockMovement를 권장하지만, 레거시 호환성을 위해 유지합니다.
    /// </summary>
    public bool MovementLocked
    {
        get => movementLockSources.Count > 0 || legacyMovementLocked;
        set => legacyMovementLocked = value;
    }

    /// <summary>
    /// [권장] 특정 소스(컴포넌트/시스템)의 이름으로 이동을 잠급니다. (예: motor.LockMovement(this))
    /// </summary>
    public void LockMovement(object source)
    {
        if (source == null) return;
        movementLockSources.Add(source);
    }

    /// <summary>
    /// [권장] 특정 소스가 걸어둔 이동 잠금만 안전하게 해제합니다. (예: motor.UnlockMovement(this))
    /// 다른 컴포넌트가 걸어둔 잠금은 건드리지 않으므로 안전합니다.
    /// </summary>
    public void UnlockMovement(object source)
    {
        if (source == null) return;
        movementLockSources.Remove(source);
    }

    public bool IsMovementLockedBy(object source) => source != null && movementLockSources.Contains(source);

    // [이동 배율 슬롯]
    private float externalMoveMultiplier = 1f;  // 이동 배율(가드 등 임시 상태가 여닫음)
    private float partMoveMultiplier = 1f;      // 부품 등 영구 강화 배율
    private float partJumpDistanceMultiplier = 1f; // 공중에서만 추가로 곱해지는 배율(점프 거리 증가 부품용)
    private readonly Dictionary<object, float> dynamicMoveMultipliers = new(); // [추가] 소스별 동적 배율 딕셔너리

    public float ExternalMoveMultiplier
    {
        get => externalMoveMultiplier;
        set => externalMoveMultiplier = Mathf.Clamp(value, 0f, maxMoveMultiplier);
    }

    public float PartMoveMultiplier
    {
        get => partMoveMultiplier;
        set => partMoveMultiplier = Mathf.Clamp(value, 0f, maxMoveMultiplier);
    }

    public float PartJumpDistanceMultiplier
    {
        get => partJumpDistanceMultiplier;
        set => partJumpDistanceMultiplier = Mathf.Clamp(value, 0f, maxMoveMultiplier);
    }

    /// <summary>
    /// [추가] 임의의 시스템에서 독립적인 이동속도 배율을 등록합니다. (슬로우 장판, 버프 등)
    /// </summary>
    public void SetMoveMultiplier(object source, float multiplier)
    {
        if (source == null) return;
        dynamicMoveMultipliers[source] = Mathf.Max(0f, multiplier);
    }

    /// <summary>
    /// [추가] 등록했던 이동속도 배율을 제거합니다.
    /// </summary>
    public void RemoveMoveMultiplier(object source)
    {
        if (source == null) return;
        dynamicMoveMultipliers.Remove(source);
    }

    public bool IsHitstunned => hitstunTimer > 0f;

    /// <summary>
    /// 가시 등 위험 요소에 맞았을 때 호출한다. 정해진 시간(hitstunDuration 또는 duration 인자) 동안
    /// 이동/점프 입력을 무시하고, 그 대신 knockDir 방향으로 즉시 속도를 부여해 밀려나게 한다.
    /// </summary>
    /// <param name="knockDir">넉백 방향 (정규화하지 않아도 됨, 내부에서 정규화함)</param>
    /// <param name="knockForce">넉백 속도 크기</param>
    /// <param name="duration">경직 시간(초). 0 이하로 넘기면 hitstunDuration(인스펙터 값)을 사용</param>
    public void ApplyHitstunAndKnockback(Vector2 knockDir, float knockForce, float duration = 0f)
    {
        if (Rb == null || isDead)
        {
            if (enableDebugLogs)
                Debug.Log($"[PlayerMotor] ApplyHitstunAndKnockback 무시됨 (Rb={(Rb != null ? "OK" : "NULL")}, isDead={isDead})", this);
            return; // Rb가 없거나 이미 게임오버 상태면 무시
        }

        hitstunTimer = duration > 0f ? duration : hitstunDuration;
        Rb.linearVelocity = knockDir.normalized * knockForce; // 즉시 넉백 속도로 덮어씀

        if (enableDebugLogs)
            Debug.Log($"[PlayerMotor] 피격! 넉백 방향={knockDir.normalized}, 속도={knockForce}, 경직={hitstunTimer:F2}초", this);
    }

    private float GetDynamicMultiplier()
    {
        if (dynamicMoveMultipliers.Count == 0) return 1f;
        float total = 1f;
        foreach (var mul in dynamicMoveMultipliers.Values)
            total *= mul;
        return total;
    }

    public bool Grounded { get; private set; }  // 현재 바닥에 닿아있는지 여부
    public int Facing { get; private set; } = 1;    // 바라보는 방향 (1 = 오른쪽, -1 = 왼쪽)

    void Awake()
    {
        Rb = GetComponent<Rigidbody2D>();   // 시작 시 Rigidbody2D 참조 캐싱
        if (Rb == null)
            Debug.LogError($"[PlayerMotorPlatformer2D] '{name}'에 Rigidbody2D 컴포넌트가 없습니다.", this);
        else
            ApplyNoFrictionMaterial(); // 벽에 붙어버리는 마찰 문제 방지 (아래 함수 설명 참고)

        SetupMoveAction();
        SetupJumpAction();

        currentLives = startingLives; // 목숨 초기화
        spawnPosition = spawnPoint != null ? spawnPoint.position : transform.position; // 리스폰 위치 기억
        UpdateLivesText();

        if (enableDebugLogs)
        {
            Debug.Log($"[PlayerMotor] Awake: Rb={(Rb != null ? "OK" : "NULL")}, " +
                      $"groundCheck={(groundCheck != null ? groundCheck.name : "NULL(!)")}, " +
                      $"groundMask={groundMask.value}(0이면 레이어 미설정), " +
                      $"moveAction={(moveAction != null ? "OK" : "NULL")}, " +
                      $"jumpAction={(jumpAction != null ? "OK" : "NULL")}", this);
        }
    }

    // Move 액션 준비: Inspector에 연결된 InputActionReference가 있으면 그것을 쓰고,
    // 없으면 WASD/방향키/게임패드 좌스틱을 바인딩한 내장 액션을 만들어 사용한다.
    void SetupMoveAction()
    {
        if (moveActionReference != null && moveActionReference.action != null)
        {
            moveAction = moveActionReference.action;
            ownsMoveAction = false;
            return;
        }

        moveAction = new InputAction(name: "Move", type: InputActionType.Value, expectedControlType: "Vector2");
        moveAction.AddCompositeBinding("2DVector")
            .With("Up", "<Keyboard>/w")
            .With("Down", "<Keyboard>/s")
            .With("Left", "<Keyboard>/a")
            .With("Right", "<Keyboard>/d");
        moveAction.AddCompositeBinding("2DVector")
            .With("Up", "<Keyboard>/upArrow")
            .With("Down", "<Keyboard>/downArrow")
            .With("Left", "<Keyboard>/leftArrow")
            .With("Right", "<Keyboard>/rightArrow");
        moveAction.AddBinding("<Gamepad>/leftStick");
        ownsMoveAction = true;
    }

    // Jump 액션 준비: 에셋 연결이 없으면 스페이스바/게임패드 South 버튼을 기본 바인딩으로 사용한다.
    void SetupJumpAction()
    {
        if (jumpActionReference != null && jumpActionReference.action != null)
        {
            jumpAction = jumpActionReference.action;
            ownsJumpAction = false;
            return;
        }

        jumpAction = new InputAction(name: "Jump", type: InputActionType.Button);
        jumpAction.AddBinding("<Keyboard>/space");
        jumpAction.AddBinding("<Gamepad>/buttonSouth");
        ownsJumpAction = true;
    }

    void OnEnable()
    {
        moveAction?.Enable();

        jumpAction?.Enable();
        if (jumpAction != null)
        {
            jumpAction.performed += OnJumpPerformed;
            jumpAction.canceled += OnJumpCanceled; // 버튼을 뗀 순간(숏 점프 처리용)
        }
    }

    void OnDisable()
    {
        moveAction?.Disable();

        if (jumpAction != null)
        {
            jumpAction.performed -= OnJumpPerformed;
            jumpAction.canceled -= OnJumpCanceled;
        }
        jumpAction?.Disable();
    }

    void OnDestroy()
    {
        // 내장 액션(에셋 연결 안 한 경우)만 이 컴포넌트가 소유하므로 직접 정리한다.
        if (ownsMoveAction)
            moveAction?.Dispose();
        if (ownsJumpAction)
            jumpAction?.Dispose();
    }

    // 점프 버튼이 눌린 순간을 기록만 해두고, 실제 점프 적용은 FixedUpdate에서 접지 상태와 함께 판단한다
    // (착지 직전에 미리 누른 입력도 jumpBufferTime 동안은 살아있어 점프가 씹히지 않는다).
    void OnJumpPerformed(InputAction.CallbackContext ctx)
    {
        jumpBufferTimer = jumpBufferTime;
        if (enableDebugLogs)
            Debug.Log($"[PlayerMotor] 점프 입력 감지 (jumpBufferTimer={jumpBufferTimer:F2})", this);
    }

    // 점프 버튼을 일찍 떼면(오래 누르지 않으면) 아직 상승 중인 속도를 줄여 숏 점프를 만든다.
    // 반대로 버튼을 길게 눌러도 최고 상승 속도는 FixedUpdate에서 maxJumpSpeed로 이미 한도가 걸려 있으므로
    // "누르고 있으면 계속 더 높이 올라가는" 문제는 발생하지 않는다.
    void OnJumpCanceled(InputAction.CallbackContext ctx)
    {
        if (Rb == null || Rb.linearVelocity.y <= 0f) return; // 이미 하강 중이면 손대지 않음

        float cutVy = Rb.linearVelocity.y * jumpCutMultiplier;
        Rb.linearVelocity = new Vector2(Rb.linearVelocity.x, cutVy);

        if (enableDebugLogs)
            Debug.Log($"[PlayerMotor] 점프 버튼 뗌 → 숏 점프 적용 (vy: {Rb.linearVelocity.y:F2} -> {cutVy:F2})", this);
    }

    void OnValidate()
    {
        // 인스펙터에서 groundCheck 안 넣었을 때 경고 출력
        if (groundCheck == null)
            Debug.LogWarning($"{name}: GroundCheck가 설정되지 않았습니다.", this);

        // 값 방어
        moveSpeed = Mathf.Max(0f, moveSpeed);
        accel = Mathf.Max(0f, accel);
        decel = Mathf.Max(0f, decel);
        groundCheckRadius = Mathf.Max(0.01f, groundCheckRadius);
        maxMoveMultiplier = Mathf.Max(0f, maxMoveMultiplier);
        maxJumpSpeed = Mathf.Max(0f, maxJumpSpeed);
        jumpCutMultiplier = Mathf.Clamp01(jumpCutMultiplier);
        airMoveMultiplier = Mathf.Clamp01(airMoveMultiplier);
        startingLives = Mathf.Max(1, startingLives);
    }

    void Update()
    {
        // 게임오버 상태에서 R키를 누르면 점수/목숨을 포함해 씬 전체를 다시 불러와 처음부터 새로 시작한다.
        if (isDead && Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
        {
            RestartGame();
            return;
        }

        // Input System에서 좌우 입력을 읽어 MoveX에 반영 (Y는 2D 좌우 이동에서 사용하지 않음)
        if (moveAction != null)
            MoveX = moveAction.ReadValue<Vector2>().x;

        // 이동 입력이 실제로 들어오는지 확인용 (입력이 전혀 안 찍히면 Input Action/바인딩 문제)
        if (enableDebugLogs && Mathf.Abs(MoveX) > 0.01f)
            Debug.Log($"[PlayerMotor] Update: MoveX={MoveX:F2} MovementLocked={MovementLocked}", this);

        // 입력이 있을 때만 방향 갱신, 입력이 0이면 기존 방향 유지
        if (!MovementLocked && Mathf.Abs(MoveX) > 0.01f)
            Facing = MoveX > 0 ? 1 : -1;

        // 코요테 타임: 바닥에 있으면 항상 최댓값으로 리필, 떨어지면 서서히 소진
        coyoteTimer = Grounded ? coyoteTime : coyoteTimer - Time.deltaTime;

        // 점프 버퍼: 점프 입력이 들어온 뒤 일정 시간 동안만 "대기 중"으로 유지
        if (jumpBufferTimer > 0f)
            jumpBufferTimer -= Time.deltaTime;
    }

    void FixedUpdate()
    {
        if (Rb == null) return;

        bool wasGrounded = Grounded;
        Grounded = IsGrounded();    // 매 프레임 바닥 체크

        if (enableDebugLogs && Grounded != wasGrounded)
            Debug.Log($"[PlayerMotor] Grounded 상태 변경: {wasGrounded} -> {Grounded}", this);

        if (MovementLocked) // 이동이 잠겨 있으면 X속도 0으로 고정
        {
            // 잠긴 상태가 유지되는 동안 매 프레임 로그가 찍혀 콘솔이 도배되는 것을 막기 위해,
            // "잠기는 순간" 한 번만 로그를 남긴다.
            if (enableDebugLogs && !movementLockLogged)
                Debug.Log("[PlayerMotor] MovementLocked=true → 이동/점프 무시하고 X속도 0 고정", this);
            movementLockLogged = true;
            Rb.linearVelocity = new Vector2(0f, Rb.linearVelocity.y);
            return;
        }
        movementLockLogged = false;

        if (hitstunTimer > 0f) // 가시 등에 맞아 경직 중이면 입력을 무시하고 넉백 속도를 그대로 물리에 맡긴다
        {
            if (enableDebugLogs)
                Debug.Log($"[PlayerMotor] 경직 중... 남은 시간={hitstunTimer:F2}, 현재 velocity={Rb.linearVelocity}", this);
            hitstunTimer -= Time.fixedDeltaTime;
            return; // Rb.linearVelocity를 건드리지 않아야 ApplyHitstunAndKnockback에서 준 속도와 중력이 그대로 유지됨
        }

        // 공중에서는 airMoveMultiplier로 기본 이동 속도를 줄여 점프 도약 거리를 제어하고,
        // 점프 거리 증가 부품(PartJumpDistanceMultiplier)은 그 위에 추가로 곱해 적용한다.
        float airMultiplier = Grounded ? 1f : airMoveMultiplier * PartJumpDistanceMultiplier;
        float totalMul = ExternalMoveMultiplier * PartMoveMultiplier * GetDynamicMultiplier() * airMultiplier;
        float targetX = MoveX * moveSpeed * Mathf.Clamp(totalMul, 0f, maxMoveMultiplier); // 최종 속도 계산

        float vx = Rb.linearVelocity.x; // 현재 X속도
        float rate = Mathf.Abs(targetX) > 0.01f ? accel : decel;    // 목표 속도가 있으면 가속, 없으면 감속
        vx = Mathf.MoveTowards(vx, targetX, rate * Time.fixedDeltaTime);     // 현재 속도를 목표 속도로 부드럽게 이동

        float vy = Rb.linearVelocity.y;

        // 코요테 타임 + 점프 버퍼가 둘 다 살아있을 때만 점프 발동 (둘 중 하나라도 0이면 무시)
        if (jumpBufferTimer > 0f && coyoteTimer > 0f)
        {
            vy = Mathf.Min(jumpForce, maxJumpSpeed); // jumpForce가 얼마든 maxJumpSpeed를 넘지 않도록 한도 적용
            jumpBufferTimer = 0f;
            coyoteTimer = 0f; // 공중에서 두 번 점프하지 않도록 즉시 소진

            if (enableDebugLogs)
                Debug.Log($"[PlayerMotor] 점프 발동! vy={vy:F2}", this);
        }
        else if (enableDebugLogs && jumpBufferTimer > 0f && coyoteTimer <= 0f)
        {
            // 점프 입력은 있었지만 코요테 타임이 이미 끝나 무시된 경우 (바닥/그라운드체크 설정 의심)
            Debug.Log($"[PlayerMotor] 점프 입력 있었지만 무시됨 (coyoteTimer={coyoteTimer:F2}, Grounded={Grounded})", this);
        }

        Rb.linearVelocity = new Vector2(vx, vy);   // 최종 속도 적용
    }

    // 벽에 붙어버리는 문제 해결용: 기본 Physics Material 2D는 마찰(Friction)이 있어서,
    // 벽 쪽으로 이동 입력을 계속 넣고 있으면 그 마찰이 수직 방향으로도 작용해 중력을 상쇄시켜
    // 마치 벽에 붙어서 안 떨어지는 것처럼 보인다. 마찰이 0인 머티리얼을 코드로 만들어 붙여서
    // 인스펙터 설정과 상관없이 항상 마찰 없는 상태를 보장한다.
    void ApplyNoFrictionMaterial()
    {
        var noFriction = new PhysicsMaterial2D("PlayerNoFriction")
        {
            friction = 0f,
            bounciness = 0f
        };
        Rb.sharedMaterial = noFriction; // Rigidbody2D에 붙이면 여기 달린 모든 Collider2D에 적용됨

        if (enableDebugLogs)
            Debug.Log("[PlayerMotor] 마찰 0인 Physics Material 2D를 Rigidbody2D에 적용했습니다 (벽에 붙는 문제 방지).", this);
    }

    bool IsGrounded()
    {
        if (groundCheck == null) return false;  // groundCheck가 비어있으면 false 반환

        return Physics2D.OverlapCircle(
            groundCheck.position,
            groundCheckRadius,
            groundMask
        ) != null;  // 지정 위치에서 원형으로 콜라이더 겹침 체크, groundMask에 포함된 레이어만 감지
    }

    void OnDrawGizmosSelected() // 디버그용
    {
        if (groundCheck == null) return;
        Gizmos.color = Color.green; // 색 지정
        Gizmos.DrawWireSphere(groundCheck.position, groundCheckRadius); // 씬 뷰에서 ground 체크 범위 시각화
    }

    // Deadline 태그가 붙은 트리거에 닿으면 사망 처리한다.
    // (플레이어 또는 Deadline 쪽 Collider2D 중 하나는 Is Trigger가 체크되어 있어야 이 콜백이 호출됨)
    void OnTriggerEnter2D(Collider2D other)
    {
        if (enableDebugLogs)
            Debug.Log($"[PlayerMotor] OnTriggerEnter2D: '{other.name}' (tag={other.tag})와 접촉", this);

        if (other.CompareTag("Deadline"))
            Die();
        if (other.CompareTag("ClearSpot"))
            Clear();
    }

    /// <summary>
    /// 사망 처리. 목숨이 남아있으면 시작 지점에서 다시 시작하고, 목숨을 다 썼으면 GameOverUI를 켠다.
    /// isDead는 "완전히 게임오버된 상태"만 의미하므로, 목숨이 남아있는 동안은 계속 죽었다 살았다 할 수 있다.
    /// </summary>
    void Die()
    {
        if (isDead) return; // 이미 완전히 게임오버된 상태면 무시

        currentLives--;
        UpdateLivesText();

        if (enableDebugLogs)
            Debug.Log($"[PlayerMotor] Die() 호출됨 - 남은 목숨: {currentLives}", this);

        if (currentLives > 0)
        {
            Respawn(); // 목숨이 남아있으면 시작 지점에서 재시작
        }
        else
        {
            isDead = true; // 목숨을 다 써서 완전히 게임오버로 전환 (중복 방지)
            LockMovement(this); // 더 이상 조작되지 않도록 이동/점프 잠금

            if (gameOverUI != null)
                gameOverUI.SetActive(true); // 게임오버 화면 표시
            else if (enableDebugLogs)
                Debug.LogWarning($"[PlayerMotor] gameOverUI가 인스펙터에 연결되지 않았습니다.", this);

            if (enableDebugLogs)
                Debug.Log("[PlayerMotor] 목숨을 모두 소진 - 게임오버 (R키로 재시작 가능)", this);
        }
    }

    /// <summary>
    /// 목숨이 남아있는 상태에서 죽었을 때, 시작 지점으로 되돌리고 계속 플레이할 수 있게 한다.
    /// </summary>
    void Respawn()
    {
        Rb.linearVelocity = Vector2.zero; // 속도 초기화 (관성으로 인한 이상 동작 방지)
        transform.position = spawnPosition; // 시작 지점으로 이동

        if (enableDebugLogs)
            Debug.Log($"[PlayerMotor] Respawn() - 시작 지점({spawnPosition})으로 복귀", this);
    }

    void UpdateLivesText()
    {
        if (livesText != null)
            livesText.text = $"{livesPrefix}{Mathf.Max(0, currentLives)}";
    }

    /// <summary>
    /// GameOver 상태에서 R키를 누르면 호출된다. 현재 씬을 다시 불러와
    /// 점수(ScoreManager)와 목숨(currentLives), 플레이어 위치, 메달 등 모든 것을 처음 상태로 되돌린다.
    /// </summary>
    void RestartGame()
    {
        if (enableDebugLogs)
            Debug.Log("[PlayerMotor] RestartGame() - 씬을 다시 불러와 처음부터 시작합니다.", this);

        Scene currentScene = SceneManager.GetActiveScene();
        SceneManager.LoadScene(currentScene.buildIndex);
    }

    void Clear()
    {
        if (isDead) return; // 이미 게임이 끝난 상태면 중복 실행 방지
        isDead = true;

        LockMovement(this); // 더 이상 조작되지 않도록 이동/점프 잠금

        if (gameClearUI != null)
            gameClearUI.SetActive(true); // 게임 클리어 화면 표시
        else if (enableDebugLogs)
            Debug.LogWarning($"[PlayerMotor] gameClearUI가 인스펙터에 연결되지 않았습니다.", this);

        if (enableDebugLogs)
            Debug.Log("[PlayerMotor] Clear() 호출됨 - ClearSpot에 닿아 게임 클리어 처리", this);
    }
}