using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 壁畫上的印記：小鳥被帶到這裡時啟動，打開指定的石門，並成為失敗後的復原點。
/// 啟動順序由 Level02Controller 決定。
/// </summary>
[SelectionBase] // 在 Scene 點外觀時選到這個物件，移動時判定才會一起移動
public class BirdCheckpoint : MonoBehaviour
{
    [SerializeField, Min(0.01f), Tooltip("小鳥中心離印記多近才會啟動")]
    private float activateRadius = 0.6f;

    [SerializeField, Tooltip("啟動後要打開的石門，可以不只一個，也可以留空")]
    private GateController[] gatesToOpen = new GateController[0];

    [Header("Visual")]
    [SerializeField] private Renderer markRenderer;
    [SerializeField, Tooltip("啟動後換成這個材質")]
    private Material activatedMaterial;

    [SerializeField, Tooltip("啟動時觸發，之後可以接發光、音效與動畫")]
    private UnityEvent onActivated = new UnityEvent();

    public bool IsActivated { get; private set; }

    public bool Contains(Vector2 position)
    {
        return Vector2.Distance(position, transform.position) <= activateRadius;
    }

    public void Activate()
    {
        if (IsActivated)
            return;

        IsActivated = true;
        if (markRenderer != null && activatedMaterial != null)
            markRenderer.sharedMaterial = activatedMaterial;

        Debug.Log("Checkpoint Activated: " + name);

        foreach (GateController gate in gatesToOpen)
        {
            if (gate != null)
                gate.Open();
        }

        onActivated.Invoke();
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, activateRadius);
    }
}
