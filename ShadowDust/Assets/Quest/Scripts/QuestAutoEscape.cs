using UnityEngine;

/// <summary>
/// 頭盔裡沒有空白鍵可以掙脫觸手：被抓住一段時間後自己掙脫，跟按空白鍵一樣。
/// 接上 Arduino 拉繩時改由玩家甩手掙脫（ArduinoBinding 收到 EVENT:ESCAPE 或 EVENT:TIMEOUT），
/// 這裡只當保險：Arduino 沒回報時等久一點再放開，免得卡住。只在 Quest 場景裡用。
/// </summary>
public class QuestAutoEscape : MonoBehaviour
{
    public ShadowAttackController attack;
    [Tooltip("沒接 Arduino 時，被抓住幾秒後自動掙脫")]
    public float holdSeconds = 3f;
    [Tooltip("Arduino 在拉繩時，最多等幾秒（Arduino 自己 10 秒會逾時放鬆）")]
    public float arduinoHoldSeconds = 15f;

    private float held;
    private ArduinoBinding binding;

    private void Awake()
    {
        binding = attack.GetComponent<ArduinoBinding>();
        if (binding == null) binding = FindAnyObjectByType<ArduinoBinding>();
    }

    private void Update()
    {
        if (attack.State != AttackState.Holding)
        {
            held = 0f;
            return;
        }

        bool arduino = binding != null && binding.Bound && ArduinoLink.Connected;
        held += Time.deltaTime;
        if (held >= (arduino ? arduinoHoldSeconds : holdSeconds))
        {
            held = 0f;
            attack.Escape();
        }
    }
}
