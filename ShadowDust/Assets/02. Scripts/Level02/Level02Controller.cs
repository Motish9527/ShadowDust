using UnityEngine;

/// <summary>
/// Level002 的進度：印記必須照順序啟動，失敗後小鳥回到最近啟動的印記；
/// 所有印記都啟動後，把小鳥帶到終點就過關。
/// </summary>
[DefaultExecutionOrder(16)] // 等 BirdController 移動完再判定
public class Level02Controller : MonoBehaviour
{
    [SerializeField] private BirdController bird;

    [SerializeField, Tooltip("照啟動順序排列，數量不限")]
    private BirdCheckpoint[] checkpoints = new BirdCheckpoint[0];

    [Header("Goal")]
    [SerializeField, Tooltip("終點；過關後小鳥會停在這裡")]
    private Transform goal;
    [SerializeField, Min(0.01f), Tooltip("小鳥中心離終點多近才算到達")]
    private float goalRadius = 0.6f;
    [SerializeField, Tooltip("終點的外觀，到達時換成 goalReachedMaterial（例如壁畫上生命之符周圍亮起來）；可以留空")]
    private Renderer goalGlow;
    [SerializeField] private Material goalReachedMaterial;
    [SerializeField] private LevelCompletion completion;

    public int ActivatedCount { get; private set; }
    public int CheckpointCount => checkpoints.Length;

    private void Start()
    {
        if (bird == null || goal == null || completion == null || System.Array.IndexOf(checkpoints, null) >= 0)
        {
            Debug.LogError("Level02Controller 沒有指定小鳥、終點或 LevelCompletion，或印記清單有空欄位。", this);
            enabled = false;
        }
    }

    private void Update()
    {
        if (!bird.IsHeld)
            return;

        if (ActivatedCount < checkpoints.Length)
            CheckNextCheckpoint();
        else if (Vector2.Distance(bird.transform.position, goal.position) <= goalRadius)
            ReachGoal();
    }

    private void CheckNextCheckpoint()
    {
        BirdCheckpoint next = checkpoints[ActivatedCount];
        if (!next.Contains(bird.transform.position))
            return;

        ActivatedCount++;
        bird.SetRespawnPoint(next.transform);
        next.Activate();
    }

    private void ReachGoal()
    {
        if (goalGlow != null && goalReachedMaterial != null)
            goalGlow.sharedMaterial = goalReachedMaterial;
        bird.Complete(goal.position);
        completion.Complete();
    }

    private void OnDrawGizmosSelected()
    {
        if (goal == null)
            return;

        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(goal.position, goalRadius);
    }
}
