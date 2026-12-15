using UnityEngine;

/// <summary>
/// One Euro 濾波：手幾乎不動時用力平滑、消除抖動；手移動快時放鬆平滑、減少延遲。
/// 依實際經過的時間計算，所以平滑程度不受手部資料每秒幾包影響。
/// </summary>
public class OneEuroFilter
{
    private const float SpeedCutoff = 1f; // 估計速度時用的截止頻率（Hz）

    private Vector2 lastTarget;
    private Vector2 speed;

    public Vector2 Value { get; private set; }

    public void Reset(Vector2 target)
    {
        Value = lastTarget = target;
        speed = Vector2.zero;
    }

    /// <param name="minCutoff">靜止時的截止頻率（Hz），越小越平滑</param>
    /// <param name="speedResponse">移動越快，截止頻率提高多少</param>
    public Vector2 Step(Vector2 target, float deltaTime, float minCutoff, float speedResponse)
    {
        if (deltaTime <= 0f)
            return Value;

        Vector2 rawSpeed = (target - lastTarget) / deltaTime;
        lastTarget = target;
        speed = Vector2.Lerp(speed, rawSpeed, Blend(SpeedCutoff, deltaTime));

        float cutoff = minCutoff + speedResponse * speed.magnitude;
        Value = Vector2.Lerp(Value, target, Blend(cutoff, deltaTime));
        return Value;
    }

    private static float Blend(float cutoff, float deltaTime)
    {
        return 1f - Mathf.Exp(-2f * Mathf.PI * cutoff * deltaTime);
    }
}
