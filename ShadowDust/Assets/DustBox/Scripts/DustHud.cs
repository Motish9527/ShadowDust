using UnityEngine;

namespace ShadowDust.DustBox
{
    /// <summary>
    /// 左上角狀態：吹氣強度條、麥克風音量與平坦度、灰塵還剩多少；瞄準點畫一個圈。
    /// 下面是靈敏度面板：用滑桿直接調觸發門檻、全力門檻、只認吹氣的平坦度門檻、風力。
    /// 滑桿改的是 DustBoxSettings 設定檔本身，所以在編輯器 Play 中調好的值停止後還在（會自動存檔）。
    /// </summary>
    public class DustHud : MonoBehaviour
    {
        public MicBlowDetector detector;
        public DustField field;
        public bool show = true;

        const float GateWidth = 0.12f;
        const float MeterDb = 50f;

        GUIStyle _style, _small, _box;
        Texture2D _white;
        DustBoxSettings S => detector.settings;
        string _saved;
        float _changedAt = -1f;

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.Tab)) show = !show;
            if (detector == null || field == null) return;
            // 數值變了就把設定檔標成已修改，停手 0.5 秒後存檔（拖滑桿時不用每幀寫檔）
            string now = Snapshot();
            if (_saved == null) _saved = now;
            if (now != _saved) { _saved = now; _changedAt = Time.unscaledTime; }
            if (_changedAt > 0f && Time.unscaledTime - _changedAt > 0.5f)
            {
                _changedAt = -1f;
#if UNITY_EDITOR
                UnityEditor.EditorUtility.SetDirty(S);
                UnityEditor.AssetDatabase.SaveAssetIfDirty(S);
#endif
            }
        }

        string Snapshot() => $"{S.onsetDb:0.0}|{S.rangeDb:0.0}|{S.flatnessGate.x:0.000}|{S.useFlatnessGate}|{S.jetSpeed:0.0}";

        /// <summary>回到程式裡寫的預設值（DustBoxSettings.cs 的初始值）。</summary>
        void ResetDefaults()
        {
            var d = ScriptableObject.CreateInstance<DustBoxSettings>();
            S.onsetDb = d.onsetDb;
            S.rangeDb = d.rangeDb;
            S.flatnessGate = d.flatnessGate;
            S.useFlatnessGate = d.useFlatnessGate;
            S.jetSpeed = d.jetSpeed;
            Destroy(d);
        }

        void SetGate(float x) => S.flatnessGate = new Vector2(x, x + GateWidth);

        void OnGUI()
        {
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label) { fontSize = 16 };
                _style.normal.textColor = new Color(0.96f, 0.93f, 0.86f);
                _small = new GUIStyle(_style) { fontSize = 13 };
                _box = new GUIStyle(GUI.skin.box);
                _white = Texture2D.whiteTexture;
            }

            if (field != null && field.cam != null)
            {
                var sp = field.cam.WorldToScreenPoint(field.Aim);
                if (sp.z > 0f)
                {
                    float r = 10f + 26f * (detector != null ? detector.Strength : 0f);
                    var c = GUI.color;
                    GUI.color = new Color(1f, 0.95f, 0.8f, 0.7f);
                    var lab = new GUIStyle(_style) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(r * 1.6f) };
                    GUI.Label(new Rect(sp.x - r * 2f, Screen.height - sp.y - r * 2f, r * 4f, r * 4f), "◯", lab);
                    GUI.color = c;
                }
            }
            if (!show)
            {
                if (field != null) field.blockedScreenRect = default;
                return;
            }

            GUI.Label(new Rect(14, 10, 1400, 24), "吹麥克風把灰塵吹掉｜滑鼠指哪裡就往哪裡吹｜按住 B 或空白鍵＝用力吹｜R 重新鋪灰塵｜K 重量環境噪音｜G 只認吹氣 開／關｜L 錄音（調門檻用）｜Tab 隱藏說明｜F1 換到手影", _style);
            if (detector != null)
            {
                float s = detector.Strength;
                DrawBar(new Rect(14, 38, 260, 16), s, new Color(0.95f, 0.75f, 0.35f));
                GUI.Label(new Rect(284, 34, 1200, 24),
                    $"吹氣 {s * 100f:0}%　音量 {detector.Db:0} dB（環境 {detector.NoiseFloorDb:0} dB）　頻譜平坦度 {detector.Flatness:0.00}{(S.useFlatnessGate ? $"（≥ {S.flatnessGate.x:0.00} 才算吹氣）" : "（不檢查，講話也算）")}", _small);
                string rec = detector.Recording ? $"　● 錄音中 {detector.RecordSeconds:0} 秒（再按 L 停止）"
                    : detector.LastRecording != null ? $"　已存 {detector.LastRecording}" : "";
                GUI.Label(new Rect(14, 58, 1400, 22), detector.Status + rec, _small);
            }
            if (field != null)
                GUI.Label(new Rect(14, 80, 1200, 22),
                    $"箱子上的灰塵剩 {field.BoxCoverage * 100f:0}%　上面 {field.FaceRemaining(DustField.FaceTop) * 100f:0}%　前面 {field.FaceRemaining(DustField.FaceFront) * 100f:0}%　後面 {field.FaceRemaining(DustField.FaceBack) * 100f:0}%　空中 {field.FlyingCount} 顆／共 {field.Count} 顆", _small);

            if (detector != null && field != null) TuningPanel(new Rect(10, 108, 600, 200));
        }

        /// <summary>靈敏度面板。音量條的刻度跟著滑桿動：黃線＝開始算吹，橘線＝全力；平坦度滑桿上的白線是現在的值。</summary>
        void TuningPanel(Rect r)
        {
            field.blockedScreenRect = r;
            GUI.Box(r, GUIContent.none, _box);
            float x = r.x + 10, y = r.y + 6, labelW = 210, sliderX = x + labelW, sliderW = r.width - labelW - 80;

            GUI.Label(new Rect(x, y, 300, 22), "靈敏度（調了會存進設定檔）", _style);
            if (GUI.Button(new Rect(r.xMax - 330, y + 2, 112, 22), "重鋪灰塵（R）")) field.Scatter(Random.Range(0, int.MaxValue));
            if (GUI.Button(new Rect(r.xMax - 210, y + 2, 110, 22), "重量環境噪音")) detector.Recalibrate();
            if (GUI.Button(new Rect(r.xMax - 92, y + 2, 82, 22), "恢復預設")) ResetDefaults();
            y += 30;

            // 音量條：0 到 50 dB（比環境大多少）
            float above = Mathf.Max(0f, detector.Db - detector.NoiseFloorDb);
            GUI.Label(new Rect(x, y - 3, labelW, 22), $"現在比環境大 {above:0} dB", _small);
            var bar = new Rect(sliderX, y, sliderW, 14);
            DrawBar(bar, above / MeterDb, detector.Raw > 0f ? new Color(0.95f, 0.75f, 0.35f) : new Color(0.6f, 0.6f, 0.6f));
            Tick(bar, S.onsetDb / MeterDb, new Color(1f, 0.95f, 0.3f));
            Tick(bar, (S.onsetDb + S.rangeDb) / MeterDb, new Color(1f, 0.5f, 0.2f));
            y += 26;

            S.onsetDb = Slider(ref y, x, sliderX, sliderW, $"觸發門檻 {S.onsetDb:0} dB（小＝敏感）", S.onsetDb, 2f, 30f, 1f);
            S.rangeDb = Slider(ref y, x, sliderX, sliderW, $"再大 {S.rangeDb:0} dB 算全力", S.rangeDb, 4f, 40f, 1f);

            S.useFlatnessGate = GUI.Toggle(new Rect(x, y - 2, labelW, 22), S.useFlatnessGate, $" 只認吹氣 ≥ {S.flatnessGate.x:0.00}");
            GUI.enabled = S.useFlatnessGate;
            float g = GUI.HorizontalSlider(new Rect(sliderX, y + 3, sliderW, 16), S.flatnessGate.x, 0.05f, 0.6f);
            GUI.enabled = true;
            g = Mathf.Round(g * 100f) / 100f;
            if (!Mathf.Approximately(g, S.flatnessGate.x)) SetGate(g);
            Tick(new Rect(sliderX + 5, y + 3, sliderW - 10, 16), (detector.Flatness - 0.05f) / 0.55f, Color.white);
            GUI.Label(new Rect(sliderX + sliderW + 8, y - 2, 70, 22), $"現在 {detector.Flatness:0.00}", _small);
            y += 28;

            S.jetSpeed = Slider(ref y, x, sliderX, sliderW, $"風力 {S.jetSpeed:0} m/s", S.jetSpeed, 3f, 25f, 0.5f);
            GUI.Label(new Rect(x, y - 4, r.width - 20, 22), "音量條：黃線＝開始算吹、橘線＝全力。吹了沒反應又看到白線在門檻左邊，就把「只認吹氣」往左拉", _small);
        }

        float Slider(ref float y, float x, float sliderX, float sliderW, string label, float v, float min, float max, float step)
        {
            GUI.Label(new Rect(x, y - 2, sliderX - x, 22), label, _small);
            float nv = GUI.HorizontalSlider(new Rect(sliderX, y + 3, sliderW, 16), v, min, max);
            y += 28;
            return Mathf.Round(nv / step) * step;
        }

        void Tick(Rect r, float t, Color col)
        {
            if (t < 0f || t > 1f) return;
            var c = GUI.color;
            GUI.color = col;
            GUI.DrawTexture(new Rect(r.x + r.width * t - 1f, r.y - 3f, 2f, r.height + 6f), _white);
            GUI.color = c;
        }

        void DrawBar(Rect r, float v, Color col)
        {
            var c = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.5f);
            GUI.DrawTexture(r, _white);
            GUI.color = col;
            GUI.DrawTexture(new Rect(r.x, r.y, r.width * Mathf.Clamp01(v), r.height), _white);
            GUI.color = c;
        }
    }
}
