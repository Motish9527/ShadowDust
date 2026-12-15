using UnityEngine;
using ShadowDust.ShadowCubes;

/// <summary>
/// 測試工具：顯示雙手追蹤狀態，並量測一段時間內雙手可用的比例，以及少一隻手的原因。
/// 只用來調整與驗收，不參與遊戲判定。
/// </summary>
[DefaultExecutionOrder(20)] // 等 DualHandShadowInteractor 算完
public class HandTrackingMonitor : MonoBehaviour
{
    private enum Phase { Idle, Countdown, Measuring }

    [SerializeField] private DualHandShadowInteractor interactor;
    [SerializeField] private MediaPipeHandSource handSource;
    [SerializeField, Tooltip("可留空；用來分辨少一隻手是左右認錯，還是鏡頭真的沒看到")]
    private ShadowHandReceiver rawHands;
    [SerializeField, Tooltip("可留空；有指定時會顯示小鳥狀態")]
    private BirdController bird;
    [SerializeField, Tooltip("可留空；有指定時會顯示印記進度")]
    private Level02Controller level;

    [Header("Measurement")]
    [SerializeField] private KeyCode startKey = KeyCode.T;
    [SerializeField, Min(0f), Tooltip("按下按鍵後，留多少秒讓雙手就位")]
    private float countdownSeconds = 5f;
    [SerializeField, Min(1f)] private float measureSeconds = 30f;

    [Header("Pass Criteria")]
    [SerializeField, Range(0f, 1f)] private float requiredAvailableRate = 0.9f;
    [SerializeField, Min(0f)] private float maxAllowedGap = 0.5f;

    private Phase phase;
    private float phaseTime;
    private float bothTime;
    private float mislabeledTime; // 鏡頭看到兩隻手，但被標成同一邊，所以少了一隻
    private float oneTime;        // 鏡頭真的只看到一隻手
    private float availableTime;  // 含推算，遊戲實際可用的時間
    private float noneTime;
    private float currentGap;
    private float longestGap;
    private int gapCount;
    private string result = "";
    private GUIStyle style;

    private bool CameraSeesTwoHands =>
        rawHands != null && rawHands.HasFresh && rawHands.Latest.hands != null && rawHands.Latest.hands.Length >= 2;

    private void Update()
    {
        if (interactor == null || handSource == null)
            return;

        if (phase == Phase.Idle)
        {
            if (Input.GetKeyDown(startKey))
                Begin();
            return;
        }

        Tick(Time.unscaledDeltaTime);
    }

    private void Begin()
    {
        if (handSource.PacketsReceived == 0)
        {
            result = "還沒收到手部資料，請等鏡頭預覽出現後再測";
            return;
        }

        phase = Phase.Countdown;
        phaseTime = bothTime = mislabeledTime = oneTime = noneTime = availableTime = currentGap = longestGap = 0f;
        gapCount = 0;
        result = "";
    }

    private void Tick(float deltaTime)
    {
        phaseTime += deltaTime;

        if (phase == Phase.Countdown)
        {
            if (phaseTime >= countdownSeconds)
            {
                phase = Phase.Measuring;
                phaseTime = 0f;
            }
            return;
        }

        if (interactor.BothTracked)
            bothTime += deltaTime;
        else if (!interactor.Left.IsTracked && !interactor.Right.IsTracked)
            noneTime += deltaTime;
        else if (CameraSeesTwoHands)
            mislabeledTime += deltaTime;
        else
            oneTime += deltaTime;

        if (interactor.BothAvailable)
        {
            availableTime += deltaTime;
            currentGap = 0f;
        }
        else
        {
            if (currentGap <= 0f)
                gapCount++;
            currentGap += deltaTime;
            longestGap = Mathf.Max(longestGap, currentGap);
        }

        if (phaseTime >= measureSeconds)
            Finish();
    }

    private void Finish()
    {
        phase = Phase.Idle;
        float total = bothTime + mislabeledTime + oneTime + noneTime;
        bool passed = availableTime / total >= requiredAvailableRate && longestGap <= maxAllowedGap;

        result = $"{(passed ? "通過" : "未通過")}：遊戲可用 {availableTime / total:P1}，中斷 {gapCount} 次，最長 {longestGap:F2} 秒\n" +
                 $"原始追蹤：雙手 {bothTime / total:P1}、左右認錯 {mislabeledTime / total:P1}、" +
                 $"只看到一手 {oneTime / total:P1}、都沒有 {noneTime / total:P1}";
        Debug.Log("[雙手追蹤測試] " + result.Replace("\n", "，"));
    }

    private void OnGUI()
    {
        if (interactor == null || handSource == null)
            return;

        if (style == null)
        {
            style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, richText = false };
            style.normal.textColor = Color.white;
        }

        style.fontSize = Mathf.Max(12, Screen.height / 45);
        var content = new GUIContent(BuildText());
        Vector2 size = style.CalcSize(content);
        GUI.Box(new Rect(12f, 12f, size.x, size.y), content, style);
    }

    private static string DescribeHand(DualHandShadowInteractor.HandShadow hand)
    {
        if (hand.IsTracked) return "有";
        return hand.IsAvailable ? "推算" : "－";
    }

    private string DescribeBird()
    {
        switch (bird.State)
        {
            case BirdState.Carried: return "捧著";
            case BirdState.Unstable: return $"不穩！{DescribeProblem()}，剩 {bird.GraceTimeLeft:F1} 秒";
            case BirdState.Failed: return bird.HitWall ? "碰到牆壁，返回中" : "掉落，返回中";
            case BirdState.Completed: return "到達終點";
            default: return "等待捧起";
        }
    }

    private string DescribeProblem()
    {
        switch (bird.Problem)
        {
            case HoldProblem.HandsApart: return "雙手太開";
            case HoldProblem.HandsUneven: return "高低差太大";
            default: return "手不見了";
        }
    }

    private string BuildText()
    {
        string text = $"左手 {DescribeHand(interactor.Left)}　右手 {DescribeHand(interactor.Right)}　" +
                      $"資料 {handSource.PacketRate:F0} 包/秒\n";

        text += interactor.BothAvailable
            ? $"兩手距離 {interactor.DistanceRatio:F2}　高度差 {interactor.HeightDifferenceRatio:F2}（手影長度的倍數）\n"
            : "兩手距離 －　高度差 －\n";

        if (bird != null)
            text += $"小鳥 {DescribeBird()}　" +
                    $"雙手{(interactor.CanGrab ? "已靠攏" : "未靠攏")}　離小鳥 {bird.DistanceToHands:F1}（{bird.GrabDistance:F1} 以內可捧起）\n";

        if (level != null)
            text += $"印記 {level.ActivatedCount} / {level.CheckpointCount}\n";

        switch (phase)
        {
            case Phase.Countdown:
                text += $"請把雙手靠攏就位，{Mathf.CeilToInt(countdownSeconds - phaseTime)} 秒後開始";
                break;
            case Phase.Measuring:
                text += $"測試中：雙手靠攏並慢慢移動，剩 {Mathf.CeilToInt(measureSeconds - phaseTime)} 秒";
                break;
            default:
                text += $"按 {startKey} 開始 {measureSeconds:F0} 秒追蹤測試";
                break;
        }

        return result.Length > 0 ? text + "\n" + result : text;
    }
}
