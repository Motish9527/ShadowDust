using UnityEngine;

/// <summary>
/// 麥克風靈敏度 1～10（預設 5），存在 PlayerPrefs，關掉再開還在。右下角「設定」調，QuestFogBlow 讀。
/// 每高一格：強度多乘 1.25 倍、開始算吹氣的門檻低 0.6 dB，所以小口吹也推得動霧。
/// </summary>
public static class QuestMicSensitivity
{
    public const int Min = 1, Max = 10, Default = 5;
    const string Key = "QuestMicSensitivity";

    public static int Value
    {
        get => Mathf.Clamp(PlayerPrefs.GetInt(Key, Default), Min, Max);
        set
        {
            PlayerPrefs.SetInt(Key, Mathf.Clamp(value, Min, Max));
            PlayerPrefs.Save();
        }
    }

    /// <summary>強度倍數：5 是 1 倍，10 約 3 倍，1 約 0.4 倍。</summary>
    public static float GainScale => Mathf.Pow(1.25f, Value - Default);

    /// <summary>門檻要加減幾 dB：越靈敏越低。</summary>
    public static float OnsetShiftDb => -0.6f * (Value - Default);
}
