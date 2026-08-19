using UnityEngine;
using TMPro;

/// <summary>
/// 게임 전체 점수를 관리하는 싱글톤. 씬에 빈 오브젝트 하나 만들어서 붙이고,
/// 점수를 표시할 TextMeshProUGUI를 인스펙터에 연결하면 된다.
/// 메달(Medal) 등에서 ScoreManager.Instance.AddScore(1); 형태로 호출해서 사용한다.
/// </summary>
public class ScoreManager : MonoBehaviour
{
    public static ScoreManager Instance { get; private set; }

    [Tooltip("점수를 표시할 TextMeshProUGUI. 씬에 만들어둔 TMP 텍스트 오브젝트를 연결하세요.")]
    [SerializeField] private TextMeshProUGUI scoreText;

    [Tooltip("점수 앞에 붙일 접두어 (예: 'Score: ')")]
    [SerializeField] private string scorePrefix = "Score: ";

    public int Score { get; private set; }

    void Awake()
    {
        // 씬에 ScoreManager가 여러 개 생기지 않도록 방지 (싱글톤 패턴)
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("[ScoreManager] 씬에 ScoreManager가 이미 있습니다. 중복 오브젝트를 제거합니다.", this);
            Destroy(gameObject);
            return;
        }
        Instance = this;

        UpdateScoreText(); // 시작할 때 0점으로 UI 표시
    }

    /// <summary>
    /// 점수를 더한다. 메달 등 점수 아이템에서 이 함수를 호출하면 된다.
    /// </summary>
    public void AddScore(int amount)
    {
        Score += amount;
        UpdateScoreText();
    }

    void UpdateScoreText()
    {
        if (scoreText != null)
            scoreText.text = $"{scorePrefix}{Score}";
        else
            Debug.LogWarning("[ScoreManager] scoreText가 인스펙터에 연결되지 않았습니다.", this);
    }
}
