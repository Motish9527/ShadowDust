using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 擋住通道的石門。關著時和迷宮牆壁一樣，碰到就失敗；開啟後可以通過。
/// </summary>
[RequireComponent(typeof(Collider2D))]
public class GateController : MonoBehaviour
{
    [SerializeField, Tooltip("開啟後要隱藏的外觀")]
    private Renderer gateRenderer;

    [SerializeField, Tooltip("開啟時觸發，之後可以接動畫與音效")]
    private UnityEvent onOpened = new UnityEvent();

    public bool IsOpen { get; private set; }

    public void Open()
    {
        if (IsOpen)
            return;

        IsOpen = true;
        GetComponent<Collider2D>().enabled = false;
        if (gateRenderer != null)
            gateRenderer.enabled = false;

        Debug.Log("Gate Opened: " + name);
        onOpened.Invoke();
    }
}
