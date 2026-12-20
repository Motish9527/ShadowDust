using UnityEngine;

/// <summary>
/// 頭盔裡沒有按鍵可以吹霧：Level003 等著吹散霧氣時，看到手就自己吹，跟按住 F 一樣。
/// 之後要改成麥克風或揮手，只要換掉這裡。只在 Quest 場景裡用。
/// </summary>
public class QuestFogBlow : MonoBehaviour
{
    public Level03Controller level;
    public FogController fog;
    public HandGestureDetector hands;
    [Tooltip("進入要吹霧的階段後，等幾秒才開始吹，讓玩家先看到霧")]
    public float delay = 2f;

    private Level03State lastState;
    private float stateTime;

    private void Update()
    {
        if (level.State != lastState)
        {
            lastState = level.State;
            stateTime = 0f;
        }
        stateTime += Time.deltaTime;

        bool waitingForBlow = level.State == Level03State.Fogged || level.State == Level03State.QuestionHidden;
        bool handSeen = hands == null || hands.Left.IsAvailable || hands.Right.IsAvailable;
        fog.SetExternalBlow(waitingForBlow && handSeen && stateTime >= delay ? 1f : 0f);
    }
}
