using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace ShadowDust.ShadowCubes
{
    /// <summary>頭盔追蹤到的一隻手：26 個關節的位置和方向，照頭盔給的原樣（追蹤空間，公尺）。</summary>
    public class QuestHand : IHandPose
    {
        /// <summary>索引是 XRHandJointID.ToIndex()。</summary>
        public readonly Pose[] joints = new Pose[XRHandJointID.EndMarker.ToIndex()];
        internal readonly Transform space;
        internal float seen = -999f;

        internal QuestHand(Transform space, bool isLeft)
        {
            this.space = space;
            IsLeft = isLeft;
        }

        public Pose this[XRHandJointID id] => joints[id.ToIndex()];
        /// <summary>關節在房間裡的位置（Unity 世界座標，已放大）。</summary>
        public Vector3 World(XRHandJointID id) => space.TransformPoint(this[id].position);

        public bool IsLeft { get; }
        public Vector3 Wrist => World(XRHandJointID.Wrist);
        public Vector3 Palm => World(XRHandJointID.Palm);
        public Vector3 Finger(int finger, int joint) => World(Fingers[finger, joint]);

        static readonly XRHandJointID[,] Fingers =
        {
            { XRHandJointID.ThumbMetacarpal, XRHandJointID.ThumbProximal, XRHandJointID.ThumbDistal, XRHandJointID.ThumbTip },
            { XRHandJointID.IndexProximal, XRHandJointID.IndexIntermediate, XRHandJointID.IndexDistal, XRHandJointID.IndexTip },
            { XRHandJointID.MiddleProximal, XRHandJointID.MiddleIntermediate, XRHandJointID.MiddleDistal, XRHandJointID.MiddleTip },
            { XRHandJointID.RingProximal, XRHandJointID.RingIntermediate, XRHandJointID.RingDistal, XRHandJointID.RingTip },
            { XRHandJointID.LittleProximal, XRHandJointID.LittleIntermediate, XRHandJointID.LittleDistal, XRHandJointID.LittleTip },
        };
    }

    /// <summary>
    /// Quest 3 原生的手部追蹤（OpenXR，XR Hands 套件）。頭盔的相機算出每隻手 26 個關節的位置和方向，這裡不挑、不換格式、不做平滑。
    /// </summary>
    public class QuestHandSource : HandTracker
    {
        public ShadowCubesSettings settings;
        [Tooltip("頭盔追蹤空間的原點（QuestRig 那個物件）")]
        public Transform trackingSpace;

        public XRHandSubsystem Subsystem { get; private set; }
        /// <summary>手部追蹤有沒有在跑（頭盔沒開手部追蹤時是 false）。</summary>
        public bool SubsystemRunning => Subsystem != null && Subsystem.running;
        public int HandCount => (GetHand(true) != null ? 1 : 0) + (GetHand(false) != null ? 1 : 0);

        static readonly List<XRHandSubsystem> Found = new List<XRHandSubsystem>();
        readonly Pose[] _buffer = new Pose[XRHandJointID.EndMarker.ToIndex()];
        QuestHand _left, _right;

        void Awake()
        {
            _left = new QuestHand(trackingSpace, true);
            _right = new QuestHand(trackingSpace, false);
        }

        /// <summary>兩手交疊時頭盔會短暫追丟，先停在最後的姿勢，超過 handTimeout 才當作手不見了（回傳 null）。</summary>
        public QuestHand GetHand(bool isLeft)
        {
            var hand = isLeft ? _left : _right;
            return hand != null && Time.time - hand.seen <= settings.handTimeout ? hand : null;
        }

        public override IHandPose GetPose(bool isLeft) => GetHand(isLeft);

        void Update()
        {
            if (!SubsystemRunning) FindSubsystem();
            if (!SubsystemRunning) return;
            Read(Subsystem.leftHand, _left);
            Read(Subsystem.rightHand, _right);
        }

        void FindSubsystem()
        {
            Subsystem = null;
            SubsystemManager.GetSubsystems(Found);
            foreach (var s in Found)
                if (s.running) { Subsystem = s; return; }
        }

        /// <summary>每個關節都有資料才更新，缺一個就沿用上一次完整的姿勢，不會出現手指飛到原點。</summary>
        void Read(XRHand hand, QuestHand into)
        {
            if (!hand.isTracked) return;
            for (int i = 0; i < _buffer.Length; i++)
                if (!hand.GetJoint(XRHandJointIDUtility.FromIndex(i)).TryGetPose(out _buffer[i])) return;
            System.Array.Copy(_buffer, into.joints, _buffer.Length);
            into.seen = Time.time;
        }
    }
}
