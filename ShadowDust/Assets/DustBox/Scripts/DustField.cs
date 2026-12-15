using UnityEngine;

namespace ShadowDust.DustBox
{
    /// <summary>
    /// 箱子上的灰塵：幾萬顆粒子鋪在箱子的上面、前面、側面、後面和周圍地上，吹氣時被氣流吹起、飄散、再落下。
    ///
    /// 氣流（Air）：
    ///   1. 吹出來的氣是一道圓形噴流：從嘴往瞄準點吹，中心速度隨距離約 1/x 減弱，寬度隨距離變寬（高斯剖面）。
    ///      被箱子擋住的地方（嘴到該點的直線穿過箱子）只剩一點點。
    ///   2. 撞到箱子或地面時，往表面裡的分量被擋掉，轉成沿著表面往外散開的氣流，並帶一點往外翻。
    ///   3. 撞擊點附近有往上翻起的氣流（噴流撞牆後捲起的渦），灰塵就是靠這個揚起來。
    ///   4. 亂流：無散度的正弦場，強度跟著噴流大小；停止吹氣後慢慢消退，灰塵會在空中飄一陣子。
    ///
    /// 灰塵（每顆不同）：
    ///   附著力：表面上的氣流（沿表面的風速＋正面撞擊）超過它才會被吹起來。
    ///   反應時間 tau：細灰跟著氣流跑、沉得慢；粗灰比較重、很快落下。速度用 dv/dt = (u - v) / tau + g 隱式積分。
    ///   碰到箱子、地面、牆就停在那裡，之後還能再被吹起來。
    ///
    /// 滑鼠指到哪裡就往哪裡吹；R 重新鋪灰塵。
    /// </summary>
    public class DustField : MonoBehaviour
    {
        public MicBlowDetector detector;
        public Camera cam;

        [Header("箱子（灰塵和氣流用的外框）")]
        public Vector3 boxCenter = new Vector3(0f, 0.6f, 0f);
        public Vector3 boxSize = new Vector3(2.4f, 1.2f, 1.4f);
        [Tooltip("房間內部：地板 y=0，灰塵碰到牆或天花板就停住")]
        public Vector3 roomMin = new Vector3(-6f, 0f, -5f);
        public Vector3 roomMax = new Vector3(6f, 5f, 3f);

        [Header("可調數值都在這個設定檔（Assets/DustBox/Settings/DustBoxSettings.asset）")]
        public DustBoxSettings settings;

        [Header("畫面")]
        public Material material;
        public Vector3 lightDir = new Vector3(0.45f, -0.8f, 0.4f);
        [Tooltip("灰塵層（每一面一張，透明度由貼在上面的粒子密度決定）用的半透明材質")]
        public Material coverMaterial;
        public float coverTexel = 0.04f;
        public Vector2 floorCoverSize = new Vector2(7f, 6f);

        [Header("瞄準")]
        public bool useMouse = true;
        [Tooltip("畫面上的 UI 範圍（GUI 座標，左上原點）：滑鼠在裡面時不改瞄準點")]
        public Rect blockedScreenRect;

        public Vector3 Aim { get; set; }
        public Vector3 Mouth => _mouth;
        public float Blow => _blow;
        public float ResidualTurbulence => _resid;

        // 統計
        public int Count => _n;
        public int FlyingCount { get; private set; }
        public int StuckOnBox { get; private set; }
        public int InitialOnBox { get; private set; }
        public float MaxFlyingY { get; private set; }
        public int TotalDetached { get; private set; }
        public float BoxCoverage => InitialOnBox > 0 ? StuckOnBox / (float)InitialOnBox : 0f;
        /// <summary>某一面（0 上、1 前、2 後、3 左、4 右）一開始的灰塵還留在原處的比例。</summary>
        public float FaceRemaining(int face) => _faceInit[face] > 0 ? _faceLeft[face] / (float)_faceInit[face] : 0f;

        public const int FaceTop = 0, FaceFront = 1, FaceBack = 2, FaceLeft = 3, FaceRight = 4, FaceFloor = 5;
        const byte Flying = 0, OnBox = 1, OnOther = 2;

        int _n;
        Vector3[] _pos, _vel, _nrm;
        float[] _tau, _adh, _size;
        byte[] _state, _face;
        bool[] _home;           // 還在一開始鋪的位置
        Vector3[] _origin;
        DustCover[] _covers;
        bool _coverDirty;
        readonly int[] _faceInit = new int[6];
        readonly int[] _faceLeft = new int[6];
        ParticleSystem _ps;
        ParticleSystem.Particle[] _parts;
        Vector3 _mouth, _dir, _boxMin, _boxMax;
        float _blow, _resid, _impactSpeed, _time;
        Collider[] _aimColliders;

        void Awake()
        {
            if (cam == null) cam = Camera.main;
            Aim = boxCenter + new Vector3(0f, boxSize.y * 0.5f, -boxSize.z * 0.25f);
            SetupRenderer();
            SetupCovers();
            Scatter(12345);
        }

        void SetupRenderer()
        {
            var go = new GameObject("Dust Particles");
            go.transform.SetParent(transform, false);
            _ps = go.AddComponent<ParticleSystem>();
            _ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.maxParticles = settings.count;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = 1e6f;
            main.startSpeed = 0f;
            main.gravityModifier = 0f;
            var emission = _ps.emission;
            emission.enabled = false;
            var shape = _ps.shape;
            shape.enabled = false;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.sortMode = ParticleSystemSortMode.None;
            r.minParticleSize = 0f;
            _parts = new ParticleSystem.Particle[settings.count];
            _ps.Play();
        }

        void SetupCovers()
        {
            if (coverMaterial == null) return;
            UpdateBox();
            var root = new GameObject("Dust Layers").transform;
            root.SetParent(transform, false);
            Vector3 c = boxCenter, h = boxSize * 0.5f, s = boxSize;
            const float off = 0.002f;
            _covers = new[]
            {
                new DustCover("Dust Top", root, coverMaterial, settings.dustColor, c + new Vector3(0, h.y, 0), Vector3.right, Vector3.forward, s.x, s.z, Vector3.up, coverTexel, off),
                new DustCover("Dust Front", root, coverMaterial, settings.dustColor, c + new Vector3(0, 0, -h.z), Vector3.right, Vector3.up, s.x, s.y, Vector3.back, coverTexel, off),
                new DustCover("Dust Back", root, coverMaterial, settings.dustColor, c + new Vector3(0, 0, h.z), Vector3.right, Vector3.up, s.x, s.y, Vector3.forward, coverTexel, off),
                new DustCover("Dust Left", root, coverMaterial, settings.dustColor, c + new Vector3(-h.x, 0, 0), Vector3.forward, Vector3.up, s.z, s.y, Vector3.left, coverTexel, off),
                new DustCover("Dust Right", root, coverMaterial, settings.dustColor, c + new Vector3(h.x, 0, 0), Vector3.forward, Vector3.up, s.z, s.y, Vector3.right, coverTexel, off),
                new DustCover("Dust Floor", root, coverMaterial, settings.dustColor, new Vector3(c.x, roomMin.y, c.z), Vector3.right, Vector3.forward, floorCoverSize.x, floorCoverSize.y, Vector3.up, coverTexel * 1.5f, off, 3),
            };
        }

        /// <summary>重新數每個面上貼著的灰塵，更新灰塵層；calibrate＝剛鋪好，記下蓋滿的基準。</summary>
        void RebuildCovers(bool calibrate)
        {
            _coverDirty = false;
            if (_covers == null) return;
            foreach (var c in _covers) c.Clear();
            for (int i = 0; i < _n; i++)
            {
                if (_state[i] == Flying) continue;
                foreach (var c in _covers)
                    if (c.TryAdd(_pos[i], _nrm[i])) break;
            }
            for (int k = 0; k < _covers.Length; k++)
            {
                if (calibrate) _covers[k].CalibrateFull(0.8f);
                _covers[k].Apply(k == _covers.Length - 1 ? 0.6f : 0.93f); // 最後一張是地板，淡一點
            }
        }

        /// <summary>一開始鋪在 c 附近 r 公尺內的灰塵，還留在原處的比例。</summary>
        public float RemainingNear(Vector3 c, float r)
        {
            int all = 0, left = 0;
            float r2 = r * r;
            for (int i = 0; i < _n; i++)
            {
                if ((_origin[i] - c).sqrMagnitude > r2) continue;
                all++;
                if (_home[i]) left++;
            }
            return all > 0 ? left / (float)all : 0f;
        }

        /// <summary>重新鋪一層灰塵（R 鍵、測試都用這個）。</summary>
        public void Scatter(int seed)
        {
            var rnd = new System.Random(seed);
            float U() => (float)rnd.NextDouble();
            float Gauss()
            {
                double a = 1.0 - rnd.NextDouble(), b = rnd.NextDouble();
                return (float)(System.Math.Sqrt(-2.0 * System.Math.Log(a)) * System.Math.Cos(2.0 * System.Math.PI * b));
            }

            _n = settings.count;
            _pos = new Vector3[_n];
            _vel = new Vector3[_n];
            _nrm = new Vector3[_n];
            _tau = new float[_n];
            _adh = new float[_n];
            _size = new float[_n];
            _state = new byte[_n];
            _face = new byte[_n];
            _home = new bool[_n];
            _origin = new Vector3[_n];
            System.Array.Clear(_faceInit, 0, 6);
            UpdateBox();

            Vector3 s = boxSize, h = boxSize * 0.5f;
            // 每一面的面積乘上積灰程度：上面最厚，側面薄
            float[] weight =
            {
                s.x * s.z * 1.7f,  // 上
                s.x * s.y * 0.75f, // 前
                s.x * s.y * 0.75f, // 後
                s.z * s.y * 0.6f,  // 左
                s.z * s.y * 0.6f,  // 右
            };
            float wTotal = 0f;
            foreach (var w in weight) wTotal += w;
            int floorCount = Mathf.RoundToInt(_n * settings.floorFraction);

            for (int i = 0; i < _n; i++)
            {
                bool fine = U() < settings.fineFraction;
                _tau[i] = fine ? Mathf.Lerp(settings.fineTau.x, settings.fineTau.y, U()) : Mathf.Lerp(settings.coarseTau.x, settings.coarseTau.y, U());
                _size[i] = fine ? Mathf.Lerp(settings.fineSize.x, settings.fineSize.y, U()) : Mathf.Lerp(settings.coarseSize.x, settings.coarseSize.y, U());
                // 粗灰比較容易被風推動（受風面積大），附著力相對小一點
                _adh[i] = Mathf.Max(settings.adhesionMin, settings.adhesionMedian * Mathf.Exp(settings.adhesionSpread * Gauss()) * (fine ? 1.08f : 0.85f));
                float lift = 0.003f + 0.012f * U() * U(); // 灰塵層厚度

                if (i < floorCount)
                {
                    // 箱子周圍的地上：靠近箱子比較厚
                    Vector3 p;
                    do
                    {
                        float ang = U() * Mathf.PI * 2f;
                        float rad = 0.15f + 1.9f * U() * U();
                        p = boxCenter + new Vector3(Mathf.Cos(ang) * (h.x + rad), 0f, Mathf.Sin(ang) * (h.z + rad));
                    } while (p.x > _boxMin.x - 0.01f && p.x < _boxMax.x + 0.01f && p.z > _boxMin.z - 0.01f && p.z < _boxMax.z + 0.01f);
                    p.y = lift;
                    Place(i, p, Vector3.up, OnOther, FaceFloor);
                    continue;
                }

                float pick = U() * wTotal;
                int face = 0;
                while (face < 4 && pick > weight[face]) { pick -= weight[face]; face++; }
                float a1 = U() - 0.5f, a2 = U() - 0.5f;
                Vector3 c = boxCenter, n, q;
                switch (face)
                {
                    case FaceTop: n = Vector3.up; q = c + new Vector3(a1 * s.x, h.y, a2 * s.z); break;
                    case FaceFront: n = Vector3.back; q = c + new Vector3(a1 * s.x, a2 * s.y, -h.z); break;
                    case FaceBack: n = Vector3.forward; q = c + new Vector3(a1 * s.x, a2 * s.y, h.z); break;
                    case FaceLeft: n = Vector3.left; q = c + new Vector3(-h.x, a2 * s.y, a1 * s.z); break;
                    default: n = Vector3.right; q = c + new Vector3(h.x, a2 * s.y, a1 * s.z); break;
                }
                Place(i, q + n * lift, n, OnBox, (byte)face);
            }
            System.Array.Copy(_faceInit, _faceLeft, 6);
            InitialOnBox = _n - floorCount;
            StuckOnBox = InitialOnBox;
            FlyingCount = 0;
            TotalDetached = 0;
            MaxFlyingY = 0f;
            _resid = 0f;
            RebuildCovers(true);
            WriteParticles();
        }

        void Place(int i, Vector3 p, Vector3 n, byte state, byte face)
        {
            _pos[i] = p;
            _vel[i] = Vector3.zero;
            _nrm[i] = n;
            _state[i] = state;
            _face[i] = face;
            _home[i] = true;
            _origin[i] = p;
            _faceInit[face]++;
        }

        void UpdateBox()
        {
            _boxMin = boxCenter - boxSize * 0.5f;
            _boxMax = boxCenter + boxSize * 0.5f;
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.R)) Scatter(Random.Range(0, int.MaxValue));
            if (useMouse) UpdateAimFromMouse();

            float dt = Mathf.Min(Time.deltaTime, 1f / 20f);
            int steps = Mathf.CeilToInt(dt / (1f / 60f));
            for (int k = 0; k < steps; k++) Step(dt / steps, k == 0);
            if (_coverDirty && (Time.frameCount & 1) == 0) RebuildCovers(false);
            WriteParticles();
        }

        void UpdateAimFromMouse()
        {
            if (cam == null) return;
            var mp = Input.mousePosition;
            if (mp.x < 0 || mp.y < 0 || mp.x > Screen.width || mp.y > Screen.height) return;
            if (blockedScreenRect.Contains(new Vector2(mp.x, Screen.height - mp.y))) return;
            var ray = cam.ScreenPointToRay(mp);
            if (Physics.Raycast(ray, out var hit, 50f)) Aim = hit.point;
        }

        /// <summary>前進 dt 秒；checkStuck＝這一步要不要檢查貼著的灰會不會被吹起（每幀檢查一次就夠）。</summary>
        public void Step(float dt, bool checkStuck = true)
        {
            _time += dt;
            UpdateBox();
            _blow = detector != null ? detector.Strength : 0f;

            // 嘴在瞄準點朝相機方向退 settings.mouthDistance 的地方，往瞄準點吹
            Vector3 from = cam != null ? cam.transform.position : Aim + new Vector3(0f, 1f, -3f);
            _dir = (Aim - from).normalized;
            _mouth = Aim - _dir * settings.mouthDistance;
            _impactSpeed = _blow * settings.jetSpeed * Mathf.Min(1f, settings.jetCore / settings.mouthDistance);

            // 殘留亂流：吹的時候往當下強度靠，停了慢慢消退
            float target = _impactSpeed * settings.turbulence * 0.8f;
            if (target > _resid) _resid += (target - _resid) * (1f - Mathf.Exp(-dt / 0.25f));
            else _resid *= Mathf.Exp(-dt / settings.turbulenceDecay);

            bool airActive = _impactSpeed > 0.05f || _resid > 0.05f;
            var g = Physics.gravity;
            int flying = 0, onBox = 0;
            float maxY = 0f;
            System.Array.Clear(_faceLeft, 0, 6);

            for (int i = 0; i < _n; i++)
            {
                var p = _pos[i];
                if (_state[i] != Flying)
                {
                    if (airActive && checkStuck && AirBound(p) > _adh[i])
                    {
                        var u = Air(p, out float pressure);
                        var nrm = _nrm[i];
                        float un = Vector3.Dot(u, nrm);
                        float shear = (u - nrm * un).magnitude;
                        float effective = shear + 0.5f * pressure + Mathf.Max(0f, un);
                        if (effective > _adh[i])
                        {
                            // 被吹起：往表面外彈一點，速度先拿一部分當地氣流
                            _state[i] = Flying;
                            _home[i] = false;
                            float kick = Mathf.Min(effective, 6f) * (0.12f + 0.2f * Hash(i));
                            _vel[i] = u * 0.5f + nrm * kick;
                            TotalDetached++;
                            _coverDirty = true;
                        }
                    }
                    if (_state[i] != Flying)
                    {
                        if (_state[i] == OnBox) onBox++;
                        if (_home[i]) _faceLeft[_face[i]]++;
                        continue;
                    }
                }

                // 在空中：隱式積分 dv/dt = (u - v)/tau + g
                var air = Air(p, out _);
                float tau = _tau[i];
                var v = (_vel[i] + dt * (air / tau + g)) / (1f + dt / tau);
                p += v * dt;
                _vel[i] = v;

                if (Collide(ref p, out var n, out byte where))
                {
                    _state[i] = where;
                    _nrm[i] = n;
                    _vel[i] = Vector3.zero;
                    _coverDirty = true;
                    if (where == OnBox) onBox++;
                }
                else
                {
                    flying++;
                    if (p.y > maxY) maxY = p.y;
                }
                _pos[i] = p;
            }
            FlyingCount = flying;
            StuckOnBox = onBox;
            MaxFlyingY = flying > 0 ? maxY : 0f;
        }

        /// <summary>碰到箱子、地面、牆就停住，回傳停在哪種表面和表面法向。</summary>
        bool Collide(ref Vector3 p, out Vector3 n, out byte where)
        {
            n = Vector3.up;
            where = OnOther;
            float eps = 0.003f;
            if (p.x > _boxMin.x && p.x < _boxMax.x && p.y > _boxMin.y && p.y < _boxMax.y && p.z > _boxMin.z && p.z < _boxMax.z)
            {
                // 推到最近的面外
                float dxMin = p.x - _boxMin.x, dxMax = _boxMax.x - p.x;
                float dyMax = _boxMax.y - p.y;
                float dzMin = p.z - _boxMin.z, dzMax = _boxMax.z - p.z;
                float best = dyMax; n = Vector3.up;
                if (dxMin < best) { best = dxMin; n = Vector3.left; }
                if (dxMax < best) { best = dxMax; n = Vector3.right; }
                if (dzMin < best) { best = dzMin; n = Vector3.back; }
                if (dzMax < best) { best = dzMax; n = Vector3.forward; }
                p += n * (best + eps);
                where = OnBox;
                return true;
            }
            if (p.y < roomMin.y) { p.y = roomMin.y + eps; n = Vector3.up; return true; }
            if (p.y > roomMax.y) { p.y = roomMax.y - eps; n = Vector3.down; return true; }
            if (p.x < roomMin.x) { p.x = roomMin.x + eps; n = Vector3.right; return true; }
            if (p.x > roomMax.x) { p.x = roomMax.x - eps; n = Vector3.left; return true; }
            if (p.z < roomMin.z) { p.z = roomMin.z + eps; n = Vector3.forward; return true; }
            if (p.z > roomMax.z) { p.z = roomMax.z - eps; n = Vector3.back; return true; }
            return false;
        }

        /// <summary>
        /// p 點表面風速的便宜上限（不算遮擋和亂流的相位）：連這個都小於附著力的灰一定吹不起來，直接跳過。
        /// 係數涵蓋表面轉向後的散開＋撞擊（約 1.6 倍）、往上捲的氣流和亂流的最大值。
        /// </summary>
        float AirBound(Vector3 p)
        {
            float jet = 0f;
            Vector3 rel = p - _mouth;
            float s = Vector3.Dot(rel, _dir);
            if (s > 0f)
            {
                float r2 = (rel - _dir * s).sqrMagnitude;
                float b = settings.jetRadius0 + settings.jetSpread * s;
                jet = _blow * settings.jetSpeed * Mathf.Min(1f, settings.jetCore / s) * Mathf.Exp(-r2 / (b * b));
            }
            float d2 = (p - Aim).sqrMagnitude;
            return jet * (1.6f + settings.turbulence * 1.2f)
                + _impactSpeed * settings.rollUp * 1.5f * Mathf.Exp(-d2 / (settings.rollUpRadius * settings.rollUpRadius))
                + _resid * 1.2f * Mathf.Exp(-d2 / (settings.turbulenceRadius * settings.turbulenceRadius));
        }

        /// <summary>p 點的氣流速度；pressure＝正面撞上表面的速度（給附著判斷用）。</summary>
        public Vector3 Air(Vector3 p, out float pressure)
        {
            pressure = 0f;
            Vector3 u = Vector3.zero;
            float jetHere = 0f;

            if (_impactSpeed > 0.01f)
            {
                // 1. 噴流
                Vector3 rel = p - _mouth;
                float s = Vector3.Dot(rel, _dir);
                if (s > 0f)
                {
                    float r2 = (rel - _dir * s).sqrMagnitude;
                    float b = settings.jetRadius0 + settings.jetSpread * s;
                    float speed = _blow * settings.jetSpeed * Mathf.Min(1f, settings.jetCore / s) * Mathf.Exp(-r2 / (b * b));
                    if (speed > 0.02f)
                    {
                        if (Occluded(_mouth, p)) speed *= settings.shadowFactor;
                        u = _dir * speed;
                        jetHere = speed;
                    }
                }

                // 2. 撞到箱子或地面：往裡的分量轉成沿表面散開，帶一點往外翻
                float sd = BoxDistance(p, out Vector3 n);
                if (sd < settings.deflectRange) Deflect(ref u, ref pressure, p, n, 1f - Mathf.Clamp01(sd / settings.deflectRange));
                float fy = p.y - roomMin.y;
                if (fy < settings.deflectRange) Deflect(ref u, ref pressure, p, Vector3.up, 1f - Mathf.Clamp01(fy / settings.deflectRange));

                // 3. 撞擊點附近往上捲的氣流，噴流核心裡不加
                Vector3 d = p - Aim;
                float roll = _impactSpeed * settings.rollUp * Mathf.Exp(-d.sqrMagnitude / (settings.rollUpRadius * settings.rollUpRadius));
                if (roll > 0.01f)
                {
                    float core = Mathf.Clamp01(1f - jetHere / Mathf.Max(0.1f, _impactSpeed));
                    Vector3 outward = new Vector3(d.x, 0f, d.z);
                    u += (Vector3.up + outward * 0.6f) * roll * core;
                }
            }

            // 4. 亂流：噴流裡的＋撞擊點附近殘留的
            float near = Mathf.Exp(-(p - Aim).sqrMagnitude / (settings.turbulenceRadius * settings.turbulenceRadius));
            float amp = jetHere * settings.turbulence + _resid * near;
            if (amp > 0.01f) u += Turbulence(p, _time) * amp;
            return u;
        }

        void Deflect(ref Vector3 u, ref float pressure, Vector3 p, Vector3 n, float w)
        {
            float un = Vector3.Dot(u, n);
            if (un >= 0f) return;
            Vector3 t = p - Aim;
            t -= n * Vector3.Dot(t, n);
            float tl = t.magnitude;
            Vector3 td = tl > 1e-4f ? t / tl : Vector3.zero;
            u -= n * un * w;
            u += (td * 0.6f + n * 0.25f) * (-un) * w;
            pressure = Mathf.Max(pressure, -un * w);
        }

        /// <summary>到箱子表面的距離（箱外為正）和最近一面的法向。</summary>
        float BoxDistance(Vector3 p, out Vector3 n)
        {
            Vector3 c = boxCenter, h = boxSize * 0.5f;
            Vector3 q = p - c;
            Vector3 a = new Vector3(Mathf.Abs(q.x) - h.x, Mathf.Abs(q.y) - h.y, Mathf.Abs(q.z) - h.z);
            if (a.x >= a.y && a.x >= a.z) n = new Vector3(Mathf.Sign(q.x), 0f, 0f);
            else if (a.y >= a.z) n = new Vector3(0f, Mathf.Sign(q.y), 0f);
            else n = new Vector3(0f, 0f, Mathf.Sign(q.z));
            Vector3 o = Vector3.Max(a, Vector3.zero);
            return o.sqrMagnitude > 0f ? o.magnitude : Mathf.Max(a.x, Mathf.Max(a.y, a.z));
        }

        /// <summary>嘴到 p 的直線有沒有穿過箱子（箱子內縮一點，貼在表面上的灰不算被自己擋住）。</summary>
        bool Occluded(Vector3 a, Vector3 b)
        {
            Vector3 mn = _boxMin + Vector3.one * 0.02f, mx = _boxMax - Vector3.one * 0.02f;
            Vector3 d = b - a;
            float t0 = 0f, t1 = 1f;
            for (int k = 0; k < 3; k++)
            {
                if (Mathf.Abs(d[k]) < 1e-6f)
                {
                    if (a[k] < mn[k] || a[k] > mx[k]) return false;
                    continue;
                }
                float inv = 1f / d[k];
                float ta = (mn[k] - a[k]) * inv, tb = (mx[k] - a[k]) * inv;
                if (ta > tb) (ta, tb) = (tb, ta);
                t0 = Mathf.Max(t0, ta);
                t1 = Mathf.Min(t1, tb);
                if (t0 > t1) return false;
            }
            return true;
        }

        /// <summary>無散度的亂流場：每個分量都不含自己那個座標，所以 div = 0。大小約 1。</summary>
        static Vector3 Turbulence(Vector3 p, float t)
        {
            return new Vector3(
                Mathf.Sin(1.7f * p.y + 2.3f * p.z + 1.3f * t) + 0.5f * Mathf.Sin(4.1f * p.y - 3.3f * p.z + 2.9f * t + 1f),
                Mathf.Sin(1.9f * p.z + 2.1f * p.x + 1.1f * t + 2f) + 0.5f * Mathf.Sin(3.7f * p.z + 4.3f * p.x - 2.3f * t),
                Mathf.Sin(2.2f * p.x + 1.6f * p.y + 1.7f * t + 4f) + 0.5f * Mathf.Sin(3.9f * p.x - 4.6f * p.y + 2.1f * t + 3f)) * 0.75f;
        }

        static float Hash(int i)
        {
            uint x = (uint)i * 2654435761u;
            x ^= x >> 15;
            x *= 2246822519u;
            x ^= x >> 13;
            return (x & 0xffffff) / 16777215f;
        }

        void WriteParticles()
        {
            if (_ps == null) return;
            var L = (-lightDir).normalized;
            for (int i = 0; i < _n; i++)
            {
                float shade, alpha;
                if (_state[i] == Flying)
                {
                    shade = 0.85f;
                    alpha = 0.55f;
                }
                else
                {
                    shade = 0.5f + 0.5f * Mathf.Max(0f, Vector3.Dot(_nrm[i], L));
                    alpha = 0.6f; // 貼著的灰主要靠灰塵層呈現，粒子只當顆粒感
                }
                shade *= 0.9f + 0.2f * Hash(i);
                _parts[i].position = _pos[i];
                _parts[i].startSize = _size[i];
                _parts[i].startColor = new Color(settings.dustColor.r * shade, settings.dustColor.g * shade, settings.dustColor.b * shade, alpha);
                _parts[i].remainingLifetime = 1e6f;
                _parts[i].startLifetime = 1e6f;
                _parts[i].velocity = Vector3.zero;
            }
            _ps.SetParticles(_parts, _n);
        }
    }
}
