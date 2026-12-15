using System;
using UnityEngine;

/// <summary>
/// 遊戲與實體拉扯硬體之間的接口。遊戲只呼叫這裡的方法，硬體端的通訊程式訂閱事件即可，
/// 不需要知道遊戲內部怎麼運作。目前沒有接硬體，只輸出 Log。
///
/// 注意：程式當掉或斷線時不會送出解除訊號，硬體端必須自備限力、逾時釋放與緊急停止。
/// </summary>
public class HardwareBridge : MonoBehaviour
{
    [SerializeField, Tooltip("在 Console 顯示送出的訊號")]
    private bool logSignals = true;

    private bool leftHeld;
    private bool rightHeld;

    /// <summary>某隻手被觸手抓住，開始拉扯。</summary>
    public event Action<HandSide> OnHandGrabbed;

    /// <summary>某隻手被放開，停止拉扯。不論原因，只要放開就會送出。</summary>
    public event Action<HandSide> OnHandReleased;

    /// <summary>玩家成功掙脫；在 OnHandReleased 之後送出。</summary>
    public event Action OnEscapeSuccess;

    /// <summary>無條件解除全部束縛：過關、離開場景或停止遊戲。就算目前沒有抓住手也會送出。</summary>
    public event Action OnReleaseAll;

    public bool IsHeld(HandSide side)
    {
        return side == HandSide.Left ? leftHeld : rightHeld;
    }

    public void Grab(HandSide side)
    {
        if (IsHeld(side))
            return;

        SetHeld(side, true);
        Log("OnHandGrabbed " + side);
        OnHandGrabbed?.Invoke(side);
    }

    public void Release(HandSide side)
    {
        if (!IsHeld(side))
            return;

        SetHeld(side, false);
        Log("OnHandReleased " + side);
        OnHandReleased?.Invoke(side);
    }

    public void EscapeSuccess()
    {
        Log("OnEscapeSuccess");
        OnEscapeSuccess?.Invoke();
    }

    public void ReleaseAll()
    {
        Release(HandSide.Left);
        Release(HandSide.Right);
        Log("OnReleaseAll");
        OnReleaseAll?.Invoke();
    }

    // 離開場景、停止遊戲或關閉這個物件時都會執行
    private void OnDisable()
    {
        ReleaseAll();
    }

    private void SetHeld(HandSide side, bool held)
    {
        if (side == HandSide.Left)
            leftHeld = held;
        else
            rightHeld = held;
    }

    private void Log(string signal)
    {
        if (logSignals)
            Debug.Log("[Hardware] " + signal);
    }
}
