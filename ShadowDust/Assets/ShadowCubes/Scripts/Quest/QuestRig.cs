using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace ShadowDust.ShadowCubes
{
    /// <summary>
    /// 頭盔的位置。這個物件是追蹤空間的原點，放大 handScale 倍：使用者的手和移動距離都跟著放大，
    /// 所以房間、方塊和物理不用改，看起來像站在一面約 2.3 公尺寬的牆前面。
    /// 戴上頭盔或在頭盔裡重新置中時，把眼睛對到 settings.questHeadPosition、面向牆，坐著站著都一樣。
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class QuestRig : MonoBehaviour
    {
        public ShadowCubesSettings settings;
        public Transform head;
        public ShadowCubesHud cubes;
        public ShadowCubeSpawner spawner;

        [Header("沒有手影的場景（主選單、結局）")]
        [Tooltip("勾起來就用下面的眼睛位置、面向和大小，不用 settings 的手影房間位置")]
        public bool customSpot;
        public Vector3 headPosition;
        [Tooltip("眼睛面向的水平角度（度，0 是 +z）")]
        public float headYaw;
        public float scale = 1f;

        const float SettleSeconds = 0.5f; // 戴上後等頭盔穩定再對位

        static readonly List<XRInputSubsystem> Inputs = new List<XRInputSubsystem>();
        XRInputSubsystem _input;
        bool _worn;

        // 玩家的「正面」（追蹤空間的水平角度）。戴上頭盔、重新置中、在主選單舉手時記一次，之後換場景都沿用。
        // 不能每一關重取：那一刻剛好看旁邊，整關的牆、手和影子就會歪掉（手放大 7 倍，偏一點就差很多）。
        static float? s_roomYaw;
        static bool s_worn;

        /// <summary>運鏡中：位置和大小由 QuestCutscene 管，這裡先不對位。</summary>
        public bool Suspended { get; set; }

        /// <summary>重新對位過幾次（進場景、戴上、重設視角、運鏡結束）。設定面板用它決定何時重新擺放；運鏡搬動頭盔架不算。</summary>
        public int Alignments { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_roomYaw = null;
            s_worn = false;
        }
        float _recenterAt = -1f;

        void Awake()
        {
            Align(Vector3.zero, Quaternion.identity);
        }

        void OnEnable() => Application.onBeforeRender += ApplyHeadPose;

        void OnDisable()
        {
            Application.onBeforeRender -= ApplyHeadPose;
            if (_input != null) _input.trackingOriginUpdated -= OnOriginUpdated;
            _input = null;
        }

        void OnApplicationPause(bool paused)
        {
            if (paused) _worn = s_worn = false; // 回來時當作重新戴上
        }

        void Update()
        {
            if (_input == null)
            {
                SubsystemManager.GetSubsystems(Inputs);
                if (Inputs.Count > 0)
                {
                    _input = Inputs[0];
                    _input.trackingOriginUpdated += OnOriginUpdated;
                }
            }

            var device = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            if (!device.isValid) return;
            ApplyHeadPose();

            // 頭盔不回報有沒有戴著時，當作一直戴著
            bool worn = !device.TryGetFeatureValue(CommonUsages.userPresence, out bool present) || present;
            bool putOn = worn && !_worn;
            if (worn && !s_worn) s_roomYaw = null; // 真的重新戴上才重取正面，換場景不算
            s_worn = worn;
            _worn = worn; // 先記下來：後面重設出錯也不會每一格都重來、擋掉對位
            if (putOn)
            {
                _recenterAt = Time.time + SettleSeconds;
                if (cubes != null) cubes.ResetBodies(); // 換人戴上就從頭開始
                if (spawner != null) spawner.ClearSpawned();
            }

            if (_recenterAt >= 0f && Time.time >= _recenterAt && TryGetHead(out var p, out var r))
            {
                _recenterAt = -1f;
                if (!Suspended) AlignToRoom(p, r); // 運鏡中不動，運鏡結束時會對位
                else Alignments++;                 // 但剛戴上時面板要重新擺到眼前
            }
        }

        void OnOriginUpdated(XRInputSubsystem _)
        {
            s_roomYaw = null; // 追蹤空間換了，舊的角度不能用
            _recenterAt = Time.time;
        }

        static bool TryGetHead(out Vector3 position, out Quaternion rotation)
        {
            rotation = Quaternion.identity;
            var device = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
            return device.TryGetFeatureValue(CommonUsages.centerEyePosition, out position)
                && device.TryGetFeatureValue(CommonUsages.centerEyeRotation, out rotation);
        }

        void ApplyHeadPose()
        {
            if (TryGetHead(out var p, out var r)) head.SetLocalPositionAndRotation(p, r);
        }

        /// <summary>把頭現在面向的水平方向記成玩家的正面，之後換場景都用它。</summary>
        public static void RememberFacing(Quaternion headRotation)
        {
            s_roomYaw = Yaw(headRotation);
            Debug.Log($"[QuestRig] 記住正面 {s_roomYaw.Value:0.0} 度");
        }

        /// <summary>眼睛對到預定位置，面向用記住的正面；還沒記過就用現在的頭。</summary>
        public void AlignToRoom(Vector3 headPosition, Quaternion headRotation)
        {
            if (!s_roomYaw.HasValue) RememberFacing(headRotation);
            Align(headPosition, Quaternion.Euler(0f, s_roomYaw.Value, 0f));
            Debug.Log($"[QuestRig] 對位：正面 {s_roomYaw.Value:0.0} 度，頭現在 {Yaw(headRotation):0.0} 度，頭 {headPosition:F2}，大小 {transform.localScale.x:0.#}");
        }

        static float Yaw(Quaternion rotation)
        {
            var forward = rotation * Vector3.forward;
            return Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        }

        /// <summary>移動追蹤空間，讓這個頭部姿勢（追蹤空間座標）剛好在預定位置、水平面向牆。只轉水平方向，地面不會斜。</summary>
        public void Align(Vector3 headPosition, Quaternion headRotation)
        {
            float size = customSpot ? scale : settings.handScale;
            var spot = customSpot ? this.headPosition : settings.questHeadPosition;
            var rotation = Quaternion.Euler(0f, (customSpot ? headYaw : 0f) - Yaw(headRotation), 0f);
            transform.localScale = Vector3.one * size;
            transform.SetPositionAndRotation(spot - rotation * (headPosition * size), rotation);
            Alignments++;
        }
    }
}
