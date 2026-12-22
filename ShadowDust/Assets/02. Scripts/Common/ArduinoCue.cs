using System;
using UnityEngine;
using UnityEngine.Playables;

/// <summary>
/// 運鏡播到指定秒數時送指令給 Arduino，例如開場跌倒時猛拉一下（j）、從棺木醒來時慢慢收緊（t）。
/// 運鏡結束、被跳過或離開場景時送 endCommand（例如 r 放鬆）；有送過指令才會送。
/// </summary>
public class ArduinoCue : MonoBehaviour
{
    [Serializable]
    public struct Cue
    {
        [Tooltip("運鏡播到第幾秒")]
        public float time;
        [Tooltip("送給 Arduino 的字母")]
        public string command;
    }

    [SerializeField]
    private PlayableDirector director;

    [SerializeField]
    private Cue[] cues = new Cue[0];

    [SerializeField, Tooltip("運鏡結束、跳過或離開場景時送的字母；留空不送")]
    private string endCommand = "";

    private bool[] sent;
    private bool anySent;
    private bool wasPlaying;

    private void OnEnable()
    {
        sent = new bool[cues.Length];
        anySent = false;
        wasPlaying = false;
    }

    private void Update()
    {
        if (director == null) return;

        bool playing = director.isActiveAndEnabled && director.state == PlayState.Playing;
        if (playing)
        {
            double t = director.time;
            for (int i = 0; i < cues.Length; i++)
            {
                if (sent[i] || t < cues[i].time) continue;
                sent[i] = true;
                anySent = true;
                if (!string.IsNullOrEmpty(cues[i].command))
                    ArduinoLink.Send(cues[i].command[0]);
            }
        }
        else if (wasPlaying)
        {
            End();
        }
        wasPlaying = playing;
    }

    private void OnDisable()
    {
        End();
    }

    private void End()
    {
        if (!anySent) return;
        anySent = false;
        if (!string.IsNullOrEmpty(endCommand))
            ArduinoLink.Send(endCommand[0]);
    }
}
