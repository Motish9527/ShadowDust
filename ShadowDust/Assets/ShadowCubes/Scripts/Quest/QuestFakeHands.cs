using System.Collections.Generic;
using System.IO;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Scripting;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Hands.Meshing;
using UnityEngine.XR.Hands.Meshing.ProviderImplementation;
using UnityEngine.XR.Hands.ProviderImplementation;

namespace ShadowDust.ShadowCubes
{
    /// <summary>
    /// 沒有頭盔時的假手部追蹤：把錄好的關節點裝成一個 XRHandSubsystem，後面的程式跟接真的 Quest 時走一樣的路。
    /// 錄影只有 21 個點的位置，這裡補成頭盔的 26 個關節和方向；手模型用一節一節的管子代替。
    /// 在編輯器按 Play 會自動重播；執行檔要帶 -questreplay 路徑。頭盔上（Android）整個不啟動。
    /// </summary>
    [DefaultExecutionOrder(-300)]
    public class QuestFakeHands : MonoBehaviour
    {
        [Tooltip("錄好的關節點，相對於 Unity 專案資料夾")]
        public string editorReplay = "../Tests/hand3d_replay.jsonl";

        // 測試用的開關
        public bool ShowHands { get; set; } = true;
        /// <summary>兩隻手都出現（第二隻是第一隻左右相反），而且停在同一格。</summary>
        public bool FreezeBothHands { get; set; }
        public bool PinchLeft { get; set; }
        public bool PinchRight { get; set; }
        public Vector3 Offset { get; set; }

        public bool Running => _subsystem != null && _subsystem.running;
        /// <summary>這一格送出去的關節點（追蹤空間，公尺），索引是 XRHandJointID；沒有那隻手時是 null。</summary>
        public Vector3[] SentLeft { get; private set; }
        public Vector3[] SentRight { get; private set; }

        static QuestFakeHands _current;
        XRHandSubsystem _subsystem;
        readonly List<MediaPipePacket> _packets = new List<MediaPipePacket>();
        float _clock;
        MediaPipePacket _frozen;

        void Awake()
        {
            string path = null;
            if (Application.isEditor) path = Path.Combine(Application.dataPath, "..", editorReplay);
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-questreplay") path = args[i + 1];
            if (Application.platform == RuntimePlatform.Android || path == null || !File.Exists(path))
            {
                enabled = false;
                return;
            }
            if (UnityEngine.XR.XRSettings.isDeviceActive)
            {
                // 用 Quest Link 接著頭盔：手部追蹤是真的，不放錄好的手，免得兩組手搶
                Debug.Log($"[QuestFakeHands] 接著 {UnityEngine.XR.XRSettings.loadedDeviceName}，用頭盔真的手，不重播");
                enabled = false;
                return;
            }
            foreach (var line in File.ReadAllLines(path))
            {
                if (!line.Contains("\"world\"")) continue;
                var packet = JsonUtility.FromJson<MediaPipePacket>(line);
                if (packet.hands != null && packet.hands.Length > 0) _packets.Add(packet);
            }
            _current = this;
            const string id = "ShadowDust-FakeHands";
            var found = Find(id);
            if (found == null)
            {
                XRHandSubsystemDescriptor.Register(new XRHandSubsystemDescriptor.Cinfo { id = id, providerType = typeof(Provider) });
                found = Find(id);
            }
            _subsystem = found.Create();
            _subsystem.Start();
        }

        static XRHandSubsystemDescriptor Find(string id)
        {
            var all = new List<XRHandSubsystemDescriptor>();
            SubsystemManager.GetSubsystemDescriptors(all);
            return all.Find(d => d.id == id);
        }

        void OnDestroy()
        {
            _subsystem?.Destroy();
            if (_current == this) _current = null;
        }

        void Update()
        {
            BuildFrame();
            _subsystem.TryUpdateHands(XRHandSubsystem.UpdateType.Dynamic);
        }

        void BuildFrame()
        {
            SentLeft = SentRight = null;
            if (!ShowHands || _packets.Count == 0) return;
            _clock += Time.deltaTime;
            var packet = _packets[(int)(_clock * 30f) % _packets.Count];
            if (FreezeBothHands) packet = _frozen ??= packet;
            else _frozen = null;

            foreach (var h in packet.hands)
            {
                if (h.world == null || h.world.Length < 63) continue;
                if (h.handedness == "Left") SentLeft ??= ToJoints(h);
                else SentRight ??= ToJoints(h);
            }
            if (FreezeBothHands)
            {
                SentLeft ??= Mirror(SentRight);
                SentRight = Mirror(SentLeft);
            }
            Adjust(SentLeft, PinchLeft);
            Adjust(SentRight, PinchRight);
        }

        void Adjust(Vector3[] joints, bool pinch)
        {
            if (joints == null) return;
            for (int i = 0; i < joints.Length; i++) joints[i] += Offset;
            if (pinch) joints[(int)XRHandJointID.ThumbTip] = joints[(int)XRHandJointID.IndexTip] + Vector3.down * 0.01f;
        }

        static Vector3[] Mirror(Vector3[] from)
        {
            var to = new Vector3[from.Length];
            for (int i = 0; i < from.Length; i++) to[i] = new Vector3(-from[i].x, from[i].y, from[i].z);
            return to;
        }

        // 錄影檔 21 點的順序：手腕、拇指 4 點、食指到小指各 4 點（從指根到指尖）
        static readonly XRHandJointID[] JointMap =
        {
            XRHandJointID.Wrist,
            XRHandJointID.ThumbMetacarpal, XRHandJointID.ThumbProximal, XRHandJointID.ThumbDistal, XRHandJointID.ThumbTip,
            XRHandJointID.IndexProximal, XRHandJointID.IndexIntermediate, XRHandJointID.IndexDistal, XRHandJointID.IndexTip,
            XRHandJointID.MiddleProximal, XRHandJointID.MiddleIntermediate, XRHandJointID.MiddleDistal, XRHandJointID.MiddleTip,
            XRHandJointID.RingProximal, XRHandJointID.RingIntermediate, XRHandJointID.RingDistal, XRHandJointID.RingTip,
            XRHandJointID.LittleProximal, XRHandJointID.LittleIntermediate, XRHandJointID.LittleDistal, XRHandJointID.LittleTip,
        };

        static readonly XRHandJointID[] Tips = { XRHandJointID.ThumbTip, XRHandJointID.IndexTip, XRHandJointID.MiddleTip, XRHandJointID.RingTip, XRHandJointID.LittleTip };

        static bool IsTip(XRHandJointID id) => System.Array.IndexOf(Tips, id) >= 0;

        /// <summary>這個關節往手腕方向的上一個關節。</summary>
        static XRHandJointID Parent(XRHandJointID id) =>
            id == XRHandJointID.Palm || id.ToString().EndsWith("Metacarpal") ? XRHandJointID.Wrist : id - 1;

        /// <summary>關節方向跟 OpenXR 一樣：z 往指尖、y 朝手背。</summary>
        public static Quaternion JointRotation(Vector3[] p, XRHandJointID id, bool left)
        {
            var forward = p[(int)XRHandJointID.MiddleProximal] - p[(int)XRHandJointID.Wrist];
            var right = (p[(int)XRHandJointID.LittleProximal] - p[(int)XRHandJointID.IndexProximal]) * (left ? -1f : 1f);
            var along = id == XRHandJointID.Wrist || id == XRHandJointID.Palm ? forward
                : IsTip(id) ? p[(int)id] - p[(int)id - 1] : p[(int)id + 1] - p[(int)id];
            return Quaternion.LookRotation(along, Vector3.Cross(forward, right));
        }

        /// <summary>MediaPipe 的 21 點放到頭前方約 40 公分，補上頭盔才有的掌心和四根掌骨。</summary>
        static Vector3[] ToJoints(MediaPipeHand h)
        {
            Vector3 World(int i) => new Vector3(h.world[3 * i], -h.world[3 * i + 1], -h.world[3 * i + 2]);
            var wrist = new Vector3((h.image[0] - 0.5f) * 0.6f, -0.2f + (0.5f - h.image[1]) * 0.35f, 0.38f);
            var joints = new Vector3[(int)XRHandJointID.EndMarker];
            for (int i = 0; i < 21; i++)
                joints[(int)JointMap[i]] = wrist + World(i) - World(0);
            foreach (var meta in new[] { XRHandJointID.IndexMetacarpal, XRHandJointID.MiddleMetacarpal, XRHandJointID.RingMetacarpal, XRHandJointID.LittleMetacarpal })
                joints[(int)meta] = Vector3.Lerp(wrist, joints[(int)meta + 1], 0.2f);
            joints[(int)XRHandJointID.Palm] = Vector3.Lerp(wrist, joints[(int)XRHandJointID.MiddleProximal], 0.55f);
            return joints;
        }

        [Preserve]
        class Provider : XRHandSubsystemProvider
        {
            public override void Start() { }
            public override void Stop() { }
            public override void Destroy() { }

            public override void GetHandLayout(NativeArray<bool> handJointsInLayout)
            {
                for (int i = 0; i < handJointsInLayout.Length; i++) handJointsInLayout[i] = true;
            }

            public override XRHandSubsystem.UpdateSuccessFlags TryUpdateHands(XRHandSubsystem.UpdateType updateType,
                ref Pose leftHandRootPose, NativeArray<XRHandJoint> leftHandJoints,
                ref Pose rightHandRootPose, NativeArray<XRHandJoint> rightHandJoints)
            {
                var flags = XRHandSubsystem.UpdateSuccessFlags.None;
                if (_current == null) return flags;
                if (Fill(_current.SentLeft, Handedness.Left, ref leftHandRootPose, leftHandJoints))
                    flags |= XRHandSubsystem.UpdateSuccessFlags.LeftHandRootPose | XRHandSubsystem.UpdateSuccessFlags.LeftHandJoints;
                if (Fill(_current.SentRight, Handedness.Right, ref rightHandRootPose, rightHandJoints))
                    flags |= XRHandSubsystem.UpdateSuccessFlags.RightHandRootPose | XRHandSubsystem.UpdateSuccessFlags.RightHandJoints;
                return flags;
            }

            static bool Fill(Vector3[] from, Handedness side, ref Pose root, NativeArray<XRHandJoint> to)
            {
                if (from == null) return false;
                root = new Pose(from[(int)XRHandJointID.Wrist], Quaternion.identity);
                for (int i = 0; i < to.Length; i++)
                {
                    var id = XRHandJointIDUtility.FromIndex(i);
                    to[i] = XRHandProviderUtility.CreateJoint(side, XRHandJointTrackingState.Pose, id, new Pose(from[(int)id], JointRotation(from, id, side == Handedness.Left)));
                }
                return true;
            }

            public override bool TryGetMeshData(ref XRHandMeshDataQueryResult result, ref XRHandMeshDataQueryParams query)
            {
                if (_current == null) return false;
                bool any = false;
                if (_current.SentLeft != null) { result.FlushChanges(Tubes(result.leftHand, _current.SentLeft, true, query.allocator)); any = true; }
                if (_current.SentRight != null) { result.FlushChanges(Tubes(result.rightHand, _current.SentRight, false, query.allocator)); any = true; }
                return any;
            }

            /// <summary>每個關節和上一個關節之間一節八邊形的管子，兩端各跟著自己的關節。</summary>
            static XRHandMeshData Tubes(XRHandMeshData hand, Vector3[] p, bool left, Allocator allocator)
            {
                const int sides = 8;
                var v = new List<Vector3>();
                var n = new List<Vector3>();
                var t = new List<int>();
                var bones = new List<BoneWeight1>();
                int count = XRHandJointID.EndMarker.ToIndex();
                var bind = new NativeArray<Matrix4x4>(count, allocator);
                var valid = new NativeArray<bool>(count, allocator);
                for (int i = 0; i < count; i++)
                {
                    var id = XRHandJointIDUtility.FromIndex(i);
                    bind[i] = Matrix4x4.TRS(p[(int)id], JointRotation(p, id, left), Vector3.one);
                    valid[i] = true;
                    if (id == XRHandJointID.Wrist || id == XRHandJointID.Palm) continue;

                    var from = Parent(id);
                    float radius = from == XRHandJointID.Wrist || Parent(from) == XRHandJointID.Wrist ? 0.013f : 0.008f;
                    var turn = Quaternion.LookRotation(p[(int)id] - p[(int)from]);
                    int first = v.Count;
                    foreach (var end in new[] { from, id })
                        for (int s = 0; s < sides; s++)
                        {
                            float a = s * Mathf.PI * 2f / sides;
                            var side = turn * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                            v.Add(p[(int)end] + side * radius);
                            n.Add(side);
                            bones.Add(new BoneWeight1 { boneIndex = end.ToIndex(), weight = 1f });
                        }
                    for (int s = 0; s < sides; s++)
                    {
                        int a = first + s, b = first + (s + 1) % sides;
                        t.AddRange(new[] { a, b, a + sides, b, b + sides, a + sides });
                        if (s == 0 || s == sides - 1) continue; // 兩端的蓋子
                        t.AddRange(new[] { first, b, a, first + sides, a + sides, b + sides });
                    }
                }
                var per = new NativeArray<byte>(v.Count, allocator);
                for (int i = 0; i < per.Length; i++) per[i] = 1;
                hand.SetPositions(new NativeArray<Vector3>(v.ToArray(), allocator));
                hand.SetNormals(new NativeArray<Vector3>(n.ToArray(), allocator));
                hand.SetIndices(new NativeArray<int>(t.ToArray(), allocator));
                hand.SetMatchingJointBindPoseValidity(valid);
                hand.SetJointBindPoses(bind);
                hand.SetBonesPerVertex(per);
                hand.SetBoneWeights(new NativeArray<BoneWeight1>(bones.ToArray(), allocator));
                return hand;
            }
        }
    }
}
