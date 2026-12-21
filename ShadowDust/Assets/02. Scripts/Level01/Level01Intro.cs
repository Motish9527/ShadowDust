using UnityEngine;

/// <summary>
/// Level001 進場運鏡：從棺木中醒來、坐起，再推近到壁畫。動作由 Timeline 控制。
/// </summary>
public class Level01Intro : LevelCutscene
{
    [Header("Level001")]
    [SerializeField, Tooltip("只在運鏡時出現的布景（棺木與後段墓室），結束後關閉")]
    private GameObject introSet;

    [SerializeField]
    private FaintEffect eyes;

    [SerializeField, Tooltip("捏合游標；運鏡時隱藏，之後偵測到手時會自己出現")]
    private GameObject pinchCursor;

    protected override void OnCutsceneBegin()
    {
        introSet.SetActive(true);
        eyes.enabled = true;
        eyes.eyeOpen = 0f;

        if (pinchCursor != null)
            pinchCursor.SetActive(false);
    }

    protected override void OnCutsceneEnd()
    {
        introSet.SetActive(false);
        eyes.eyeOpen = 1f;
        eyes.blur = 0f;
        eyes.enabled = false;
    }
}
