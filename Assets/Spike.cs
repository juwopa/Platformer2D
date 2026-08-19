using System.Collections;
using UnityEngine;

/// <summary>
/// 발판에서 튀어나왔다가 들어갔다가를 반복하는 가시.
/// 튀어나와 있는 동안에만 플레이어에게 경직(히트스턴)과 넉백을 준다.
/// 이 오브젝트의 Collider2D는 Is Trigger로 설정해야 한다.
///
/// [중요] Rigidbody2D가 없는 Collider2D는 Unity 2D 물리에서 "정적(static)" 콜라이더로 취급된다.
/// 정적 콜라이더를 transform으로 매 프레임 직접 옮기면 트리거 감지가 제대로 안 되는 경우가 많아서,
/// 이 스크립트는 Rigidbody2D를 Kinematic으로 붙이고 MovePosition으로 움직인다.
/// </summary>
[RequireComponent(typeof(Collider2D))]
[RequireComponent(typeof(Rigidbody2D))]
public class Spike : MonoBehaviour
{
    [Header("가시 움직임")]
    [Tooltip("들어가 있는 상태로 대기하는 시간(초)")]
    [SerializeField] private float retractedWait = 1f;
    [Tooltip("튀어나와 있는 상태로 대기하는 시간(초)")]
    [SerializeField] private float extendedWait = 1f;
    [Tooltip("튀어나오고 들어가는 동작 자체에 걸리는 시간(초)")]
    [SerializeField] private float moveDuration = 0.15f;
    [Tooltip("튀어나왔을 때 처음 위치에서 얼마나 이동할지 (로컬 좌표 기준 오프셋)")]
    [SerializeField] private Vector3 extendedLocalOffset = new Vector3(0f, 0.5f, 0f);

    [Header("피격 효과")]
    [Tooltip("넉백으로 밀어낼 속도 크기")]
    [SerializeField] private float knockbackForce = 12f;
    [Tooltip("맞았을 때 플레이어가 경직하는 시간(초). 0 이하면 플레이어 쪽 기본값(hitstunDuration)을 사용")]
    [SerializeField] private float hitstunDuration = 0f;
    [Tooltip("플레이어로 인식할 태그")]
    [SerializeField] private string playerTag = "Player";

    [Header("Debug")]
    [Tooltip("가시 상태 전환/충돌 판정 과정을 콘솔에 출력할지 여부")]
    [SerializeField] private bool enableDebugLogs = true;

    private Vector3 retractedLocalPos;
    private Vector3 extendedLocalPos;
    private bool isExtended; // 지금 가시가 튀어나와 있는 상태인지 (이때만 피격 판정)
    private bool hasHitThisExtension; // 이번에 튀어나와 있는 동안 이미 때렸는지 (중복 히트/OnTriggerStay 스팸 방지)
    private Rigidbody2D rb;

    void Start()
    {
        retractedLocalPos = transform.localPosition;
        extendedLocalPos = retractedLocalPos + extendedLocalOffset;

        rb = GetComponent<Rigidbody2D>();
        rb.bodyType = RigidbodyType2D.Kinematic; // 물리 힘의 영향을 받지 않고, 코드로만 위치를 옮긴다
        rb.gravityScale = 0f;

        Collider2D col = GetComponent<Collider2D>();
        if (enableDebugLogs)
            Debug.Log($"[Spike] Start: collider={(col != null ? col.GetType().Name : "NULL")}, " +
                      $"isTrigger={(col != null ? col.isTrigger.ToString() : "N/A")}, " +
                      $"rigidbody2D bodyType={rb.bodyType}, " +
                      $"retractedLocalPos={retractedLocalPos}, extendedLocalPos={extendedLocalPos}", this);

        if (col != null && !col.isTrigger)
            Debug.LogWarning("[Spike] Collider2D의 Is Trigger가 체크되어 있지 않습니다. OnTriggerEnter2D가 호출되지 않을 수 있습니다.", this);

        StartCoroutine(SpikeCycle());
    }

    // 대기(들어감) -> 튀어나옴 -> 대기(튀어나옴) -> 들어감 을 무한 반복
    IEnumerator SpikeCycle()
    {
        while (true)
        {
            isExtended = false;
            if (enableDebugLogs) Debug.Log("[Spike] 상태: 들어감 (대기 시작)", this);
            yield return new WaitForSeconds(retractedWait);

            yield return MoveOverTime(retractedLocalPos, extendedLocalPos, moveDuration);
            isExtended = true;
            hasHitThisExtension = false; // 새로 튀어나올 때마다 다시 한 번 때릴 수 있게 초기화
            if (enableDebugLogs) Debug.Log("[Spike] 상태: 튀어나옴 (피격 판정 활성화)", this);
            yield return new WaitForSeconds(extendedWait);

            yield return MoveOverTime(extendedLocalPos, retractedLocalPos, moveDuration);
        }
    }

    IEnumerator MoveOverTime(Vector3 from, Vector3 to, float duration)
    {
        if (duration <= 0f)
        {
            MoveToLocalPosition(to);
            yield break;
        }

        float t = 0f;
        while (t < duration)
        {
            t += Time.deltaTime;
            MoveToLocalPosition(Vector3.Lerp(from, to, t / duration));
            yield return null;
        }
        MoveToLocalPosition(to);
    }

    // 로컬 좌표(부모 기준 오프셋)를 월드 좌표로 바꿔서 Rigidbody2D.MovePosition으로 옮긴다.
    // (transform.position을 직접 대입하지 않는 이유는 위 클래스 주석 참고)
    void MoveToLocalPosition(Vector3 localPos)
    {
        Vector3 worldPos = transform.parent != null ? transform.parent.TransformPoint(localPos) : localPos;
        rb.MovePosition(worldPos);
    }

    // 플레이어가 가시 콜라이더에 새로 "들어오는" 순간 (예: 걸어서 접근)
    void OnTriggerEnter2D(Collider2D other)
    {
        if (enableDebugLogs)
            Debug.Log($"[Spike] OnTriggerEnter2D: other='{other.name}' tag={other.tag} isExtended={isExtended}", this);

        TryHitPlayer(other);
    }

    // 플레이어가 이미 콜라이더 안에 겹쳐 있는 동안 매 프레임 호출된다.
    // 가시가 "들어가 있다가 -> 튀어나오는" 순간처럼, 이미 겹쳐 있어서 Enter 이벤트가 새로 안 생기는 경우를 잡기 위함.
    void OnTriggerStay2D(Collider2D other)
    {
        TryHitPlayer(other);
    }

    void TryHitPlayer(Collider2D other)
    {
        if (!isExtended)
        {
            if (enableDebugLogs) Debug.Log("[Spike] 무시됨 - 가시가 들어가 있는 상태라 피격 판정 안 함", this);
            return; // 들어가 있는 동안은 닿아도 무시
        }

        if (hasHitThisExtension) return; // 이번에 튀어나온 동안 이미 한 번 때렸으면 중복 히트 방지

        if (!other.CompareTag(playerTag))
        {
            if (enableDebugLogs)
                Debug.Log($"[Spike] 무시됨 - 태그 불일치 (필요: '{playerTag}', 실제: '{other.tag}')", this);
            return;
        }

        PlayerMotorPlatformer2D motor = other.GetComponent<PlayerMotorPlatformer2D>();
        if (motor == null)
        {
            if (enableDebugLogs)
                Debug.LogWarning($"[Spike] '{other.name}' (및 그 콜라이더)에서 PlayerMotorPlatformer2D를 찾지 못했습니다. " +
                                  "콜라이더가 플레이어의 자식 오브젝트에 있다면 GetComponent가 못 찾을 수 있습니다.", this);
            return;
        }

        hasHitThisExtension = true; // 이번 튀어나옴에서는 더 이상 다시 때리지 않음

        // 순수하게 좌우로만 밀려나도록 y성분은 아예 쓰지 않는다.
        // (예전엔 플레이어-가시 위치 차이를 그대로 썼는데, 플레이어가 가시 거의 바로 위에 있으면
        //  x차이가 너무 작아서 정규화 후 위쪽으로 튀는 것처럼 보였음)
        float dx = other.transform.position.x - transform.position.x;
        float dirX;
        if (Mathf.Abs(dx) > 0.01f)
            dirX = Mathf.Sign(dx); // 가시 기준으로 플레이어가 있는 쪽(왼/오)으로
        else
            dirX = motor.Facing != 0 ? -motor.Facing : 1f; // 거의 정확히 위라면 플레이어가 보는 반대 방향으로 기본 설정

        Vector2 knockDir = new Vector2(dirX, 0f);

        if (enableDebugLogs)
            Debug.Log($"[Spike] 히트스턴/넉백 적용! knockDir={knockDir.normalized}, force={knockbackForce}", this);

        motor.ApplyHitstunAndKnockback(knockDir, knockbackForce, hitstunDuration);
    }
}
