using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace ShadowDust.DustBox
{
    /// <summary>
    /// 麥克風吹氣感測：輸出 Strength（0 到 1）。
    /// 判斷兩件事：音量比環境噪音高多少（dB），以及頻譜平不平（spectral flatness）。
    /// 吹氣是寬頻氣流噪音，頻譜平；說話、唱歌是一根根諧波，頻譜不平，所以講話不會被當成吹氣。
    /// 按住 B 或空白鍵＝用力吹（沒有麥克風時測試用）。K 重新量環境噪音，G 開關「只認吹氣」。
    /// L 開始／停止錄音：原始聲音存成 wav，每段分析結果存成 csv，拿來對照真實吹氣調門檻。
    /// 第一次用時 macOS 會問 Unity 能不能用麥克風，要按允許。
    /// </summary>
    public class MicBlowDetector : MonoBehaviour
    {
        [Tooltip("可調數值都在這個設定檔（Assets/DustBox/Settings/DustBoxSettings.asset）")]
        public DustBoxSettings settings;
        public int sampleRate = 44100;
        [Tooltip("每次分析的樣本數（2 的次方）")]
        public int window = 2048;

        [Header("測試")]
        [Tooltip("大於等於 0 時直接用這個值當吹氣強度（自動測試用）")]
        public float overrideStrength = -1f;
        [Tooltip("測試直接用 Feed 餵聲音時打開，Update 就不再動 Strength")]
        public bool manualFeed;

        public float Strength { get; private set; }
        public float Raw { get; private set; }
        public float Db { get; private set; } = -100f;
        public float NoiseFloorDb { get; private set; } = -60f;
        public float Flatness { get; private set; }
        public bool Running { get; private set; }
        public string Status { get; private set; } = "未啟動";
        public bool Recording => _rec != null;
        public float RecordSeconds => _rec == null ? 0f : _rec.Count / (float)Mathf.Max(1, _clip != null ? _clip.frequency : sampleRate);
        public string LastRecording { get; private set; }

        AudioClip _clip;
        string _dev;
        float[] _buf, _a, _b, _re, _im, _hann;
        readonly double[] _lp = new double[16];
        float _calibrateUntil;
        bool _testMode;
        string _deviceOverride;
        float _loudTime;
        List<float> _rec;
        StringBuilder _recCsv;
        int _recPos;
        float _recT;
        float[] _chunk;

        void Awake()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "-dusttest") _testMode = true;
                if (args[i] == "-micdevice" && i + 1 < args.Length) _deviceOverride = args[i + 1];
            }
            Alloc();
        }

        void Alloc()
        {
            window = Mathf.ClosestPowerOfTwo(Mathf.Max(256, window));
            _buf = new float[window];
            _re = new float[window];
            _im = new float[window];
            _hann = new float[window];
            for (int i = 0; i < window; i++) _hann[i] = 0.5f - 0.5f * Mathf.Cos(2f * Mathf.PI * i / (window - 1));
        }

        void Start()
        {
            if (_testMode) { Status = "自動測試（不開麥克風）"; return; }
            StartMic();
        }

        public void StartMic()
        {
            if (Microphone.devices.Length == 0)
            {
                Status = "找不到麥克風，按住 B 或空白鍵模擬吹氣";
                return;
            }
            _dev = ResolveDevice(_deviceOverride ?? settings.microphone);
            Microphone.GetDeviceCaps(_dev, out int minF, out int maxF);
            int rate = sampleRate;
            if (maxF > 0) rate = Mathf.Clamp(rate, Mathf.Max(minF, 8000), maxF);
            _clip = Microphone.Start(_dev, true, 1, rate);
            Running = _clip != null;
            Status = Running ? $"麥克風：{(_dev ?? "系統預設")}（{rate} Hz）" : "麥克風開不起來";
            Debug.Log($"[MicBlow] {Status}；可用裝置：{string.Join("、", Microphone.devices)}");
            Recalibrate();
        }

        /// <summary>
        /// auto → Mac 找名稱有 MacBook／Built-in／內建 的裝置（系統預設常是藍牙耳機，一開麥克風耳機就變通話音質），其他平台用系統預設；
        /// 用 Quest Link 玩時（電腦上有 VR 頭盔在跑），auto 改用頭盔的麥克風（Headset Microphone (Oculus Virtual Audio Device)）。
        /// default 或空字串 → 系統預設；其他照名稱找（包含就算）。
        /// </summary>
        static string ResolveDevice(string want)
        {
            if (string.IsNullOrEmpty(want) || want == "default") return null;
            if (want == "auto" && UnityEngine.XR.XRSettings.isDeviceActive)
                foreach (var d in Microphone.devices)
                    if (d.Contains("Oculus") || d.Contains("Headset Microphone")) return d;
            bool mac = Application.platform == RuntimePlatform.OSXEditor || Application.platform == RuntimePlatform.OSXPlayer;
            if (want == "auto" && !mac) return null;
            foreach (var d in Microphone.devices)
            {
                if (want == "auto" || want == "builtin")
                {
                    if (d.Contains("MacBook") || d.Contains("Built-in") || d.Contains("內建")) return d;
                }
                else if (d == want || d.Contains(want)) return d;
            }
            if (want != "auto") Debug.LogWarning($"[MicBlow] 找不到「{want}」，改用系統預設麥克風");
            return null;
        }

        public void Recalibrate()
        {
            NoiseFloorDb = 0f;
            _calibrateUntil = Time.time + 1.0f;
        }

        void OnDisable()
        {
            if (Running) Microphone.End(_dev);
            Running = false;
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.K)) Recalibrate();
            if (Input.GetKeyDown(KeyCode.G)) settings.useFlatnessGate = !settings.useFlatnessGate;
            if (Input.GetKeyDown(KeyCode.L) && Running) { if (Recording) StopRecording(); else StartRecording(); }

            if (manualFeed) return;
            float target = 0f;
            if (Running && ReadLatest())
            {
                target = ProcessBlock(_buf, _clip.frequency, Time.deltaTime);
                if (Recording) CaptureRecording();
            }

            bool key = Input.GetKey(KeyCode.B) || Input.GetKey(KeyCode.Space);
            if (overrideStrength >= 0f) Strength = overrideStrength;
            else Smooth(key ? 1f : target, Time.deltaTime);
        }

        void Smooth(float target, float dt)
        {
            float tau = target > Strength ? settings.attack : settings.release;
            Strength += (target - Strength) * (1f - Mathf.Exp(-dt / Mathf.Max(1e-3f, tau)));
        }

        /// <summary>讀麥克風環形緩衝區最新的 window 個樣本。</summary>
        bool ReadLatest()
        {
            int pos = Microphone.GetPosition(_dev);
            int n = _clip.samples;
            if (pos <= 0 && !Microphone.IsRecording(_dev)) return false;
            int start = pos - window;
            if (start >= 0)
            {
                _clip.GetData(_buf, start);
                return true;
            }
            // 繞回去：前半段從環形尾端讀，後半段從頭讀
            int tail = -start;
            if (_a == null || _a.Length != tail) _a = new float[tail];
            if (_b == null || _b.Length != window - tail) _b = new float[window - tail];
            _clip.GetData(_a, n - tail);
            if (_b.Length > 0) _clip.GetData(_b, 0);
            Array.Copy(_a, 0, _buf, 0, tail);
            Array.Copy(_b, 0, _buf, tail, _b.Length);
            return true;
        }

        /// <summary>分析一段聲音，更新 dB、噪音底、平坦度，回傳這一段的吹氣強度（沒平滑）。測試也直接呼叫這裡。</summary>
        public float ProcessBlock(float[] samples, int rate, float dt)
        {
            Analyze(samples, rate, out float rms, out float flat);
            Db = 20f * Mathf.Log10(rms + 1e-7f);
            // 全零（麥克風剛啟動、還沒有資料）不是環境噪音，不拿來量噪音底，也不算吹
            if (Db < settings.minFloorDb)
            {
                if (_calibrateUntil > 0f && NoiseFloorDb == 0f) _calibrateUntil = Time.time + 1.0f;
                Raw = 0f;
                Flatness += (0f - Flatness) * (1f - Mathf.Exp(-dt / Mathf.Max(1e-3f, settings.flatnessSmoothing)));
                return 0f;
            }
            if (Time.time < _calibrateUntil || NoiseFloorDb == 0f)
                NoiseFloorDb = NoiseFloorDb == 0f ? Db : Mathf.Min(NoiseFloorDb, Db);
            else if (Db < NoiseFloorDb)
                NoiseFloorDb = Mathf.Lerp(NoiseFloorDb, Db, 0.3f);
            else if (Raw < 0.05f)
                NoiseFloorDb += 1.5f * dt; // 環境變吵時慢慢跟上，吹的時候不動
            else if (_loudTime > settings.loudAdaptAfter)
                NoiseFloorDb += 4f * dt; // 一直「在吹」好幾秒不像真的吹氣，比較像環境變吵了
            NoiseFloorDb = Mathf.Max(NoiseFloorDb, settings.minFloorDb);

            Raw = Mathf.Clamp01((Db - NoiseFloorDb - settings.onsetDb) / Mathf.Max(1f, settings.rangeDb));
            _loudTime = Raw > 0.05f ? _loudTime + dt : 0f;
            // 安靜時往 0 退：有聲音之後要平一陣子才算吹氣，講話開頭不會因為前面的環境噪音很平而誤觸發
            float flatTarget = Raw > 0f ? flat : 0f;
            Flatness += (flatTarget - Flatness) * (1f - Mathf.Exp(-dt / Mathf.Max(1e-3f, settings.flatnessSmoothing)));
            float gate = settings.useFlatnessGate ? Smooth01(settings.flatnessGate.x, settings.flatnessGate.y, Flatness) : 1f;
            if (_recCsv != null)
                _recCsv.Append($"{_recT:0.000},{Db:0.0},{NoiseFloorDb:0.0},{flat:0.000},{Flatness:0.000},{Raw:0.000},{Raw * gate:0.000}\n");
            _recT += dt;
            return Raw * gate;
        }

        // ---------- 錄音（除錯用） ----------

        void StartRecording()
        {
            _rec = new List<float>(_clip.frequency * 30);
            _recCsv = new StringBuilder("t,db,floor_db,flat_block,flat_smooth,raw,target\n");
            _recPos = Microphone.GetPosition(_dev);
            _recT = 0f;
            Debug.Log("[MicBlow] 開始錄音");
        }

        /// <summary>把上次讀到現在之間新進來的樣本全部接到錄音裡（不是只取最後一個 window）。</summary>
        void CaptureRecording()
        {
            int pos = Microphone.GetPosition(_dev), n = _clip.samples;
            int count = (pos - _recPos + n) % n;
            if (count == 0) return;
            if (_chunk == null || _chunk.Length != n) _chunk = new float[n];
            _clip.GetData(_chunk, 0);
            for (int i = 0; i < count; i++) _rec.Add(_chunk[(_recPos + i) % n]);
            _recPos = pos;
        }

        void StopRecording()
        {
            string dir = Application.isEditor
                ? Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "out"))
                : Application.persistentDataPath;
            Directory.CreateDirectory(dir);
            string stem = Path.Combine(dir, "mic_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            WriteWav(stem + ".wav", _rec, _clip.frequency);
            File.WriteAllText(stem + ".csv", _recCsv.ToString());
            LastRecording = stem + ".wav";
            Debug.Log($"[MicBlow] 錄音存到 {LastRecording}（{RecordSeconds:0.0} 秒）");
            _rec = null;
            _recCsv = null;
        }

        static void WriteWav(string path, List<float> x, int rate)
        {
            using var w = new BinaryWriter(File.Create(path));
            int bytes = x.Count * 2;
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + bytes);
            w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(bytes);
            foreach (float v in x) w.Write((short)Mathf.Clamp(Mathf.RoundToInt(v * 32767f), -32768, 32767));
        }

        /// <summary>給測試用：直接餵一段聲音並更新 Strength（不經過麥克風）。</summary>
        public void Feed(float[] samples, int rate, float dt)
        {
            float t = ProcessBlock(samples, rate, dt);
            Smooth(t, dt);
        }

        static float Smooth01(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / Mathf.Max(1e-5f, b - a));
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// RMS 與 80 Hz 到 6 kHz 的頻譜平坦度。整段切成每 16 格一小段，每段先扣掉對數功率的斜率，
        /// 再算幾何平均 / 算術平均，最後照能量加權平均。
        /// 吹在麥克風上的風噪低頻很重、頻譜很斜，扣掉斜率後每一小段仍然是平的；諧波在小段裡則是一根根尖峰。
        /// </summary>
        public void Analyze(float[] x, int rate, out float rms, out float flatness)
        {
            int n = window;
            double sq = 0;
            for (int i = 0; i < n; i++)
            {
                sq += x[i] * x[i];
                _re[i] = x[i] * _hann[i];
                _im[i] = 0f;
            }
            rms = (float)Math.Sqrt(sq / n);
            Fft(_re, _im);
            int lo = Mathf.Max(1, Mathf.RoundToInt(80f * n / rate));
            int hi = Mathf.Min(n / 2 - 1, Mathf.RoundToInt(6000f * n / rate));
            const int band = 16;
            double wSum = 0, fSum = 0;
            for (int b0 = lo; b0 + band - 1 <= hi; b0 += band)
            {
                double sum = 0, logMean = 0, slopeNum = 0, slopeDen = 0;
                for (int k = 0; k < band; k++)
                {
                    int bin = b0 + k;
                    double p = (double)_re[bin] * _re[bin] + (double)_im[bin] * _im[bin] + 1e-12;
                    sum += p;
                    _lp[k] = Math.Log(p);
                    logMean += _lp[k];
                }
                logMean /= band;
                for (int k = 0; k < band; k++)
                {
                    double c = k - (band - 1) * 0.5;
                    slopeNum += c * _lp[k];
                    slopeDen += c * c;
                }
                double slope = slopeNum / slopeDen, expSum = 0;
                for (int k = 0; k < band; k++)
                    expSum += Math.Exp(_lp[k] - logMean - slope * (k - (band - 1) * 0.5));
                double f = band / expSum;
                fSum += f * sum;
                wSum += sum;
            }
            flatness = wSum > 0 ? (float)(fSum / wSum) : 0f;
        }

        static void Fft(float[] re, float[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j)
                {
                    (re[i], re[j]) = (re[j], re[i]);
                    (im[i], im[j]) = (im[j], im[i]);
                }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2 * Math.PI / len;
                float wr = (float)Math.Cos(ang), wi = (float)Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    float cr = 1f, ci = 0f;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int a = i + k, b = i + k + len / 2;
                        float tr = re[b] * cr - im[b] * ci;
                        float ti = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - tr;
                        im[b] = im[a] - ti;
                        re[a] += tr;
                        im[a] += ti;
                        float ncr = cr * wr - ci * wi;
                        ci = cr * wi + ci * wr;
                        cr = ncr;
                    }
                }
            }
        }
    }
}
