using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

namespace ShadowDust.ShadowCubes
{
    /// <summary>一隻被追蹤到的手：21 個關節點（Unity 世界座標），索引跟 MediaPipe 一樣。</summary>
    public class TrackedHand
    {
        // 0 手腕；拇指 1-4；食指 5-8；中指 9-12；無名指 13-16；小指 17-20
        public bool isLeft;
        public float score;
        public readonly Vector3[] joints = new Vector3[21];

        public Vector3 Wrist => joints[0];
        /// <summary>掌心：手腕往四根手指根部中心走 55%。</summary>
        public Vector3 Palm => Vector3.Lerp(joints[0], (joints[5] + joints[9] + joints[13] + joints[17]) * 0.25f, 0.55f);
    }

    /// <summary>
    /// 收 PythonBridge/shadow_bridge.py 用 UDP 送來的 MediaPipe 21 點手部資料，換算成 Unity 世界座標的關節點。
    ///
    /// 位置：MediaPipe 的世界座標只有手的形狀（公尺、以手為中心），沒有絕對位置，
    /// 所以手腕位置用畫面座標加上「影像中的長度 / 3D 長度」估距離。
    /// 這個物件的 transform 就是「鏡頭前那塊空間」放在場景裡的位置；把它放大，手就跟著放大。
    /// </summary>
    public class MediaPipeHandSource : MonoBehaviour
    {
        public ShadowCubesSettings settings;

        public int PacketsReceived { get; private set; }
        public float PacketRate { get; private set; }
        public int Port => settings.handPort;
        public IReadOnlyList<TrackedHand> Hands => _hands;

        readonly List<TrackedHand> _hands = new List<TrackedHand>();
        float _lastPacketTime = -999f;
        int _rateCount;
        float _rateStart;

        UdpClient _udp;
        Thread _thread;
        volatile bool _running;
        readonly object _lock = new object();
        string _pending;

        readonly Dictionary<bool, HandState> _states = new Dictionary<bool, HandState>();

        public TrackedHand GetHand(bool isLeft)
        {
            foreach (var h in _hands)
                if (h.isLeft == isLeft) return h;
            return null;
        }

        void OnEnable()
        {
            try
            {
                _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, settings.handPort));
                _running = true;
                _thread = new Thread(ReceiveLoop) { IsBackground = true, Name = "MediaPipeUDP" };
                _thread.Start();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[MediaPipe] 無法監聽 UDP {settings.handPort}：{e.Message}");
            }
        }

        void OnDisable()
        {
            _running = false;
            _udp?.Close();
            _udp = null;
            _thread = null;
        }

        void ReceiveLoop()
        {
            var any = new IPEndPoint(IPAddress.Any, 0);
            while (_running)
            {
                try
                {
                    var bytes = _udp.Receive(ref any);
                    var text = Encoding.UTF8.GetString(bytes);
                    lock (_lock) { _pending = text; }
                }
                catch (SocketException) { }
                catch (ObjectDisposedException) { return; }
            }
        }

        void Update()
        {
            transform.localScale = Vector3.one * settings.handScale; // 設定檔改了手的大小，馬上生效
            string text;
            lock (_lock) { text = _pending; _pending = null; }

            if (text != null)
            {
                var packet = JsonUtility.FromJson<MediaPipePacket>(text);
                if (packet != null && packet.hands != null)
                {
                    Apply(packet);
                    _lastPacketTime = Time.time;
                    PacketsReceived++;
                    _rateCount++;
                }
            }
            else if (Time.time - _lastPacketTime > settings.handTimeout && _hands.Count > 0)
            {
                _hands.Clear();
                _states.Clear();
            }

            if (Time.time - _rateStart >= 1f)
            {
                PacketRate = _rateCount / (Time.time - _rateStart);
                _rateCount = 0;
                _rateStart = Time.time;
            }
        }

        /// <summary>把一包資料換成手（測試也可以直接呼叫，不經過 UDP）。</summary>
        public void Apply(MediaPipePacket packet)
        {
            _hands.Clear();
            var seen = new HashSet<bool>();
            foreach (var h in packet.hands)
            {
                if (h.world == null || h.world.Length < 63 || h.image == null || h.image.Length < 63) continue;
                bool isLeft = h.handedness == "Left";
                if (!seen.Add(isLeft)) continue; // 同一邊偵測到兩隻手時只取第一隻
                var local = ToLocalJoints(h, packet.aspect > 0 ? packet.aspect : 16f / 9f, isLeft);
                var hand = new TrackedHand { isLeft = isLeft, score = h.score };
                for (int i = 0; i < 21; i++) hand.joints[i] = transform.TransformPoint(local[i]);
                _hands.Add(hand);
            }
            foreach (var key in new List<bool>(_states.Keys))
                if (!seen.Contains(key)) _states.Remove(key);
        }

        Vector3[] ToLocalJoints(MediaPipeHand h, float aspect, bool isLeft)
        {
            var s = settings;
            // MediaPipe 世界座標：x 右、y 下、z 越小越靠近鏡頭。影像已在 bridge 端左右翻轉（自拍視角）。
            // 轉成使用者第一人稱：x 右、y 上、z 往前（離鏡頭越近＝離使用者越遠）。
            var shape = new Vector3[21];
            for (int i = 0; i < 21; i++)
                shape[i] = new Vector3(h.world[3 * i], -h.world[3 * i + 1], -h.world[3 * i + 2]);

            // 用幾段骨頭「3D 長度投影在畫面平面上」對「畫面上的長度」估距離，手轉向也不會誤判
            float f = 0.5f / Mathf.Tan(s.cameraHorizontalFov * 0.5f * Mathf.Deg2Rad);
            int[,] segs = { { 0, 5 }, { 0, 17 }, { 5, 17 }, { 0, 9 }, { 5, 9 }, { 9, 13 } };
            float worldSum = 0f, imageSum = 0f;
            for (int k = 0; k < segs.GetLength(0); k++)
            {
                int a = segs[k, 0], b = segs[k, 1];
                worldSum += new Vector2(h.world[3 * a] - h.world[3 * b], h.world[3 * a + 1] - h.world[3 * b + 1]).magnitude;
                imageSum += new Vector2(h.image[3 * a] - h.image[3 * b], (h.image[3 * a + 1] - h.image[3 * b + 1]) / aspect).magnitude;
            }
            float dist = imageSum > 1e-5f ? f * worldSum / imageSum : s.referenceDistance;
            dist = Mathf.Clamp(dist, 0.15f, 2.0f);

            float cx = (h.image[0] - 0.5f) * dist / f;
            float cy = (0.5f - h.image[1]) / aspect * dist / f;
            var wrist = new Vector3(cx * s.positionGain, cy * s.positionGain + s.heightOffset, (s.referenceDistance - dist) * s.depthGain);

            if (!_states.TryGetValue(isLeft, out var st))
            {
                st = new HandState { wrist = wrist, shape = (Vector3[])shape.Clone() };
                _states[isLeft] = st;
            }
            st.wrist = Vector3.Lerp(wrist, st.wrist, s.positionSmoothing);
            for (int i = 0; i < 21; i++)
                st.shape[i] = Vector3.Lerp(shape[i], st.shape[i], s.shapeSmoothing);

            var joints = new Vector3[21];
            for (int i = 0; i < 21; i++)
                joints[i] = st.wrist + (st.shape[i] - st.shape[0]);
            return joints;
        }

        class HandState
        {
            public Vector3 wrist;
            public Vector3[] shape;
        }
    }

    [Serializable]
    public class MediaPipePacket
    {
        public double t;
        public float aspect;
        public MediaPipeHand[] hands;
    }

    [Serializable]
    public class MediaPipeHand
    {
        public string handedness;
        public float score;
        public float[] image; // 21 × (x, y, z)，x、y 為 0 到 1 的畫面比例
        public float[] world; // 21 × (x, y, z)，公尺
    }
}
