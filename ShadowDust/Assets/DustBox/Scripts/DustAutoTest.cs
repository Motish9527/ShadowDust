using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;

namespace ShadowDust.DustBox
{
    /// <summary>
    /// 吹灰塵場景的自動測試：啟動參數帶 -dusttest 輸出資料夾 時執行，平常什麼都不做。
    /// 麥克風：直接餵合成聲音，白噪音、低頻很重的風噪要觸發，同樣大聲的諧波（像講話、唱歌）不觸發，關掉平坦度檢查後諧波會觸發。
    /// 灰塵：不吹時不動；吹前面時灰塵被吹起、飛得比箱子高、前面變乾淨、後面被箱子擋住；停止後落定；吹上面時上面變乾淨；R 重鋪。
    /// 截圖並寫 result.json 後結束。
    /// </summary>
    public class DustAutoTest : MonoBehaviour
    {
        public MicBlowDetector detector;
        public DustField field;

        string _dir;
        readonly StringBuilder _json = new StringBuilder();
        int _pass, _total;
        readonly System.Random _rnd = new System.Random(7);

        void Awake()
        {
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-dusttest") _dir = args[i + 1];
        }

        IEnumerator Start()
        {
            if (_dir == null) yield break;
            Directory.CreateDirectory(_dir);
            field.useMouse = false;
            yield return MicChecks();
            yield return DustChecks();

            var outJson = $"{{\"pass\":{_pass},\"total\":{_total},\"checks\":[{_json}]}}";
            File.WriteAllText(Path.Combine(_dir, "result.json"), outJson);
            Debug.Log($"[DustAutoTest] {_pass}/{_total} 通過 → {_dir}");
            yield return new WaitForSeconds(0.3f);
            Application.Quit();
        }

        // ---------- 麥克風 ----------

        IEnumerator MicChecks()
        {
            detector.manualFeed = true;
            // 測演算法本身用原本的門檻；場景預設（觸發 8 dB、全力再 10 dB、平坦度 0.09）是 2026-11-11 使用者實吹調出來的，講話也會觸發
            float keepOnset = detector.settings.onsetDb, keepRange = detector.settings.rangeDb;
            Vector2 keepGate = detector.settings.flatnessGate;
            detector.settings.onsetDb = 10f;
            detector.settings.rangeDb = 20f;
            detector.settings.flatnessGate = new Vector2(0.38f, 0.50f);
            const int rate = 44100;
            var buf = new float[detector.window];
            double phase = 0;
            float brown = 0f;

            // 每一幀餵一段：kind 0 安靜環境、1 白噪音、2 風噪（低頻很重）、3 諧波（基頻 180 Hz）、4 全零（麥克風剛啟動）
            IEnumerator Feed(int kind, float seconds, float amp, System.Action<float, float> each = null)
            {
                float t = 0f;
                while (t < seconds)
                {
                    float dt = 1f / 60f;
                    for (int i = 0; i < buf.Length; i++)
                    {
                        float w = Gauss();
                        switch (kind)
                        {
                            case 0: buf[i] = 0.002f * w; break;
                            case 4: buf[i] = 0f; break;
                            case 1: buf[i] = amp * w; break;
                            case 2:
                                brown = brown * 0.995f + w * 0.1f;
                                buf[i] = amp * brown + 0.002f * Gauss();
                                break;
                            default:
                                phase += 2 * System.Math.PI * 180.0 / rate;
                                double v = 0;
                                for (int k = 1; k <= 24; k++) v += System.Math.Sin(phase * k) / k;
                                buf[i] = (float)(amp * 0.7 * v) + 0.002f * Gauss();
                                break;
                        }
                    }
                    detector.Feed(buf, rate, dt);
                    each?.Invoke(detector.Strength, detector.Raw);
                    t += dt;
                    yield return null;
                }
            }

            // 麥克風剛啟動的前幾格是全零，噪音底不能被拉到 -140 dB（實際踩過：拉下去之後安靜也一直在吹）
            detector.Recalibrate();
            yield return Feed(4, 0.5f, 0f);
            yield return Feed(0, 1.3f, 0f);
            float floor = detector.NoiseFloorDb;
            float maxQuiet = 0f;
            yield return Feed(0, 0.6f, 0f, (s, r) => maxQuiet = Mathf.Max(maxQuiet, s));
            Check("安靜時不算吹氣（開頭有全零也一樣）", maxQuiet < 0.05f && floor > detector.settings.minFloorDb, $"環境 {floor:0} dB，最大強度 {maxQuiet:0.00}");

            float white = 0f;
            yield return Feed(1, 0.8f, 0.2f, (s, r) => white = s);
            Check("白噪音（吹氣）會觸發", white > 0.6f, $"強度 {white:0.00}，平坦度 {detector.Flatness:0.00}");
            yield return Feed(0, 0.8f, 0f);

            float wind = 0f;
            yield return Feed(2, 0.8f, 0.2f, (s, r) => wind = s);
            Check("低頻很重的風噪（嘴對著麥克風吹）會觸發", wind > 0.5f, $"強度 {wind:0.00}，平坦度 {detector.Flatness:0.00}");
            yield return Feed(0, 0.8f, 0f);

            float harmMax = 0f, harmRaw = 0f;
            yield return Feed(3, 1.0f, 0.2f, (s, r) => { harmMax = Mathf.Max(harmMax, s); harmRaw = r; });
            Check("同樣大聲的諧波（講話、唱歌）不觸發", harmMax < 0.15f && harmRaw > 0.5f,
                $"最大強度 {harmMax:0.00}，音量本身夠大（raw {harmRaw:0.00}），平坦度 {detector.Flatness:0.00}");
            yield return Feed(0, 0.8f, 0f);

            detector.settings.useFlatnessGate = false;
            float harmOff = 0f;
            yield return Feed(3, 0.8f, 0.2f, (s, r) => harmOff = s);
            detector.settings.useFlatnessGate = true;
            Check("關掉平坦度檢查後諧波會觸發（證明是平坦度在擋）", harmOff > 0.6f, $"強度 {harmOff:0.00}");
            yield return Feed(0, 0.8f, 0f);

            detector.manualFeed = false;
            detector.settings.onsetDb = keepOnset;
            detector.settings.rangeDb = keepRange;
            detector.settings.flatnessGate = keepGate;
            detector.overrideStrength = 0f;
        }

        float Gauss()
        {
            double a = 1.0 - _rnd.NextDouble(), b = _rnd.NextDouble();
            return (float)(System.Math.Sqrt(-2.0 * System.Math.Log(a)) * System.Math.Cos(2.0 * System.Math.PI * b));
        }

        // ---------- 灰塵 ----------

        IEnumerator DustChecks()
        {
            field.Scatter(1);
            detector.overrideStrength = 0f;
            Vector3 top = field.boxCenter + new Vector3(0f, field.boxSize.y * 0.5f, -field.boxSize.z * 0.2f);
            Vector3 front = field.boxCenter + new Vector3(0f, field.boxSize.y * 0.15f, -field.boxSize.z * 0.5f);
            field.Aim = front;
            yield return new WaitForSeconds(0.5f);
            yield return Shot("1_dusty.png");
            Check("不吹時灰塵不動", field.TotalDetached == 0 && field.FlyingCount == 0,
                $"被吹起 {field.TotalDetached}，空中 {field.FlyingCount}，共 {field.Count} 顆");

            // 吹前面 2.5 秒
            float frontBefore = field.FaceRemaining(DustField.FaceFront);
            float spotBefore = field.RemainingNear(front, 0.35f);
            float boxTop = field.boxCenter.y + field.boxSize.y * 0.5f;
            int maxFlying = 0;
            float maxY = 0f;
            detector.overrideStrength = 1f;
            float t = 0f;
            bool shot = false;
            int frames = 0;
            while (t < 2.5f)
            {
                yield return null;
                t += Time.deltaTime;
                frames++;
                maxFlying = Mathf.Max(maxFlying, field.FlyingCount);
                maxY = Mathf.Max(maxY, field.MaxFlyingY);
                if (!shot && t > 1.2f) { shot = true; yield return Shot("2_blowing_front.png"); }
            }
            float frontAfter = field.FaceRemaining(DustField.FaceFront);
            float spotAfter = field.RemainingNear(front, 0.35f);
            float back = field.FaceRemaining(DustField.FaceBack);
            Check("全力吹時畫面順暢", frames / t >= 30f, $"平均 {frames / t:0} fps（{field.Count} 顆灰塵）");
            Check("吹氣時灰塵被吹起來", maxFlying > 1500, $"空中最多 {maxFlying} 顆，累計吹起 {field.TotalDetached}");
            Check("灰塵飛得比箱子高", maxY > boxTop + 0.4f, $"最高 y={maxY:0.00}，箱頂 y={boxTop:0.00}");
            Check("瞄準的地方被吹乾淨", spotAfter < spotBefore * 0.35f, $"瞄準點 35 公分內剩 {spotBefore * 100f:0}% → {spotAfter * 100f:0}%（整個前面 {frontBefore * 100f:0}% → {frontAfter * 100f:0}%）");
            Check("箱子背面被擋住吹不到", back > 0.85f, $"後面剩 {back * 100f:0}%");

            // 停止吹氣，等落定
            detector.overrideStrength = 0f;
            yield return new WaitForSeconds(0.6f);
            yield return Shot("3_after_stop.png");
            int flyingAt06 = field.FlyingCount;
            yield return new WaitForSeconds(5.4f);
            int at6 = field.FlyingCount;
            yield return new WaitForSeconds(9f);
            int settled = field.FlyingCount;
            Check("停止吹氣後灰塵還會飄一下", flyingAt06 > 50, $"停止 0.6 秒時空中還有 {flyingAt06} 顆");
            Check("停止吹氣後灰塵慢慢落定", at6 < flyingAt06 * 0.5f && settled < Mathf.Max(30, maxFlying / 50),
                $"空中 0.6 秒 {flyingAt06} → 6 秒 {at6} → 15 秒 {settled} 顆");
            yield return Shot("4_settled.png");

            // 吹上面
            float topBefore = field.RemainingNear(top, 0.35f);
            field.Aim = top;
            detector.overrideStrength = 1f;
            yield return new WaitForSeconds(2.5f);
            yield return Shot("5_blowing_top.png");
            detector.overrideStrength = 0f;
            float topAfter = field.RemainingNear(top, 0.35f);
            Check("吹上面時瞄準的地方變乾淨", topAfter < topBefore * 0.35f, $"上面瞄準點 35 公分內剩 {topBefore * 100f:0}% → {topAfter * 100f:0}%");
            yield return new WaitForSeconds(4f);
            yield return Shot("6_after_top.png");

            field.Scatter(2);
            yield return null;
            Check("R 重新鋪灰塵", field.BoxCoverage > 0.999f && field.FlyingCount == 0, $"箱子覆蓋 {field.BoxCoverage * 100f:0}%");
        }

        void Check(string name, bool ok, string detail)
        {
            _total++;
            if (ok) _pass++;
            if (_json.Length > 0) _json.Append(',');
            _json.Append($"{{\"name\":\"{name}\",\"ok\":{(ok ? "true" : "false")},\"detail\":\"{detail.Replace("\"", "'")}\"}}");
            Debug.Log($"[DustAutoTest] {(ok ? "PASS" : "FAIL")} {name}：{detail}");
        }

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, name));
        }
    }
}
