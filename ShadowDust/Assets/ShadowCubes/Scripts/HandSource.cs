using System.Collections.Generic;
using UnityEngine;

namespace ShadowDust.ShadowCubes
{
    /// <summary>一隻被追蹤到的手：21 個關節點（Unity 世界座標），索引跟 MediaPipe 一樣。</summary>
    public class TrackedHand : IHandPose
    {
        // 0 手腕；拇指 1-4；食指 5-8；中指 9-12；無名指 13-16；小指 17-20
        public bool isLeft;
        public float score;
        public readonly Vector3[] joints = new Vector3[21];

        public Vector3 Wrist => joints[0];
        /// <summary>掌心：手腕往四根手指根部中心走 55%。</summary>
        public Vector3 Palm => Vector3.Lerp(joints[0], (joints[5] + joints[9] + joints[13] + joints[17]) * 0.25f, 0.55f);

        public bool IsLeft => isLeft;
        /// <summary>MediaPipe 每根手指剛好四個點，指根在 1、5、9、13、17。</summary>
        public Vector3 Finger(int finger, int joint) => joints[1 + finger * 4 + joint];
    }

    /// <summary>鏡頭版的手部關節點來源，接到綁骨手。Quest 版不走這裡，直接用頭盔的 26 個關節（QuestHandSource）。</summary>
    public abstract class HandSource : HandTracker
    {
        public IReadOnlyList<TrackedHand> Hands => _hands;
        protected readonly List<TrackedHand> _hands = new List<TrackedHand>();

        public TrackedHand GetHand(bool isLeft)
        {
            foreach (var h in _hands)
                if (h.isLeft == isLeft) return h;
            return null;
        }

        public override IHandPose GetPose(bool isLeft) => GetHand(isLeft);
    }
}
