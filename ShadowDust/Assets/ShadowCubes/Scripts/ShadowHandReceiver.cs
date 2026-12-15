using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;

namespace ShadowDust.ShadowCubes
{
    /// <summary>
    /// 收 shadow_bridge.py 的 UDP（預設 5067），或直接在 Unity 裡重播錄好的 jsonl。
    /// 也負責把 0 到 1 的畫面座標換到牆上的世界座標。
    /// 命令列：-shadowreplay 路徑（不用開 Python 就能測）、-shadowport 埠號。
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public class ShadowHandReceiver : MonoBehaviour
    {
        [Header("資料來源")]
        [Tooltip("有設定檔時用設定檔的 silhouettePort")]
        public ShadowCubesSettings settings;
        public int port = 5067;
        [Tooltip("填 jsonl 路徑就改成重播，不收 UDP")]
        public string replayPath = "";
        public float replayFps = 30f;
        [Tooltip("超過這麼久沒有新資料，就當作手不見了")]
        public float timeout = 0.4f;

        [Header("牆面對應")]
        [Tooltip("牆的寬高（世界單位），影子會蓋滿這個範圍")]
        public Vector2 wallSize = new Vector2(16f, 9f);
        public Vector2 wallCenter = Vector2.zero;
        [Tooltip("影子相對手的偏移，模擬火光從斜上方照過來")]
        public Vector2 shadowOffset = new Vector2(0.15f, -0.1f);
        [Tooltip("影子放大倍率")]
        public float shadowScale = 1f;

        public ShadowPacket Latest { get; private set; }
        public bool HasFresh => Latest != null && Time.unscaledTime - _lastArrival < timeout;
        public float PacketRate { get; private set; }
        public int Version { get; private set; }
        public string SourceName => _replay != null ? $"重播 {Path.GetFileName(replayPath)}" : $"UDP {port}";

        readonly object _lock = new object();
        string _pendingJson;
        UdpClient _udp;
        Thread _thread;
        volatile bool _running;
        float _lastArrival = -999f;
        int _countWindow;
        float _windowStart;

        List<string> _replay;
        int _replayIndex;
        float _replayClock;

        void Awake()
        {
            if (settings != null) port = settings.silhouettePort;
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-shadowreplay") replayPath = args[i + 1];
                if (args[i] == "-shadowport" && int.TryParse(args[i + 1], out var p)) port = p;
            }
        }

        void OnEnable()
        {
            if (!string.IsNullOrEmpty(replayPath))
            {
                if (File.Exists(replayPath))
                {
                    _replay = new List<string>();
                    foreach (var line in File.ReadAllLines(replayPath))
                        if (!string.IsNullOrWhiteSpace(line)) _replay.Add(line);
                    Debug.Log($"[Shadow] 重播 {replayPath}，{_replay.Count} 包");
                    return;
                }
                Debug.LogWarning($"[Shadow] 找不到重播檔 {replayPath}，改收 UDP");
            }
            try
            {
                _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
                _udp.Client.ReceiveBufferSize = 1 << 20;
                _running = true;
                _thread = new Thread(ReceiveLoop) { IsBackground = true, Name = "ShadowUdp" };
                _thread.Start();
                Debug.Log($"[Shadow] 等待 udp://127.0.0.1:{port}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Shadow] 開不了 UDP {port}：{e.Message}");
            }
        }

        void OnDisable()
        {
            _running = false;
            try { _udp?.Close(); } catch (Exception) { }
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
                    var data = _udp.Receive(ref any);
                    var json = System.Text.Encoding.UTF8.GetString(data);
                    lock (_lock) _pendingJson = json;
                }
                catch (SocketException) { if (!_running) return; }
                catch (ObjectDisposedException) { return; }
            }
        }

        void Update()
        {
            string json = null;
            if (_replay != null && _replay.Count > 0)
            {
                _replayClock += Time.unscaledDeltaTime;
                float step = 1f / Mathf.Max(1f, replayFps);
                while (_replayClock >= step)
                {
                    _replayClock -= step;
                    json = _replay[_replayIndex];
                    _replayIndex = (_replayIndex + 1) % _replay.Count;
                }
            }
            else
            {
                lock (_lock) { json = _pendingJson; _pendingJson = null; }
            }

            if (json != null)
            {
                ShadowPacket p = null;
                try { p = ShadowPacket.Parse(json); }
                catch (Exception e) { Debug.LogWarning($"[Shadow] 封包解析失敗：{e.Message}"); }
                if (p != null) Inject(p);
            }

            if (Time.unscaledTime - _windowStart >= 1f)
            {
                PacketRate = _countWindow / Mathf.Max(1e-3f, Time.unscaledTime - _windowStart);
                _countWindow = 0;
                _windowStart = Time.unscaledTime;
            }
        }

        /// <summary>直接塞一包資料進來（滑鼠模擬與自動測試用）。</summary>
        public void Inject(ShadowPacket p)
        {
            Latest = p;
            Version++;
            _lastArrival = Time.unscaledTime;
            _countWindow++;
        }

        /// <summary>畫面在牆上的範圍：照畫面比例放大到蓋滿牆。</summary>
        public Vector2 FrameSize(float aspect)
        {
            float wallAspect = wallSize.x / wallSize.y;
            var size = aspect >= wallAspect
                ? new Vector2(wallSize.y * aspect, wallSize.y)
                : new Vector2(wallSize.x, wallSize.x / aspect);
            return size * shadowScale;
        }

        public Vector2 FrameCenter => wallCenter + shadowOffset;

        /// <summary>畫面座標（0 到 1，y 往下）→ 牆上的世界座標。</summary>
        public Vector2 ToWorld(Vector2 n, float aspect)
        {
            var size = FrameSize(aspect);
            return FrameCenter + new Vector2((n.x - 0.5f) * size.x, (0.5f - n.y) * size.y);
        }

        /// <summary>世界座標 → 畫面座標，給滑鼠模擬與自動測試用。</summary>
        public Vector2 ToNormalized(Vector2 world, float aspect)
        {
            var size = FrameSize(aspect);
            var d = world - FrameCenter;
            return new Vector2(d.x / size.x + 0.5f, 0.5f - d.y / size.y);
        }
    }
}
