using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;

namespace ShadowDust.ShadowCubes
{
    /// <summary>
    /// 在 Unity 畫面右下角顯示 MediaPipe 的鏡頭預覽（去背遮罩、關節點），P 鍵顯示或隱藏。
    /// shadow_bridge.py 用 TCP 連進來，每張是 4 bytes 長度（big-endian）＋ JPEG；這裡只留最新一張。
    /// </summary>
    public class MediaPipePreview : MonoBehaviour
    {
        [Tooltip("有設定檔時用設定檔的 previewPort")]
        public ShadowCubesSettings settings;
        public int port = 5069;
        public bool show = true;
        [Tooltip("預覽寬度佔畫面寬度的比例")]
        [Range(0.1f, 0.6f)] public float widthFraction = 0.28f;

        public int FramesReceived { get; private set; }
        public bool Connected => _connected;

        TcpListener _listener;
        Thread _thread;
        volatile bool _running;
        volatile bool _connected;
        readonly object _lock = new object();
        byte[] _latest;
        Texture2D _tex;

        void OnEnable()
        {
            if (settings != null) port = settings.previewPort;
            try
            {
                _listener = new TcpListener(IPAddress.Loopback, port);
                _listener.Start();
                _running = true;
                _thread = new Thread(Loop) { IsBackground = true, Name = "MediaPipePreview" };
                _thread.Start();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[MediaPipePreview] 開不了 TCP {port}：{e.Message}");
            }
        }

        void OnDisable()
        {
            _running = false;
            try { _listener?.Stop(); } catch (Exception) { }
            _listener = null;
        }

        void Loop()
        {
            var header = new byte[4];
            while (_running)
            {
                TcpClient client = null;
                try
                {
                    client = _listener.AcceptTcpClient();
                    client.NoDelay = true;
                    _connected = true;
                    var s = client.GetStream();
                    while (_running)
                    {
                        if (!ReadExactly(s, header, 4)) break;
                        int n = (header[0] << 24) | (header[1] << 16) | (header[2] << 8) | header[3];
                        if (n <= 0 || n > 4 << 20) break;
                        var buf = new byte[n];
                        if (!ReadExactly(s, buf, n)) break;
                        lock (_lock) _latest = buf;
                    }
                }
                catch (Exception)
                {
                    // listener 被關掉或連線斷掉：等下一個連線
                }
                finally
                {
                    _connected = false;
                    client?.Close();
                }
            }
        }

        static bool ReadExactly(NetworkStream s, byte[] buf, int n)
        {
            int got = 0;
            while (got < n)
            {
                int k = s.Read(buf, got, n - got);
                if (k <= 0) return false;
                got += k;
            }
            return true;
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.P)) show = !show;
            byte[] jpg;
            lock (_lock) { jpg = _latest; _latest = null; }
            if (jpg == null) return;
            if (_tex == null) _tex = new Texture2D(2, 2, TextureFormat.RGB24, false) { name = "MediaPipePreview" };
            if (_tex.LoadImage(jpg)) FramesReceived++;
        }

        void OnGUI()
        {
            if (!show || _tex == null || !_connected) return;
            float w = Screen.width * widthFraction;
            float h = w * _tex.height / Mathf.Max(1, _tex.width);
            var r = new Rect(Screen.width - w - 12, Screen.height - h - 12, w, h);
            GUI.DrawTexture(new Rect(r.x - 2, r.y - 2, r.width + 4, r.height + 4), Texture2D.blackTexture);
            GUI.DrawTexture(r, _tex, ScaleMode.ScaleToFit);
        }
    }
}
