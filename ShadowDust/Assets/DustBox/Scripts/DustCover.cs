using UnityEngine;

namespace ShadowDust.DustBox
{
    /// <summary>
    /// 貼在一個面上的灰塵層：把面切成小格，數每格裡貼著的灰塵粒子，模糊一下當成透明度。
    /// 畫的時候把格子平滑放大 upscale 倍再乘上細顆粒雜訊，看起來是一層灰而不是馬賽克。
    /// 灰被吹走的地方就露出底下的木頭或地板，落回來的地方又變灰；畫面和物理用的是同一份粒子。
    /// </summary>
    public class DustCover
    {
        public readonly Vector3 center, u, v, normal;
        public readonly float sizeU, sizeV;
        readonly int _w, _h, _up, _pw, _ph;
        readonly float[] _count, _tmp;
        readonly float[] _grain;
        readonly Color32[] _px;
        readonly Texture2D _tex;
        float _full = 1f;

        public DustCover(string name, Transform parent, Material baseMat, Color dustColor,
            Vector3 center, Vector3 u, Vector3 v, float sizeU, float sizeV, Vector3 normal, float texel, float offset, int upscale = 4)
        {
            this.center = center;
            this.u = u;
            this.v = v;
            this.sizeU = sizeU;
            this.sizeV = sizeV;
            this.normal = normal;
            _w = Mathf.Max(4, Mathf.RoundToInt(sizeU / texel));
            _h = Mathf.Max(4, Mathf.RoundToInt(sizeV / texel));
            _up = Mathf.Max(1, upscale);
            _pw = _w * _up;
            _ph = _h * _up;
            _count = new float[_w * _h];
            _tmp = new float[_w * _h];
            _grain = new float[_pw * _ph];
            _px = new Color32[_pw * _ph];
            // 細顆粒：白噪音加一點點大一號的斑，避免看起來太均勻
            var rnd = new System.Random(name.GetHashCode());
            var blot = new float[(_pw / 3 + 2) * (_ph / 3 + 2)];
            for (int i = 0; i < blot.Length; i++) blot[i] = (float)rnd.NextDouble();
            for (int y = 0; y < _ph; y++)
                for (int x = 0; x < _pw; x++)
                    _grain[y * _pw + x] = 0.78f + 0.14f * (float)rnd.NextDouble() + 0.1f * blot[(y / 3) * (_pw / 3 + 2) + x / 3];
            _tex = new Texture2D(_pw, _ph, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            for (int i = 0; i < _px.Length; i++)
            {
                float g = _grain[i];
                _px[i] = new Color32((byte)(dustColor.r * g * 255f), (byte)(dustColor.g * g * 255f), (byte)(dustColor.b * g * 255f), 0);
            }

            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var mesh = new Mesh { name = name };
            Vector3 o = center + normal * offset, hu = u * (sizeU * 0.5f), hv = v * (sizeV * 0.5f);
            mesh.vertices = new[] { o - hu - hv, o + hu - hv, o + hu + hv, o - hu + hv };
            mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            // 三角形 (a,b,c) 的可見面是 cross(b-a, c-a) 的方向，要朝外
            mesh.triangles = Vector3.Dot(Vector3.Cross(u, v), normal) > 0f ? new[] { 0, 1, 2, 0, 2, 3 } : new[] { 0, 2, 1, 0, 3, 2 };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            var mat = new Material(baseMat) { mainTexture = _tex };
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        public void Clear() => System.Array.Clear(_count, 0, _count.Length);

        /// <summary>p 在這個面上（法向對得上而且離面夠近）就算進對應的格子。</summary>
        public bool TryAdd(Vector3 p, Vector3 n)
        {
            if (Vector3.Dot(n, normal) < 0.9f) return false;
            Vector3 d = p - center;
            if (Mathf.Abs(Vector3.Dot(d, normal)) > 0.06f) return false;
            float a = Vector3.Dot(d, u) / sizeU + 0.5f, b = Vector3.Dot(d, v) / sizeV + 0.5f;
            if (a < 0f || a >= 1f || b < 0f || b >= 1f) return false;
            _count[(int)(b * _h) * _w + (int)(a * _w)] += 1f;
            return true;
        }

        /// <summary>剛鋪好時呼叫：記下每格平均有幾顆，當成「蓋滿」的基準。</summary>
        public void CalibrateFull(float fraction)
        {
            Blur();
            float sum = 0f;
            int n = 0;
            for (int i = 0; i < _tmp.Length; i++)
                if (_tmp[i] > 0f) { sum += _tmp[i]; n++; }
            _full = n > 0 ? Mathf.Max(0.5f, sum / n * fraction) : 1f;
        }

        public void Apply(float maxAlpha)
        {
            Blur();
            float inv = 1f / _full;
            for (int y = 0; y < _ph; y++)
            {
                float gy = (y + 0.5f) / _up - 0.5f;
                int y0 = Mathf.Clamp((int)Mathf.Floor(gy), 0, _h - 1), y1 = Mathf.Min(y0 + 1, _h - 1);
                float fy = Mathf.Clamp01(gy - y0);
                for (int x = 0; x < _pw; x++)
                {
                    float gx = (x + 0.5f) / _up - 0.5f;
                    int x0 = Mathf.Clamp((int)Mathf.Floor(gx), 0, _w - 1), x1 = Mathf.Min(x0 + 1, _w - 1);
                    float fx = Mathf.Clamp01(gx - x0);
                    float c = Mathf.Lerp(Mathf.Lerp(_tmp[y0 * _w + x0], _tmp[y0 * _w + x1], fx),
                                         Mathf.Lerp(_tmp[y1 * _w + x0], _tmp[y1 * _w + x1], fx), fy);
                    float a = Mathf.Clamp01(c * inv);
                    a = a * a * (3f - 2f * a);
                    int i = y * _pw + x;
                    _px[i].a = (byte)(a * maxAlpha * _grain[i] * 255f);
                }
            }
            _tex.SetPixels32(_px);
            _tex.Apply(false);
        }

        void Blur()
        {
            for (int y = 0; y < _h; y++)
                for (int x = 0; x < _w; x++)
                {
                    float s = 0f, w = 0f;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int yy = y + dy;
                        if (yy < 0 || yy >= _h) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx;
                            if (xx < 0 || xx >= _w) continue;
                            float k = (dx == 0 ? 2f : 1f) * (dy == 0 ? 2f : 1f);
                            s += _count[yy * _w + xx] * k;
                            w += k;
                        }
                    }
                    _tmp[y * _w + x] = s / w * 9f;
                }
        }
    }
}
