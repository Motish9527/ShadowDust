using System.Collections.Generic;
using UnityEngine;

namespace ShadowDust.ShadowCubes
{
    /// <summary>
    /// 3D 手 → 影子剪影：把手的網格從聚光燈的位置投影到碰撞平面上、填成剪影，交給 ShadowHand3D 建碰撞體。
    /// 看得到的影子是聚光燈真的照出來的，跟這裡算的是同一個投影，所以兩者對齊。
    /// 手是 HandModel：鏡頭版用 MediaPipeHandRig，Quest 版用頭盔原生的 QuestNativeHand，這裡不用分。
    /// W/S/A/D 上下左右移動燈、Q/E 讓燈靠近或遠離牆。
    /// </summary>
    public class ShadowHandProjector : MonoBehaviour
    {
        public ShadowCubesSettings settings;
        public HandModel[] hands;
        public Light spot;
        [Tooltip("有值時照這盞平行光的方向投影（影子跟手一樣大）；沒有就從聚光燈的位置投影")]
        public Light parallel;
        public ShadowHand3D target;
        public ShadowHandReceiver frame;
        [Tooltip("碰撞體對齊的平面（方塊大約站在這個 z）")]
        public float planeZ = -1f;
        public int width = 192;
        public int height = 108;

        public int TrackedHands { get; private set; }
        public int MaskPixels { get; private set; }

        const float Aspect = 16f / 9f;
        byte[] _pixels;
        readonly Dictionary<SkinnedMeshRenderer, Mesh> _baked = new Dictionary<SkinnedMeshRenderer, Mesh>();
        readonly Dictionary<Mesh, int[]> _tris = new Dictionary<Mesh, int[]>();
        readonly List<Vector3> _verts = new List<Vector3>();
        Vector2[] _proj = new Vector2[0];

        void Update()
        {
            if (spot == null) return;
            var move = new Vector3(
                (Input.GetKey(KeyCode.D) ? 1 : 0) - (Input.GetKey(KeyCode.A) ? 1 : 0),
                (Input.GetKey(KeyCode.W) ? 1 : 0) - (Input.GetKey(KeyCode.S) ? 1 : 0),
                (Input.GetKey(KeyCode.E) ? 1 : 0) - (Input.GetKey(KeyCode.Q) ? 1 : 0));
            if (move != Vector3.zero)
            {
                var p = spot.transform.position + move * (settings.lightMoveSpeed * Time.deltaTime);
                p.z = Mathf.Clamp(p.z, settings.lightZRange.x, settings.lightZRange.y);
                spot.transform.position = p;
            }
        }

        void LateUpdate()
        {
            if (target == null || spot == null) return;
            if (_pixels == null || _pixels.Length != width * height) _pixels = new byte[width * height];
            MaskPixels = Rasterize(spot.transform.position, _pixels);
            if (MaskPixels > 0) target.SetMask(_pixels, width, height, Aspect);
            else if (target.HandVisible) target.Clear();
        }

        /// <summary>給測試用：假設燈在某個位置，算出影子剪影的像素數，不改現在的狀態。</summary>
        public int ProjectedArea(Vector3 lightPos)
        {
            var tmp = new byte[width * height];
            return Rasterize(lightPos, tmp);
        }

        /// <summary>有追蹤到的手才投影；回傳剪影像素數。</summary>
        int Rasterize(Vector3 light, byte[] dst)
        {
            System.Array.Clear(dst, 0, dst.Length);
            int tracked = 0, count = 0;
            foreach (var hm in hands)
            {
                if (hm == null || !hm.Tracked) continue; // 手的顯示與隱藏由 HandModel 負責
                foreach (var r in hm.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    count += RasterizeRenderer(r, light, dst);
                tracked++;
            }
            TrackedHands = tracked;
            return count;
        }

        int RasterizeRenderer(SkinnedMeshRenderer r, Vector3 light, byte[] dst)
        {
            if (!_baked.TryGetValue(r, out var mesh))
            {
                mesh = new Mesh { name = r.name + " baked" };
                _baked[r] = mesh;
            }
            r.BakeMesh(mesh, false);
            // 三角形從烘焙出來的網格拿：原始 FBX 沒開 Read/Write 時，打包後 sharedMesh.triangles 是空的
            if (!_tris.TryGetValue(r.sharedMesh, out var tris) || tris.Length == 0)
            {
                tris = mesh.triangles;
                _tris[r.sharedMesh] = tris;
            }
            mesh.GetVertices(_verts);
            if (_proj.Length < _verts.Count) _proj = new Vector2[_verts.Count];

            // 每個頂點從燈的位置投影到 z = planeZ，換成剪影格子座標（x 往右、y 往上，列由下到上）
            // 實測：烘焙出的頂點已含縮放，只要再套位置與旋轉（套完整 localToWorld 會縮放兩次）
            var m = Matrix4x4.TRS(r.transform.position, r.transform.rotation, Vector3.one);
            var size = frame.FrameSize(Aspect);
            var c = frame.FrameCenter;
            bool flat = parallel != null;
            var dir = flat ? parallel.transform.forward : Vector3.forward;
            for (int i = 0; i < _verts.Count; i++)
            {
                var v = m.MultiplyPoint3x4(_verts[i]);
                if (flat)
                {
                    // 平行光：每個頂點沿著光的方向直直打到牆上
                    if (dir.z < 1e-3f) { _proj[i] = new Vector2(float.NaN, float.NaN); continue; }
                    float k = (planeZ - v.z) / dir.z;
                    float fx = v.x + dir.x * k, fy = v.y + dir.y * k;
                    _proj[i] = new Vector2(((fx - c.x) / size.x + 0.5f) * width, ((fy - c.y) / size.y + 0.5f) * height);
                    continue;
                }
                float dz = v.z - light.z;
                if (dz < 0.05f) { _proj[i] = new Vector2(float.NaN, float.NaN); continue; }
                float t = (planeZ - light.z) / dz;
                float wx = light.x + (v.x - light.x) * t;
                float wy = light.y + (v.y - light.y) * t;
                _proj[i] = new Vector2(((wx - c.x) / size.x + 0.5f) * width, ((wy - c.y) / size.y + 0.5f) * height);
            }

            int filled = 0;
            for (int k = 0; k + 2 < tris.Length; k += 3)
                filled += FillTriangle(_proj[tris[k]], _proj[tris[k + 1]], _proj[tris[k + 2]], dst);
            return filled;
        }

        int FillTriangle(Vector2 a, Vector2 b, Vector2 c, byte[] dst)
        {
            if (float.IsNaN(a.x) || float.IsNaN(b.x) || float.IsNaN(c.x)) return 0;
            float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
            if (Mathf.Abs(area) < 1e-6f) return 0;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))));
            int x1 = Mathf.Min(width - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))));
            int y1 = Mathf.Min(height - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));
            float s = Mathf.Sign(area);
            int n = 0;
            for (int y = y0; y <= y1; y++)
            {
                float py = y + 0.5f;
                for (int x = x0; x <= x1; x++)
                {
                    float px = x + 0.5f;
                    float w0 = ((b.x - a.x) * (py - a.y) - (b.y - a.y) * (px - a.x)) * s;
                    float w1 = ((c.x - b.x) * (py - b.y) - (c.y - b.y) * (px - b.x)) * s;
                    float w2 = ((a.x - c.x) * (py - c.y) - (a.y - c.y) * (px - c.x)) * s;
                    if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                    int i = y * width + x;
                    if (dst[i] == 0) { dst[i] = 255; n++; }
                }
            }
            return n;
        }
    }
}
