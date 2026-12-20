using UnityEngine;

namespace ShadowDust.ShadowCubes
{
    /// <summary>
    /// 關卡讀手用的介面：手腕、掌心、每根手指各節的位置（Unity 世界座標）。
    /// 鏡頭版（MediaPipe 21 點）和頭盔版（Quest 原生 26 個關節）各自照自己的關節提供，不互相換格式。
    /// </summary>
    public interface IHandPose
    {
        bool IsLeft { get; }
        Vector3 Wrist { get; }
        Vector3 Palm { get; }
        /// <summary>finger：0 拇指、1 食指、2 中指、3 無名指、4 小指。joint：0 指根、1、2、3 指尖。</summary>
        Vector3 Finger(int finger, int joint);
    }

    /// <summary>關卡要手的地方接這個：場景裡可以放鏡頭版的 MediaPipeHandSource，也可以放頭盔版的 QuestHandSource。</summary>
    public abstract class HandTracker : MonoBehaviour
    {
        /// <summary>沒追蹤到這隻手時回傳 null。</summary>
        public abstract IHandPose GetPose(bool isLeft);
    }

    public static class HandPoseExtensions
    {
        public static Vector3 ThumbTip(this IHandPose hand) => hand.Finger(0, 3);
        public static Vector3 IndexTip(this IHandPose hand) => hand.Finger(1, 3);
        /// <summary>中指指根；手腕到這裡的距離拿來當手的大小。</summary>
        public static Vector3 MiddleKnuckle(this IHandPose hand) => hand.Finger(2, 0);
    }
}
