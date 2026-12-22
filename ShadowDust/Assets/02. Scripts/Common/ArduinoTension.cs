using UnityEngine;

/// <summary>
/// 拉繩的初始拉力微調，不用改 Arduino 程式：用現有指令組合。
///   收緊一點：W{步長} l s W{原本}  → 收線一小段，再把這個位置當成「全鬆」
///   放鬆一點：W{步長} l W{兩倍} r W{原本} → 收一段、放兩段，淨放鬆一段，結束時 level 剛好是 0
/// 調好的位置就是遊戲裡的「全鬆」，之後 r、x、e 都只放回這裡。
/// 累計調了多少存在 PlayerPrefs，換人重綁時可以照著調回來。
///
/// 注意：只能在繩子是放鬆狀態（不是 l、t、b 之後）時調；束縛中不調。
/// </summary>
public static class ArduinoTension
{
    /// <summary>每按一次轉幾毫秒。</summary>
    public const int StepMs = 100;
    const string Key = "ArduinoTensionMs";
    const float BusySeconds = 0.9f;

    static float busyUntil;

    /// <summary>累計微調了幾毫秒，正數 = 收緊。</summary>
    public static int TotalMs
    {
        get => PlayerPrefs.GetInt(Key, 0);
        private set { PlayerPrefs.SetInt(Key, value); PlayerPrefs.Save(); }
    }

    /// <summary>Arduino 接上、繩子在全鬆位置、沒有在束縛中、上一次微調已經轉完。</summary>
    public static bool CanAdjust => ArduinoLink.Connected && ArduinoLink.Loose && !ArduinoLink.Binding && Time.unscaledTime >= busyUntil;

    public static bool Tighten() => Adjust(1);
    public static bool Loosen() => Adjust(-1);

    /// <summary>把累計值歸零（重新綁好、從鬆的狀態開始時）。不會轉馬達。</summary>
    public static void ResetCount() => TotalMs = 0;

    static bool Adjust(int dir)
    {
        if (!CanAdjust)
        {
            Debug.Log($"[ArduinoTension] 現在不能微調（Arduino 接上 {ArduinoLink.Connected}，全鬆 {ArduinoLink.Loose}，束縛中 {ArduinoLink.Binding}）");
            return false;
        }
        int wind = ArduinoLink.WindMs;
        ArduinoLink.IgnoreSettingsFor(BusySeconds + 0.5f);
        busyUntil = Time.unscaledTime + BusySeconds;
        string commands = dir > 0
            ? $"W{StepMs}lsW{wind}"
            : $"W{StepMs}lW{StepMs * 2}rW{wind}";
        ArduinoLink.SendText(commands);
        TotalMs += dir * StepMs;
        Debug.Log($"[ArduinoTension] {(dir > 0 ? "收緊" : "放鬆")} {StepMs} ms，累計 {TotalMs} ms（WIND_MS 還原成 {wind}）");
        return true;
    }

    /// <summary>
    /// 拉繩抽一下（模仿被攻擊），結束時回到全鬆，不會改到上面微調好的位置。
    /// pullMs：收線轉幾毫秒，越大拉越多。hold：拉住 0.15 秒再放（j，比較猛）；false 是拉了馬上放（l r，比較輕）。
    /// 跟微調一樣暫時改 WIND_MS，用完還原；Arduino 沒接上、拉繩不在全鬆、束縛中或上一個還沒轉完時不做，回傳 false。
    /// </summary>
    public static bool Twitch(int pullMs, bool hold)
    {
        if (!CanAdjust || pullMs <= 0) return false;
        int wind = ArduinoLink.WindMs;
        float seconds = (pullMs * 2 + (hold ? 150 : 0)) / 1000f + 0.15f;
        ArduinoLink.IgnoreSettingsFor(seconds + 0.5f);
        busyUntil = Time.unscaledTime + seconds;
        ArduinoLink.SendText(hold ? $"W{pullMs}jW{wind}" : $"W{pullMs}lrW{wind}");
        return true;
    }
}
