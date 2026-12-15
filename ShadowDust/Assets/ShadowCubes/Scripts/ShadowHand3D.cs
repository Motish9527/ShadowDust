using System.Collections.Generic;
using UnityEngine;

namespace ShadowDust.ShadowCubes
{
    /// <summary>
    /// 3D 版影子之手：手的遮罩貼在一片只投影子的板子上，被垂直照向牆的平行光投到牆上；
    /// 同一張遮罩轉成一排 BoxCollider（沿光線方向從牆往前延伸），影子掃過的方塊就會被推開。
    /// 光線垂直牆面，所以影子在牆上的位置跟碰撞體完全對齊，方塊進到影子裡也會變暗。
    /// </summary>
    public class ShadowHand3D : MonoBehaviour
    {
        public ShadowHandReceiver receiver;
        [Tooltip("只投影子、相機看不到的板子（MeshRenderer，ShadowsOnly）")]
        public Renderer occluder;
        public float occluderZ = -6f;
        [Tooltip("牆面的 z")]
        public float wallZ = 0f;
        [Tooltip("碰撞體從牆往相機方向延伸到這個 z")]
        public float slabFrontZ = -4f;
        [Tooltip("碰撞體解析度與方塊上限在設定檔的「影子碰撞體」")]
        public ShadowCubesSettings settings;
        int colliderColumns => settings != null ? settings.colliderColumns : 96;
        int maxBoxes => settings != null ? settings.maxColliderBoxes : 600;

        [Tooltip("打開時不讀 receiver 的剪影，改由 SetMask 餵（例如 3D 手從燈的位置投影出來的剪影）")]
        public bool externalSource;

        [Header("滑鼠模擬（沒有鏡頭時測試）")]
        public bool mouseMode;
        public float mouseHandSize = 1.6f;

        public int BoxCount { get; private set; }
        public bool HandVisible { get; private set; }
        public Rect HandBoundsWorld { get; private set; }

        Rigidbody _body;
        readonly List<BoxCollider> _boxes = new List<BoxCollider>();
        Texture2D _tex;
        byte[] _pixels;
        int _mw, _mh;
        float _aspect = 16f / 9f;
        int _lastVersion = -1;
        bool _dirty;
        bool[] _grid;
        readonly List<RectInt> _rects = new List<RectInt>();
        readonly Collider[] _overlap = new Collider[512]; // 方塊會一直掉下來，要叫醒的數量可能很多

        void Awake()
        {
            foreach (var a in System.Environment.GetCommandLineArgs())
                if (a == "-shadowmouse") mouseMode = true;

            _body = gameObject.GetComponent<Rigidbody>();
            if (_body == null) _body = gameObject.AddComponent<Rigidbody>();
            _body.isKinematic = true;
            _body.useGravity = false;
            if (occluder != null)
            {
                occluder.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
                occluder.receiveShadows = false;
                occluder.enabled = false;
            }
        }

        void Update()
        {
            if (externalSource) return;
            if (Input.GetKeyDown(KeyCode.M)) mouseMode = !mouseMode;
            if (mouseMode && receiver != null && Camera.main != null)
            {
                var ray = Camera.main.ScreenPointToRay(Input.mousePosition);
                if (Mathf.Abs(ray.direction.z) > 1e-4f)
                {
                    float t = (wallZ - ray.origin.z) / ray.direction.z;
                    var p = ray.origin + ray.direction * t;
                    float grip = Input.GetMouseButton(0) ? 1f : 0f;
                    receiver.Inject(ShadowSynth.MakePacket(receiver, new Vector2(p.x, p.y), grip, mouseHandSize));
                }
            }

            if (receiver == null) return;
            if (!receiver.HasFresh)
            {
                if (HandVisible) Clear();
                return;
            }
            if (receiver.Version == _lastVersion) return;
            _lastVersion = receiver.Version;
            Upload(receiver.Latest);
        }

        void FixedUpdate()
        {
            if (!_dirty) return;
            _dirty = false;
            RebuildColliders();
        }

        /// <summary>外部來源直接給一張剪影（列由下到上，跟 Unity 貼圖一致），座標範圍同 receiver 的畫面。</summary>
        public void SetMask(byte[] pixels, int width, int height, float aspect)
        {
            _pixels = pixels;
            _mw = width;
            _mh = height;
            _aspect = aspect;
            if (occluder != null) occluder.enabled = false;
            HandVisible = true;
            _dirty = true;
        }

        public void Clear()
        {
            HandVisible = false;
            if (occluder != null) occluder.enabled = false;
            for (int i = 0; i < _boxes.Count; i++) _boxes[i].enabled = false;
            BoxCount = 0;
        }

        void Upload(ShadowPacket p)
        {
            _aspect = p.aspect > 0 ? p.aspect : 16f / 9f;
            if (p.DecodeMask(ref _pixels))
            {
                _mw = p.mw;
                _mh = p.mh;
            }
            else if (p.contours != null && p.contourLens != null && p.contourLens.Length > 0)
            {
                _mw = 192;
                _mh = Mathf.Max(8, Mathf.RoundToInt(_mw / _aspect));
                RasterizeContours(p, _mw, _mh);
            }
            else
            {
                Clear();
                return;
            }

            if (_tex == null || _tex.width != _mw || _tex.height != _mh)
            {
                if (_tex != null) Destroy(_tex);
                _tex = new Texture2D(_mw, _mh, TextureFormat.Alpha8, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    name = "ShadowHandMask",
                };
                if (occluder != null) occluder.material.mainTexture = _tex;
            }
            _tex.SetPixelData(_pixels, 0);
            _tex.Apply(false);

            if (occluder != null)
            {
                var size = receiver.FrameSize(_aspect);
                var c = receiver.FrameCenter;
                occluder.transform.position = new Vector3(c.x, c.y, occluderZ);
                occluder.transform.rotation = Quaternion.identity;
                occluder.transform.localScale = new Vector3(size.x, size.y, 1f);
                occluder.enabled = true;
            }
            HandVisible = true;
            _dirty = true;
        }

        /// <summary>遮罩縮成格子，每列找連續區段，上下相同的區段合併成一個長方形，一個長方形一個 BoxCollider。</summary>
        void RebuildColliders()
        {
            int f = Mathf.Max(1, Mathf.RoundToInt((float)_mw / Mathf.Max(8, colliderColumns)));
            int gw = _mw / f, gh = _mh / f;
            if (_grid == null || _grid.Length != gw * gh) _grid = new bool[gw * gh];
            int need = (f * f + 1) / 2;
            for (int gy = 0; gy < gh; gy++)
                for (int gx = 0; gx < gw; gx++)
                {
                    int cnt = 0;
                    for (int dy = 0; dy < f; dy++)
                    {
                        int row = (gy * f + dy) * _mw + gx * f;
                        for (int dx = 0; dx < f; dx++)
                            if (_pixels[row + dx] > 127) cnt++;
                    }
                    _grid[gy * gw + gx] = cnt >= need;
                }

            // 長方形：x 為格子欄、y 為格子列（由下往上），width/height 為格數
            _rects.Clear();
            var open = new Dictionary<long, int>();
            var next = new Dictionary<long, int>();
            for (int gy = 0; gy < gh; gy++)
            {
                next.Clear();
                int x = 0;
                while (x < gw)
                {
                    if (!_grid[gy * gw + x]) { x++; continue; }
                    int x0 = x;
                    while (x < gw && _grid[gy * gw + x]) x++;
                    long key = ((long)x0 << 32) | (uint)x;
                    if (open.TryGetValue(key, out int ri))
                    {
                        var r = _rects[ri];
                        r.height++;
                        _rects[ri] = r;
                        next[key] = ri;
                    }
                    else
                    {
                        _rects.Add(new RectInt(x0, gy, x - x0, 1));
                        next[key] = _rects.Count - 1;
                    }
                }
                (open, next) = (next, open);
            }

            var size = receiver.FrameSize(_aspect);
            float cw = size.x / gw, ch = size.y / gh;
            float zBack = wallZ + 0.5f;
            float depth = zBack - slabFrontZ;
            float zc = (zBack + slabFrontZ) * 0.5f;
            int n = Mathf.Min(_rects.Count, maxBoxes);
            while (_boxes.Count < n) _boxes.Add(gameObject.AddComponent<BoxCollider>());

            float xmin = float.MaxValue, ymin = float.MaxValue, xmax = float.MinValue, ymax = float.MinValue;
            for (int i = 0; i < _boxes.Count; i++)
            {
                if (i >= n) { _boxes[i].enabled = false; continue; }
                var r = _rects[i];
                // 格子中心 → 畫面座標（y 往下）→ 牆上世界座標
                var nrm = new Vector2((r.x + r.width * 0.5f) / gw, 1f - (r.y + r.height * 0.5f) / gh);
                var w = receiver.ToWorld(nrm, _aspect);
                var b = _boxes[i];
                b.center = new Vector3(w.x, w.y, zc);
                b.size = new Vector3(r.width * cw, r.height * ch, depth);
                b.enabled = true;
                xmin = Mathf.Min(xmin, w.x - r.width * cw * 0.5f);
                xmax = Mathf.Max(xmax, w.x + r.width * cw * 0.5f);
                ymin = Mathf.Min(ymin, w.y - r.height * ch * 0.5f);
                ymax = Mathf.Max(ymax, w.y + r.height * ch * 0.5f);
            }
            BoxCount = n;
            HandBoundsWorld = n > 0 ? Rect.MinMaxRect(xmin, ymin, xmax, ymax) : default;

            // 只改碰撞體形狀不會叫醒睡著的剛體，要自己叫醒影子範圍內的東西
            if (n > 0)
            {
                var hb = HandBoundsWorld;
                var half = new Vector3(hb.width * 0.5f + 0.5f, hb.height * 0.5f + 0.5f, depth * 0.5f);
                int hits = Physics.OverlapBoxNonAlloc(new Vector3(hb.center.x, hb.center.y, zc), half, _overlap);
                for (int i = 0; i < hits; i++)
                {
                    var rb = _overlap[i].attachedRigidbody;
                    if (rb != null && rb != _body && !rb.isKinematic) rb.WakeUp();
                }
            }
        }

        /// <summary>奇偶規則掃描線填色，輸出列由下到上（跟 Unity 貼圖一致）。</summary>
        void RasterizeContours(ShadowPacket p, int w, int h)
        {
            int total = w * h;
            if (_pixels == null || _pixels.Length != total) _pixels = new byte[total];
            System.Array.Clear(_pixels, 0, total);
            var xs = new List<float>();
            for (int row = 0; row < h; row++)
            {
                float y = (row + 0.5f) / h;
                xs.Clear();
                int idx = 0;
                foreach (var len in p.contourLens)
                {
                    for (int i = 0; i < len; i++)
                    {
                        int a = idx + 2 * i;
                        int b = idx + 2 * ((i + 1) % len);
                        if (b + 1 >= p.contours.Length || a + 1 >= p.contours.Length) break;
                        float y0 = p.contours[a + 1], y1 = p.contours[b + 1];
                        if ((y0 <= y && y1 > y) || (y1 <= y && y0 > y))
                        {
                            float x0 = p.contours[a], x1 = p.contours[b];
                            xs.Add(x0 + (y - y0) / (y1 - y0) * (x1 - x0));
                        }
                    }
                    idx += 2 * len;
                }
                xs.Sort();
                int dst = (h - 1 - row) * w;
                for (int k = 0; k + 1 < xs.Count; k += 2)
                {
                    int from = Mathf.Clamp(Mathf.CeilToInt(xs[k] * w - 0.5f), 0, w);
                    int to = Mathf.Clamp(Mathf.FloorToInt(xs[k + 1] * w - 0.5f), -1, w - 1);
                    for (int x = from; x <= to; x++) _pixels[dst + x] = 255;
                }
            }
        }
    }
}
