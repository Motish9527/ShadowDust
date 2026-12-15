using UnityEngine;

/// <summary>
/// Level002 的進度：印記必須照順序啟動，失敗後小鳥回到最近啟動的印記。
/// </summary>
[DefaultExecutionOrder(16)] // 等 BirdController 移動完再判定
public class Level02Controller : MonoBehaviour
{
    [SerializeField] private BirdController bird;

    [SerializeField, Tooltip("照啟動順序排列，數量不限")]
    private BirdCheckpoint[] checkpoints = new BirdCheckpoint[0];

    public int ActivatedCount { get; private set; }
    public int CheckpointCount => checkpoints.Length;

    private void Start()
    {
        if (bird == null || System.Array.IndexOf(checkpoints, null) >= 0)
        {
            Debug.LogError("Level02Controller 沒有指定小鳥，或印記清單有空欄位。", this);
            enabled = false;
        }
    }

    private void Update()
    {
        if (ActivatedCount >= checkpoints.Length || !bird.IsHeld)
            return;

        BirdCheckpoint next = checkpoints[ActivatedCount];
        if (!next.Contains(bird.transform.position))
            return;

        ActivatedCount++;
        bird.SetRespawnPoint(next.transform);
        next.Activate();
    }
}
