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

        Debug.Log(gameObject.name + " Snapped!");
    }
}
