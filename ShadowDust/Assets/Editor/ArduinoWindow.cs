using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ShadowDust.EditorTools
{
    /// <summary>
    /// 選單「ShadowDust → Arduino：接線與測試」。不用開 Arduino IDE、終端機或 Python，在 Unity 裡就能：
    /// 燒程式、連線、看陀螺儀、試拉繩和氣泵、調數值，並讓頭盔（APK）經由這台電腦連到 Arduino。
    /// 按 Play 時會自動放開序列埠，換遊戲（ArduinoLink）接手，停止 Play 後再接回來。
    /// </summary>
    public class ArduinoWindow : EditorWindow
    {
        const string Menu = "ShadowDust/Arduino：接線與測試";
        const string WantKey = "ShadowDust.Arduino.Want", AirKey = "ShadowDust.Arduino.AirOk";
        const string PortKey = "ShadowDust.Arduino.Port", RelayKey = "ShadowDust.Arduino.Relay", OnlyKey = "ShadowDust.Arduino.Only";
        const string Fqbn = "arduino:avr:mega";

        static ArduinoBridge bridge;
        static readonly List<string> logs = new List<string>();
        static readonly ConcurrentQueue<string> toolOutput = new ConcurrentQueue<string>();
        static Process tool;
        static string toolName;
        static bool resumeAfterTool;

        static string RepoRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
        static string Sketch => Path.Combine(RepoRoot, "arduino", "shadow_rope");
        static string Guide => Path.Combine(RepoRoot, "arduino", "README.md");

        static bool Want
        {
            get => SessionState.GetBool(WantKey, false);
            set => SessionState.SetBool(WantKey, value);
        }

        static string Port
        {
            get => EditorPrefs.GetString(PortKey, "auto");
            set { EditorPrefs.SetString(PortKey, value); ArduinoLink.PreferredPort = value; }
        }

        [MenuItem(Menu, priority = 0)]
        public static void Open() => GetWindow<ArduinoWindow>("Arduino").minSize = new Vector2(430, 480);

        // ---------- 連線（視窗關掉也繼續，頭盔才不會斷） ----------

        [InitializeOnLoadMethod]
        static void Init()
        {
            ArduinoLink.PreferredPort = Port; // 按 Play 時遊戲用同一個埠
            EditorApplication.update += Tick;
            EditorApplication.quitting += Disconnect;
            AssemblyReloadEvents.beforeAssemblyReload += Disconnect;
            EditorApplication.playModeStateChanged += change =>
            {
                if (change == PlayModeStateChange.ExitingEditMode)
                {
                    if (tool != null) { EditorApplication.isPlaying = false; Log(toolName + "中，等它做完再按 Play"); return; }
                    Disconnect(); // 序列埠讓給遊戲
                }
                if (change == PlayModeStateChange.EnteredEditMode && Want) Connect();
            };
            ArduinoLink.EventReceived += e => { if (Application.isPlaying) Log("Arduino：EVENT:" + e); };
        }

        static void Connect()
        {
            if (bridge != null || tool != null) return;
            bridge = new ArduinoBridge { OnlyGame = EditorPrefs.GetString(OnlyKey, "") };
            bridge.Start(Port, EditorPrefs.GetBool(RelayKey, true));
        }

        static void Disconnect()
        {
            if (bridge == null) return;
            bridge.Stop();
            DrainLog();
            bridge = null;
        }

        static void DrainLog()
        {
            while (bridge != null && bridge.TryReadLog(out var line)) Log(line);
        }

        static void Log(string line)
        {
            logs.Add($"{DateTime.Now:HH:mm:ss}  {line}");
            if (logs.Count > 300) logs.RemoveRange(0, logs.Count - 300);
        }

        static double nextRepaint;
        static bool resumed;

        static void Tick()
        {
            if (!resumed && !EditorApplication.isCompiling)
            {
                resumed = true; // 重新編譯後接回來
                if (Want && !EditorApplication.isPlayingOrWillChangePlaymode) Connect();
            }
            DrainLog();
            while (toolOutput.TryDequeue(out var line)) Log(line);
            if (tool != null && tool.HasExited) ToolDone();
            if (EditorApplication.timeSinceStartup < nextRepaint) return;
            nextRepaint = EditorApplication.timeSinceStartup + 0.1;
            foreach (var w in Resources.FindObjectsOfTypeAll<ArduinoWindow>()) w.Repaint();
        }

        static void Send(string text)
        {
            if (Application.isPlaying) { ArduinoLink.SendText(text); Log("Unity → Arduino：" + text); }
            else bridge?.Send(text);
        }

        // ---------- 編譯、燒錄（arduino-cli，Arduino IDE 2 裡面就附了一個） ----------

        static string FindCli()
        {
            bool win = Application.platform == RuntimePlatform.WindowsEditor;
            var exe = win ? "arduino-cli.exe" : "arduino-cli";
            var paths = new List<string>();
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
                if (dir.Length > 0) paths.Add(dir.Trim('"') + "/" + exe);
            const string inIde = "resources/app/lib/backend/resources/";
            if (win)
            {
                paths.Add(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + "/Programs/Arduino IDE/" + inIde + exe);
                paths.Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + "/Arduino IDE/" + inIde + exe);
                paths.Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + "/Arduino CLI/" + exe);
            }
            else
            {
                paths.Add("/opt/homebrew/bin/" + exe);
                paths.Add("/usr/local/bin/" + exe);
                paths.Add("/Applications/Arduino IDE.app/Contents/Resources/app/lib/backend/resources/" + exe);
            }
            return paths.FirstOrDefault(File.Exists);
        }

        // Arduino IDE 2 放開發板和內附函式庫的地方
        static string ArduinoData => Application.platform == RuntimePlatform.WindowsEditor
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Arduino15")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Arduino15");
        // 沒有內附 Servo 時裝在這裡，不去動「文件」資料夾（macOS 會擋）
        static string OwnLibraries => Path.Combine(RepoRoot, "ShadowDust", "Library", "Arduino");

        /// <summary>編譯（加 options 可燒錄）。第一次用的電腦會先下載 Mega 支援和 Servo。</summary>
        static void Compile(string name, string options)
        {
            var steps = new List<string>();
            if (!Directory.Exists(Path.Combine(ArduinoData, "packages", "arduino", "hardware", "avr")))
            {
                steps.Add("core update-index");
                steps.Add("core install arduino:avr");
            }
            var servo = Path.Combine(ArduinoData, "libraries", "Servo");
            if (Directory.Exists(servo)) options += $" --library \"{servo}\"";
            else if (!Directory.Exists(Path.Combine(OwnLibraries, "libraries", "Servo"))) steps.Add("lib install Servo");
            steps.Add($"compile --no-color --fqbn {Fqbn}{options} \"{Sketch}\"");
            RunTool(name, steps.ToArray());
        }

        static readonly Queue<string> toolSteps = new Queue<string>();
        static string cli;

        static void RunTool(string name, params string[] steps)
        {
            if (tool != null) return;
            resumeAfterTool = bridge != null;
            Disconnect(); // 燒錄要用同一個序列埠
            toolName = name;
            toolSteps.Clear();
            foreach (var s in steps) toolSteps.Enqueue(s);
            EditorApplication.LockReloadAssemblies(); // 燒到一半不要重新編譯
            NextStep();
        }

        static void NextStep()
        {
            var args = toolSteps.Dequeue();
            Log($"{toolName}：arduino-cli {args}");
            var p = new Process
            {
                StartInfo = new ProcessStartInfo(cli, args)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,
                }
            };
            p.StartInfo.EnvironmentVariables["ARDUINO_DIRECTORIES_USER"] = OwnLibraries;
            p.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) toolOutput.Enqueue("  " + e.Data); };
            p.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) toolOutput.Enqueue("  " + e.Data); };
            try
            {
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                tool = p;
            }
            catch (Exception e)
            {
                Log($"{toolName}失敗：{e.Message}");
                FinishTool();
            }
        }

        static void ToolDone()
        {
            tool.WaitForExit(); // 等最後幾行輸出
            while (toolOutput.TryDequeue(out var line)) Log(line);
            int code = tool.ExitCode;
            tool.Dispose();
            tool = null;
            if (code == 0 && toolSteps.Count > 0) { NextStep(); return; }
            Log(code == 0 ? toolName + "完成" : $"{toolName}失敗（代碼 {code}），原因看前面幾行");
            FinishTool();
        }

        static void FinishTool()
        {
            tool = null;
            EditorApplication.UnlockReloadAssemblies();
            if (resumeAfterTool) Connect();
        }

        // ---------- 畫面 ----------

        Vector2 scroll, logScroll;
        string custom = "";
        bool showWiring, showTuning, showBurn = true;
        List<string> ports = new List<string>();
        double nextPorts;
        readonly Dictionary<string, int> tune = new Dictionary<string, int>();

        void OnEnable() => cli = FindCli();

        void OnGUI()
        {
            bool playing = Application.isPlaying;
            bool alive = playing ? ArduinoLink.Connected : bridge != null && bridge.Alive;
            if (Event.current.type == EventType.Layout && EditorApplication.timeSinceStartup > nextPorts)
            {
                nextPorts = EditorApplication.timeSinceStartup + 2;
                ports = ArduinoSerial.FindPorts("auto");
            }

            using (new EditorGUI.DisabledScope(!alive))
            {
                var old = GUI.backgroundColor;
                GUI.backgroundColor = new Color(1f, .45f, .4f);
                if (GUILayout.Button("全部停止、放鬆（e）", GUILayout.Height(32))) Send("e");
                GUI.backgroundColor = old;
            }

            scroll = EditorGUILayout.BeginScrollView(scroll);
            DrawConnection(playing);
            DrawChecks(playing, alive);
            DrawCommands(alive);
            DrawTuning(playing, alive);
            DrawBurn(playing);
            DrawWiring();
            EditorGUILayout.EndScrollView();
            DrawLog();
        }

        void DrawConnection(bool playing)
        {
            EditorGUILayout.LabelField("1. 連線", EditorStyles.boldLabel);
            if (playing)
            {
                EditorGUILayout.HelpBox("遊戲進行中，由遊戲連 Arduino：" + ArduinoLink.StatusText, MessageType.Info);
                return;
            }
            using (new EditorGUI.DisabledScope(bridge != null || tool != null))
            {
                var options = new List<string> { "auto" };
                options.AddRange(ports);
                if (!options.Contains(Port)) options.Add(Port);
                var labels = options.Select(o => o == "auto" ? "自動找" : o.Replace("/dev/", "")).ToArray(); // 選單裡「/」會變成子選單
                int at = options.IndexOf(Port), pick = EditorGUILayout.Popup("序列埠", at, labels);
                if (pick != at) Port = options[pick];
                bool relay = EditorPrefs.GetBool(RelayKey, true);
                bool relayNow = EditorGUILayout.Toggle(new GUIContent("讓頭盔也能連", "取代 tools/arduino_relay，頭盔和電腦要連同一個 Wi-Fi"), relay);
                if (relayNow != relay) EditorPrefs.SetBool(RelayKey, relayNow);
            }
            var only = EditorPrefs.GetString(OnlyKey, "");
            var onlyNow = EditorGUILayout.DelayedTextField(new GUIContent("只收這個頭盔 IP", "空白是全部都收。有別台也在連時填，免得別台觸發拉繩和打氣"), only).Trim();
            if (onlyNow != only)
            {
                EditorPrefs.SetString(OnlyKey, onlyNow);
                if (bridge != null) bridge.OnlyGame = onlyNow;
            }

            using (new EditorGUI.DisabledScope(tool != null))
            {
                if (bridge == null)
                {
                    if (GUILayout.Button("連線", GUILayout.Height(26))) { Want = true; Connect(); }
                }
                else if (GUILayout.Button("中斷連線", GUILayout.Height(26))) { Want = false; Disconnect(); }
            }
        }

        static void Check(bool? ok, string good, string bad)
        {
            var color = GUI.contentColor;
            GUI.contentColor = ok == null ? Color.gray : ok.Value ? new Color(.35f, .8f, .4f) : new Color(1f, .5f, .35f);
            EditorGUILayout.LabelField((ok == null ? "○ " : ok.Value ? "● " : "✕ ") + (ok == true ? good : bad), EditorStyles.wordWrappedLabel);
            GUI.contentColor = color;
        }

        static Dictionary<string, string> Parse(string line, char split, char equal)
        {
            var d = new Dictionary<string, string>();
            foreach (var part in line.Split(new[] { split }, StringSplitOptions.RemoveEmptyEntries))
            {
                int i = part.IndexOf(equal);
                if (i > 0) d[part.Substring(0, i).Trim()] = part.Substring(i + 1).Trim();
            }
            return d;
        }

        static float Number(Dictionary<string, string> d, string key) =>
            d.TryGetValue(key, out var s) && float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : -1f;

        void DrawChecks(bool playing, bool alive)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("2. 檢查", EditorStyles.boldLabel);
            if (!playing) Check(ports.Count > 0, "USB：找到 " + string.Join("、", ports), "USB：找不到 Arduino，換一條能傳資料的 USB 線");
            Check(alive ? true : bridge != null || playing ? false : (bool?)null, "Arduino 有在回報" + (bridge != null ? "（" + bridge.PortName + "）" : ""),
                bridge == null && !playing ? "還沒連線" : "沒收到回報：程式沒燒，或序列埠被別的程式佔住（看最下面的訊息）");

            var s = !playing && bridge != null ? Parse(bridge.Status, ',', ':') : new Dictionary<string, string>();
            float left = playing ? ArduinoLink.ShakeLeft : Number(s, "SL"), right = playing ? ArduinoLink.ShakeRight : Number(s, "SR");
            bool? L = alive ? left >= 0 : (bool?)null, R = alive ? right >= 0 : (bool?)null;
            Check(L, $"左手陀螺儀：{left:0.00} g（甩一下數字要變大）", "左手陀螺儀（0x68）" + (alive ? "沒回應：查 SDA 20、SCL 21、AD0 接 GND" : ""));
            Check(R, $"右手陀螺儀：{right:0.00} g（甩一下數字要變大）", "右手陀螺儀（0x69）" + (alive ? "沒回應：查 SDA 20、SCL 21、AD0 接 VCC" : ""));

            if (playing) { if (ArduinoLink.Binding) Check(true, $"束縛中，掙脫 {ArduinoLink.Struggle}%", ""); }
            else if (Number(s, "BIND") > 0) Check(true, $"束縛中，掙脫 {Number(s, "STRUGGLE"):0}%", "");

            if (!playing && bridge != null)
            {
                if (bridge.Settings.Length > 0)
                    Check(Number(Parse(bridge.Settings, ' ', '='), "AIR_READY") > 0, "氣泵：板子允許打氣", "氣泵：板子上的程式鎖住打氣，重燒 shadow_rope");
                if (bridge.Relaying)
                    Check(bridge.Games.Length > 0 ? true : (bool?)null, "頭盔：" + bridge.Games + " 已連上", "頭盔：還沒連上（同一個 Wi-Fi，打開遊戲就會自己連）");
            }
        }

        static void Buttons(params (string label, string command)[] items)
        {
            EditorGUILayout.BeginHorizontal();
            foreach (var (label, command) in items)
                if (GUILayout.Button($"{label}（{command}）", GUILayout.MinWidth(60))) Send(command);
            EditorGUILayout.EndHorizontal();
        }

        void DrawCommands(bool alive)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("3. 試拉繩和氣泵", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(!alive))
            {
                Buttons(("猛扯一下", "j"), ("慢慢收緊", "t"), ("收緊", "l"), ("放鬆", "r"));
                bool ok = SessionState.GetBool(AirKey, false);
                bool now = EditorGUILayout.ToggleLeft("氣囊是空的、放在桌上，沒有綁在人身上（勾了才能按下面這排）", ok);
                if (now != ok) SessionState.SetBool(AirKey, now);
                using (new EditorGUI.DisabledScope(!now))
                    Buttons(("只打氣", "p"), ("換關充氣", "n"), ("束縛：拉繩＋打氣", "b"), ("整套測試", "q"));
                Buttons(("停氣泵", "o"), ("束縛結束", "x"), ("換下一位", "z"), ("讀設定", "?"));
                EditorGUILayout.BeginHorizontal();
                custom = EditorGUILayout.TextField("自己打指令", custom);
                if (GUILayout.Button("送出", GUILayout.Width(60)) && custom.Trim().Length > 0)
                {
                    if (!now && custom.IndexOfAny(new[] { 'p', 'n', 'a', 'b', 'q' }) >= 0) Log("p、n、a、b、q 會打氣，先勾「氣囊是空的」再送");
                    else Send(custom.Trim());
                }
                EditorGUILayout.EndHorizontal();
            }
        }

        static readonly (string label, string letter, string key, float scale)[] Tunes =
        {
            ("轉速", "V", "SPEED", 1), ("收緊轉幾毫秒", "W", "WIND_MS", 1),
            ("左馬達停止值", "A", "L_STOP", 1), ("右馬達停止值", "B", "R_STOP", 1),
            ("甩手門檻，百分之一 g", "G", "SHAKE_THRESHOLD", 100), ("要甩幾下", "N", "SHAKE_NEEDED", 1),
        };

        void DrawTuning(bool playing, bool alive)
        {
            showTuning = EditorGUILayout.Foldout(showTuning, "調數值", true);
            if (!showTuning) return;
            if (playing) { EditorGUILayout.HelpBox("停止 Play 後再調。", MessageType.None); return; }
            EditorGUILayout.HelpBox("板子重開機就會回到原本的值。試出來的值要留著，就改 shadow_rope.ino 開頭的同名數字再燒一次。", MessageType.None);
            var set = bridge != null ? Parse(bridge.Settings, ' ', '=') : new Dictionary<string, string>();
            using (new EditorGUI.DisabledScope(!alive))
                foreach (var (label, letter, key, scale) in Tunes)
                {
                    float current = Number(set, key);
                    EditorGUILayout.BeginHorizontal();
                    if (!tune.TryGetValue(key, out int value)) value = current >= 0 ? Mathf.RoundToInt(current * scale) : 0;
                    int next = EditorGUILayout.IntField($"{label}（{letter}）", value);
                    if (next != value) tune[key] = next;
                    GUILayout.Label(current >= 0 ? "現在 " + Mathf.RoundToInt(current * scale) : "先按「讀設定」", GUILayout.Width(100));
                    using (new EditorGUI.DisabledScope(current < 0))
                        if (GUILayout.Button("套用", GUILayout.Width(50))) { GUI.FocusControl(null); Send(letter + next + "?"); tune.Remove(key); }
                    EditorGUILayout.EndHorizontal();
                }
        }

        void DrawBurn(bool playing)
        {
            showBurn = EditorGUILayout.Foldout(showBurn, "燒程式（新板子，或改過 shadow_rope.ino）", true);
            if (!showBurn) return;
            if (cli == null)
            {
                EditorGUILayout.HelpBox("這台電腦沒有 Arduino IDE 2。裝好後按「重新找」。", MessageType.Warning);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("下載 Arduino IDE")) Application.OpenURL("https://www.arduino.cc/en/software");
                if (GUILayout.Button("重新找")) cli = FindCli();
                EditorGUILayout.EndHorizontal();
                return;
            }
            if (!Directory.Exists(Sketch)) { EditorGUILayout.HelpBox("找不到 " + Sketch, MessageType.Warning); return; }
            if (tool != null) { EditorGUILayout.HelpBox(toolName + "中，不要拔 USB…", MessageType.Info); return; }
            using (new EditorGUI.DisabledScope(playing))
            {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("只編譯")) Compile("編譯", "");
                if (GUILayout.Button("打開 .ino")) EditorUtility.OpenWithDefaultApp(Path.Combine(Sketch, "shadow_rope.ino"));
                EditorGUILayout.EndHorizontal();
                var port = Port != "auto" ? Port : ports.Count == 1 ? ports[0] : null;
                using (new EditorGUI.DisabledScope(port == null))
                    if (GUILayout.Button(port != null ? "編譯並燒進 " + port.Replace("/dev/", "") : ports.Count == 0 ? "燒錄：先接上 Arduino" : "燒錄：接了不只一塊，先在上面選序列埠")
                        && EditorUtility.DisplayDialog("燒進 Arduino", $"{port} 上原本的程式會被 shadow_rope 蓋掉。\n\n先拔掉 12V（氣泵）和 6V（馬達）電源再燒。", "燒", "取消"))
                        Compile("燒錄", $" --upload -p {port}");
            }
        }

        void DrawWiring()
        {
            showWiring = EditorGUILayout.Foldout(showWiring, "接線（Arduino Mega 2560）", true);
            if (!showWiring) return;
            EditorGUILayout.HelpBox(
                "左馬達訊號 → 12\n右馬達訊號 → 13\n馬達電源 → 6V 變壓器\n" +
                "氣泵 MOS 模組訊號 → 10\n氣泵電源 → 12V 變壓器，經過 MOS 模組\n" +
                "陀螺儀 ×2：VCC → 5V，SDA → 20，SCL → 21\n左手 AD0 → GND，右手 AD0 → VCC\n" +
                "6V、12V 的負極和 Arduino 的 GND 全部接在一起\n\n選配，現在沒裝：洩氣電磁閥 MOS → 9，壓力感測器 → A0", MessageType.None);
            if (GUILayout.Button("打開完整說明")) EditorUtility.OpenWithDefaultApp(Guide);
        }

        void DrawLog()
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("訊息", EditorStyles.boldLabel);
            if (GUILayout.Button("複製", GUILayout.Width(50))) EditorGUIUtility.systemCopyBuffer = string.Join("\n", logs);
            if (GUILayout.Button("清除", GUILayout.Width(50))) logs.Clear();
            EditorGUILayout.EndHorizontal();
            logScroll = EditorGUILayout.BeginScrollView(logScroll, EditorStyles.helpBox, GUILayout.Height(130));
            // 新的在上面
            GUILayout.Label(string.Join("\n", logs.AsEnumerable().Reverse().Take(80)), EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.EndScrollView();
        }
    }
}
