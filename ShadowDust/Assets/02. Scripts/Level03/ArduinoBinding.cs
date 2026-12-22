using UnityEngine;

/// <summary>
/// 把觸手攻擊接到 Arduino：觸手抓住手時送 b（伺服拉繩；氣泵沒鎖時也充氣），放開時送 x（伺服放鬆）。
/// Arduino 偵測到玩家甩手掙脫（EVENT:ESCAPE）或拉住時間到（EVENT:TIMEOUT）時，讓觸手放開。
/// 跟 HardwareBridge 放在同一個物件上。
/// </summary>
public class ArduinoBinding : MonoBehaviour
{
    [SerializeField]
    private HardwareBridge hardware;

    [SerializeField]
    private ShadowAttackController attack;

    private bool bound;

    /// <summary>Arduino 正在拉繩，由甩手決定什麼時候掙脫。</summary>
    public bool Bound => bound;

    private void OnEnable()
    {
        hardware.OnHandGrabbed += OnGrabbed;
        hardware.OnHandReleased += OnReleased;
        hardware.OnReleaseAll += OnReleaseAll;
        ArduinoLink.EventReceived += OnArduinoEvent;
    }

    private void OnDisable()
    {
        hardware.OnHandGrabbed -= OnGrabbed;
        hardware.OnHandReleased -= OnReleased;
        hardware.OnReleaseAll -= OnReleaseAll;
        ArduinoLink.EventReceived -= OnArduinoEvent;
        if (bound) ArduinoLink.Send('x');
        bound = false;
    }

    private void OnGrabbed(HandSide side)
    {
        if (bound || !ArduinoLink.CanBind) return; // 不充氣、又不確定氣泵有沒有鎖住時不束縛，由 QuestAutoEscape 幾秒後放開
        bound = true;
        ArduinoLink.Send('b');
    }

    private void OnReleased(HandSide side)
    {
        if (!bound) return;
        bound = false;
        ArduinoLink.Send('x');
    }

    private void OnReleaseAll()
    {
        OnReleased(HandSide.Left);
    }

    private void OnArduinoEvent(string name)
    {
        if (name != "ESCAPE" && name != "TIMEOUT") return;
        bound = false; // Arduino 已經自己放鬆了
        if (attack.State == AttackState.Holding)
            attack.Escape();
    }
}
