using UnityEngine;

namespace ShadowDust.ShadowCubes
{
    /// <summary>
    /// 用 MediaPipe 的 21 個關節點轉動綁骨手模型的骨頭（取代 Ultraleap 的 Hand Binder）。
    ///
    /// 開始時記下預設姿勢裡每節骨頭的兩個方向在骨頭自己座標裡是哪個軸：「沿著骨頭往指尖」和「手背朝外」。
    /// 每幀從關節點算出這兩個方向，把骨頭轉過去。只轉不移，手指長度照模型；
    /// 手的大小用「手腕到中指根部」的長度跟模型比，縮放整個模型。
    ///
    /// 骨頭照名稱找：{L|R}_forearm、{L|R}_wrist、{L|R}_{thumb|index|middle|ring|pinky}_{meta|prox|inter|dist}（拇指沒有 meta）。
    /// 前臂的網格已經切掉，但手腕附近的頂點有一部分綁在前臂上，前臂也要跟著擺，不然那些頂點會被拉成一根尖刺。
    /// </summary>
    public class MediaPipeHandRig : MonoBehaviour
    {
        public MediaPipeHandSource source;
        public bool isLeft;

        public bool Tracked { get; private set; }

        static readonly string[] FingerNames = { "thumb", "index", "middle", "ring", "pinky" };
        static readonly string[] BoneNames = { "meta", "prox", "inter", "dist" };
        // MediaPipe 每根手指的四個點：拇指 1-4、食指 5-8 …；骨頭 b 從點 b-1 指到點 b，meta 從「掌骨基部」指到第 0 點
        // （拇指沒有 meta，prox 就是第 1 點到第 2 點，同一條規則）
        static readonly int[][] FingerJoints =
        {
            new[] { 1, 2, 3, 4 },
            new[] { 5, 6, 7, 8 },
            new[] { 9, 10, 11, 12 },
            new[] { 13, 14, 15, 16 },
            new[] { 17, 18, 19, 20 },
        };
        // 掌骨基部往拇指側的偏移（公尺，以手腕到中指根部 0.096 m 的手為準），對應模型的骨頭位置
        static readonly float[] CarpalSideOffset = { 0f, 0.012f, 0.003f, -0.007f, -0.016f };

        Transform _wrist, _forearm;
        readonly Transform[,] _bones = new Transform[5, 4];
        Quaternion _wristRest, _forearmRest;
        float _forearmLength;
        readonly Quaternion[,] _boneRest = new Quaternion[5, 4];
        Vector3 _restScale;
        float _restLength;
        Renderer[] _renderers;
        bool _ready;

        void Awake()
        {
            _renderers = GetComponentsInChildren<Renderer>(true);
            string side = isLeft ? "L_" : "R_";
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name == side + "wrist") _wrist = t;
                if (t.name == side + "forearm") _forearm = t;
                for (int f = 0; f < 5; f++)
                    for (int b = 0; b < 4; b++)
                        if (t.name == $"{side}{FingerNames[f]}_{BoneNames[b]}") _bones[f, b] = t;
            }
            if (_wrist == null || _bones[2, 1] == null || _bones[1, 1] == null || _bones[4, 1] == null)
            {
                Debug.LogWarning($"[MediaPipeHandRig] {name} 找不到骨頭（要 {side}wrist、{side}middle_prox 這類名稱）");
                return;
            }
            CaptureRestPose();
            _ready = true;
            SetVisible(false);
        }

        /// <summary>預設姿勢：每節骨頭「往下一節」和「手背」兩個方向換到骨頭自己的座標存起來。</summary>
        void CaptureRestPose()
        {
            _restScale = transform.localScale;
            Vector3 forward = _bones[2, 1].position - _wrist.position;
            _restLength = forward.magnitude;
            Vector3 right = _bones[1, 1].position - _bones[4, 1].position; // 小指往食指
            if (!isLeft) right = -right;
            Vector3 dorsal = Vector3.Cross(forward, right).normalized;
            _wristRest = LocalFrame(_wrist, forward, dorsal);
            if (_forearm != null)
            {
                // 前臂沿著手的方向放在手腕後面，記下它在骨頭座標裡的「往手腕」軸和離手腕多遠
                _forearmRest = LocalFrame(_forearm, _wrist.position - _forearm.position, dorsal);
                _forearmLength = (_wrist.position - _forearm.position).magnitude / _restLength;
            }

            for (int f = 0; f < 5; f++)
            {
                Quaternion last = Quaternion.identity;
                for (int b = 0; b < 4; b++)
                {
                    var t = _bones[f, b];
                    if (t == null) continue;
                    var next = b < 3 ? _bones[f, b + 1] : null;
                    // 指尖那節沒有下一節：模型每節骨頭的軸向慣例一樣，沿用前一節
                    last = next != null ? LocalFrame(t, next.position - t.position, dorsal) : last;
                    _boneRest[f, b] = last;
                }
            }
        }

        /// <summary>回傳「骨頭局部座標裡，z＝沿骨頭、y＝手背」的旋轉。</summary>
        static Quaternion LocalFrame(Transform t, Vector3 along, Vector3 dorsal)
        {
            var a = t.InverseTransformDirection(along).normalized;
            var d = t.InverseTransformDirection(dorsal);
            d = (d - Vector3.Dot(d, a) * a).normalized;
            return Quaternion.LookRotation(a, d);
        }

        void LateUpdate()
        {
            if (!_ready || source == null) return;
            var hand = source.GetHand(isLeft);
            if (hand == null)
            {
                if (Tracked) SetVisible(false);
                return;
            }
            if (!Tracked) SetVisible(true);
            Pose(hand.joints);
        }

        void SetVisible(bool on)
        {
            Tracked = on;
            foreach (var r in _renderers) r.enabled = on;
        }

        /// <summary>照關節點擺手：先縮放，再擺前臂和手腕，再由掌骨往指尖一節一節轉（先轉父骨頭，子骨頭才不會被帶歪）。</summary>
        public void Pose(Vector3[] p)
        {
            Vector3 wrist = p[0];
            Vector3 forward = (p[9] - p[0]).normalized;
            Vector3 thumbSide = (p[5] - p[17]).normalized;
            Vector3 right = isLeft ? thumbSide : -thumbSide;
            Vector3 dorsal = Vector3.Cross(forward, right).normalized;

            float length = (p[9] - p[0]).magnitude;
            transform.localScale = _restScale * (length / Mathf.Max(1e-5f, _restLength)); // 世界長度跟根節點縮放成正比
            if (_forearm != null)
            {
                _forearm.rotation = Aim(forward, dorsal) * Quaternion.Inverse(_forearmRest);
                _forearm.position = wrist - forward * (_forearmLength * length);
            }
            _wrist.rotation = Aim(forward, dorsal) * Quaternion.Inverse(_wristRest);
            _wrist.position = wrist;

            float handScale = length / 0.096f;
            for (int f = 0; f < 5; f++)
            {
                var j = FingerJoints[f];
                Vector3 carpal = wrist + (p[j[0]] - wrist) * 0.13f + thumbSide * CarpalSideOffset[f] * handScale;
                for (int b = 0; b < 4; b++)
                {
                    var t = _bones[f, b];
                    if (t == null) continue;
                    Vector3 from = b == 0 ? carpal : p[j[b - 1]];
                    Vector3 to = p[j[b]];
                    Vector3 dir = to - from;
                    if (dir.sqrMagnitude < 1e-10f) continue;
                    t.rotation = Aim(dir, dorsal) * Quaternion.Inverse(_boneRest[f, b]);
                }
            }
        }

        static Quaternion Aim(Vector3 along, Vector3 dorsal)
        {
            along.Normalize();
            var up = dorsal - Vector3.Dot(dorsal, along) * along;
            return up.sqrMagnitude > 1e-8f ? Quaternion.LookRotation(along, up.normalized) : Quaternion.LookRotation(along);
        }
    }
}
