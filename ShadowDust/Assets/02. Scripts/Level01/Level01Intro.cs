using System.Collections;
using ShadowDust.ShadowCubes;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.Playables;

/// <summary>
/// Level001 進場運鏡：從棺木中醒來、坐起，再推近到壁畫。動作由 Timeline 控制，
/// 這裡負責在播放期間暫停手部互動與 HUD，結束（或跳過）後把攝影機還給關卡。
/// </summary>
public class Level01Intro : MonoBehaviour
{
    [SerializeField, Tooltip("進場運鏡；Play On Awake 關閉，Wrap Mode 用 Hold")]
    private PlayableDirector director;

    [SerializeField, Tooltip("只在運鏡時出現的布景（棺木與後段墓室），結束後關閉")]
    private GameObject introSet;

    [Header("Camera")]
    [SerializeField]
    private Camera mainCamera;

    [SerializeField]
    private CinemachineBrain brain;

    [SerializeField]
    private FaintEffect eyes;

    [Header("Gameplay")]
    [SerializeField, Tooltip("運鏡期間停用、結束後恢復的元件")]
    private Behaviour[] pausedBehaviours = new Behaviour[0];

    [SerializeField, Tooltip("捏合游標；運鏡時隱藏，之後偵測到手時會自己出現")]
    private GameObject pinchCursor;

    [SerializeField, Tooltip("右下角的鏡頭預覽，運鏡時隱藏")]
    private MediaPipePreview preview;

    [Header("Skip")]
    [SerializeField]
    private KeyCode skipKey = KeyCode.Escape;

    [SerializeField, Tooltip("右下角的提示；留空則不顯示")]
    private string skipHint = "按 Esc 跳過";

    [SerializeField, Min(0f), Tooltip("跳過時淡出與淡入各自的秒數")]
    private float skipFadeSeconds = 0.35f;

    private Vector3 gameplayPosition;
    private Quaternion gameplayRotation;
    private float gameplayFieldOfView;
    private bool previewWasShown;
    private bool isSkipping;
    private float blackout;
    private GUIStyle hintStyle;

    public bool IsPlaying { get; private set; }

    private void Awake()
    {
        // 場景中的 Main Camera 就是遊玩視角，運鏡結束後回到這裡
        gameplayPosition = mainCamera.transform.position;
        gameplayRotation = mainCamera.transform.rotation;
        gameplayFieldOfView = mainCamera.fieldOfView;

        IsPlaying = true;
        SetGameplayActive(false);
        introSet.SetActive(true);
        brain.enabled = true;
        eyes.enabled = true;
        eyes.eyeOpen = 0f;
    }

    private void Start()
    {
        director.Play();
    }

    private void Update()
    {
        if (!IsPlaying)
            return;

        if (director.time >= director.duration - 0.001)
            Finish();
        else if (Input.GetKeyDown(skipKey))
            Skip();
    }

    /// <summary>淡出到全黑後直接回到遊玩視角。</summary>
    public void Skip()
    {
        if (!IsPlaying || isSkipping)
            return;

        isSkipping = true;
        StartCoroutine(FadeAndFinish());
    }

    private IEnumerator FadeAndFinish()
    {
        yield return FadeBlackout(1f);
        Finish();
        yield return FadeBlackout(0f);
    }

    private IEnumerator FadeBlackout(float target)
    {
        while (!Mathf.Approximately(blackout, target))
        {
            float step = Mathf.Min(Time.unscaledDeltaTime, 0.05f) / Mathf.Max(0.01f, skipFadeSeconds);
            blackout = Mathf.MoveTowards(blackout, target, step);
            yield return null;
        }
    }

    private void Finish()
    {
        // 跳過的淡出途中運鏡也可能剛好播完，只收尾一次
        if (!IsPlaying)
            return;

        IsPlaying = false;

        // 停用整個 Director 物件（含虛擬攝影機），避免繼續影響 Main Camera
        director.Stop();
        director.gameObject.SetActive(false);
        introSet.SetActive(false);
        brain.enabled = false;
        eyes.eyeOpen = 1f;
        eyes.blur = 0f;
        eyes.enabled = false;

        mainCamera.transform.SetPositionAndRotation(gameplayPosition, gameplayRotation);
        mainCamera.fieldOfView = gameplayFieldOfView;

        SetGameplayActive(true);
    }

    private void SetGameplayActive(bool active)
    {
        foreach (Behaviour behaviour in pausedBehaviours)
        {
            if (behaviour != null)
                behaviour.enabled = active;
        }

        if (!active && pinchCursor != null)
            pinchCursor.SetActive(false);

        if (preview == null)
            return;

        if (!active)
            previewWasShown = preview.show;
        preview.show = active && previewWasShown;
    }

    private void OnGUI()
    {
        if (IsPlaying && !string.IsNullOrEmpty(skipHint))
        {
            if (hintStyle == null)
            {
                hintStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleRight };
                hintStyle.normal.textColor = new Color(0.95f, 0.8f, 0.5f, 0.7f);
            }

            float height = Screen.height;
            hintStyle.fontSize = Mathf.RoundToInt(height * 0.026f);
            GUI.Label(new Rect(0f, height * 0.92f, Screen.width - height * 0.04f, height * 0.05f), skipHint, hintStyle);
        }

        if (blackout > 0f)
        {
            Color previous = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, blackout);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
