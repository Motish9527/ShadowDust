using UnityEngine;

/// <summary>
/// 頭盔裡沒有空白鍵可以掙脫觸手：被抓住一段時間後自己掙脫，跟按空白鍵一樣。
/// 接上拉扯硬體後，改由硬體呼叫 ShadowAttackController.Escape()，這個元件就可以拿掉。只在 Quest 場景裡用。
/// </summary>
public class QuestAutoEscape : MonoBehaviour
{
    public ShadowAttackController attack;
    [Tooltip("被抓住幾秒後自動掙脫")]
    public float holdSeconds = 3f;

    private float held;

    private void Update()
    {
        if (attack.State != AttackState.Holding)
        {
            held = 0f;
            return;
        }

        held += Time.deltaTime;
        if (held >= holdSeconds)
        {
            held = 0f;
            attack.Escape();
        }
    }
}
