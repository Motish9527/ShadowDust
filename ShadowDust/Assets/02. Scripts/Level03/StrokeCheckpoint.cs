using UnityEngine;

/// <summary>
/// 筆畫路徑上的一個點。同一筆畫的點放在同一個物件底下，依 Hierarchy 的順序經過；
/// 直接移動物件就能修改筆畫形狀。
/// </summary>
public class StrokeCheckpoint : MonoBehaviour
{
    [SerializeField, Min(0.01f), Tooltip("指尖離這個點多近才算經過；會跟著上層物件一起縮放")]
    private float radius = 0.42f;

    public Vector2 Position => transform.position;
    private float WorldRadius => radius * Mathf.Abs(transform.lossyScale.x);

    /// <summary>從 from 移動到 to 的途中是否經過這個點。</summary>
    public bool IsCrossedBy(Vector2 from, Vector2 to)
    {
        Vector2 direction = to - from;
        float lengthSquared = direction.sqrMagnitude;
        float along = lengthSquared > 0f
            ? Mathf.Clamp01(Vector2.Dot(Position - from, direction) / lengthSquared)
            : 0f;
        return Vector2.Distance(Position, from + direction * along) <= WorldRadius;
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = new Color(0f, 0.8f, 1f, 0.6f);
        Gizmos.DrawWireSphere(transform.position, WorldRadius);
    }
}
