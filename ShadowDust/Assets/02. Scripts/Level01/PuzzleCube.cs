using UnityEngine;

public class PuzzleCube : MonoBehaviour
{
    public Transform targetSlot;
    public float snapDistance = 0.2f;

    public bool isSnapped = false;

    void Update()
    {
        if (isSnapped || targetSlot == null)
            return;

        float distance = Vector3.Distance(
            transform.position,
            targetSlot.position
        );

        if (distance <= snapDistance)
        {
            Snap();
        }
    }

    void Snap()
    {
        transform.position = targetSlot.position;
        transform.rotation = targetSlot.rotation;

        isSnapped = true;

        // 吸附後固定住，避免被手影碰撞體或其他拼圖推開
        if (TryGetComponent(out Rigidbody body) && !body.isKinematic)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = true;
        }

        Debug.Log(gameObject.name + " Snapped!");
    }
}
