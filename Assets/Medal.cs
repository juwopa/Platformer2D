using UnityEngine;

/// <summary>
/// 메달 오브젝트에 붙이는 스크립트. 플레이어가 닿으면 점수를 올리고 메달을 없앤다.
/// 이 오브젝트의 Collider2D는 Is Trigger가 체크되어 있어야 한다.
/// </summary>
[RequireComponent(typeof(Collider2D))]
public class Medal : MonoBehaviour
{
    [Tooltip("이 메달을 먹었을 때 올려줄 점수")]
    [SerializeField] private int scoreValue = 1;

    [Tooltip("플레이어로 인식할 태그. 플레이어 오브젝트의 Tag가 이 값과 같아야 한다.")]
    [SerializeField] private string playerTag = "Player";

    void OnTriggerEnter2D(Collider2D other)
    {
        if (!other.CompareTag(playerTag)) return;

        if (ScoreManager.Instance != null)
            ScoreManager.Instance.AddScore(scoreValue);
        else
            Debug.LogWarning("[Medal] 씬에 ScoreManager가 없습니다. 점수가 반영되지 않습니다.", this);

        Destroy(gameObject); // 메달 제거 (사라짐)
    }
}
