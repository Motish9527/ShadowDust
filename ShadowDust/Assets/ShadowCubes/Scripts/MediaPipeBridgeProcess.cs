using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ShadowDust.ShadowCubes
{
    /// <summary>
    /// 由 Unity 啟動與關閉手部追蹤（PythonBridge/shadow_bridge.py），不開 Python 視窗。
    /// 進 Play 自動開鏡頭、離開 Play 自動關；C 鍵手動開關。
    /// 關的方式是關掉 Python 的 stdin，Python 會自己收工並放掉鏡頭；2 秒沒結束才強制結束。
    /// Unity 當掉時 stdin 也會斷，鏡頭不會一直開著。
    /// Windows 用 zip 裡附的 PythonBridge/python_win（免安裝）；Mac 要先用 setup_mac.sh 裝好 .venv。
    /// 第一次由 Unity 開鏡頭時，系統會問能不能用相機，要按允許。
    /// </summary>
    public class MediaPipeBridgeProcess : MonoBehaviour
    {
        [Tooltip("資料夾、鏡頭、埠號都在設定檔的「手部追蹤（Python）」")]
        public ShadowCubesSettings settings;

        public bool IsRunning => _proc != null && !_proc.HasExited;
        public string Status { get; private set; } = "未啟動";

        Process _proc;
        bool autoStart;
        string bridgeDir, camera, extraArgs;
        readonly Queue<string> _lines = new Queue<string>();
        readonly object _lock = new object();

        void Awake()
        {
            autoStart = settings.autoStartBridge;
            camera = settings.camera;
            extraArgs = settings.extraBridgeArgs;
            var args = Environment.GetCommandLineArgs();
            foreach (var a in args)
                if (a == "-nobridge" || a == "-shadow3dtest") autoStart = false;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-bridgedir") bridgeDir = args[i + 1];
                if (args[i] == "-bridgecamera") camera = args[i + 1];   // 測試用：影片檔代替鏡頭
                if (args[i] == "-bridgeextra") extraArgs = args[i + 1];
            }
        }

        void Start()
        {
            if (autoStart) StartBridge();
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.C))
            {
                if (IsRunning) StopBridge();
                else StartBridge();
            }
            lock (_lock)
            {
                while (_lines.Count > 0)
                {
                    var line = _lines.Dequeue();
                    if (line.Contains("[shadow]")) Status = line.Replace("[shadow]", "").Trim();
                    Debug.Log("[MediaPipe] " + line);
                }
            }
            if (_proc != null && _proc.HasExited)
            {
                Status = _proc.ExitCode == 0 ? "已關閉" : $"異常結束（{_proc.ExitCode}），看 Console 的 [MediaPipe] 訊息";
                _proc.Dispose();
                _proc = null;
            }
        }

        public void StartBridge()
        {
            if (IsRunning) return;
            var dir = ResolveDir();
            bool windows = Application.platform == RuntimePlatform.WindowsEditor || Application.platform == RuntimePlatform.WindowsPlayer;
            // Windows 先用 zip 裡附的免安裝 Python（python_win），沒有才找自己裝的 .venv
            var python = windows ? Path.Combine(dir, "python_win", "python.exe") : Path.Combine(dir, ".venv", "bin", "python");
            if (windows && !File.Exists(python)) python = Path.Combine(dir, ".venv", "Scripts", "python.exe");
            if (!File.Exists(python))
            {
                Status = $"找不到 {python}，先執行 PythonBridge 裡的 {(windows ? "setup_windows.bat" : "setup_mac.sh")}";
                Debug.LogError("[MediaPipe] " + Status);
                return;
            }
            var psi = new ProcessStartInfo
            {
                FileName = python,
                Arguments = $"shadow_bridge.py --no-window --quit-on-stdin-eof --camera \"{camera}\" " +
                            $"--port {settings.silhouettePort} --hand3d-port {settings.handPort} --preview-port {settings.previewPort} {extraArgs}",
                WorkingDirectory = dir,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            // Mac：從 Dock 開的 Unity 沒有 Homebrew 的 PATH，Python 找不到 ffmpeg 會開不了鏡頭
            if (!windows)
            {
                var path = Environment.GetEnvironmentVariable("PATH") ?? "";
                psi.EnvironmentVariables["PATH"] = "/opt/homebrew/bin:/usr/local/bin:" + path;
            }
            psi.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            try
            {
                _proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
                _proc.OutputDataReceived += (_, e) => Enqueue(e.Data);
                _proc.ErrorDataReceived += (_, e) => Enqueue(e.Data);
                _proc.Start();
                _proc.BeginOutputReadLine();
                _proc.BeginErrorReadLine();
                Status = "啟動中…";
                Debug.Log($"[MediaPipe] 啟動 pid {_proc.Id}：{psi.FileName} {psi.Arguments}");
            }
            catch (Exception e)
            {
                Status = "啟動失敗：" + e.Message;
                Debug.LogError("[MediaPipe] " + Status);
                _proc = null;
            }
        }

        public void StopBridge()
        {
            if (_proc == null) return;
            try
            {
                if (!_proc.HasExited)
                {
                    _proc.StandardInput.Close();
                    if (!_proc.WaitForExit(2000))
                    {
                        Debug.LogWarning("[MediaPipe] 2 秒沒結束，強制關閉");
                        _proc.Kill();
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[MediaPipe] 關閉時出錯：" + e.Message);
            }
            _proc.Dispose();
            _proc = null;
            Status = "已關閉";
        }

        void OnDisable() => StopBridge();
        void OnApplicationQuit() => StopBridge();

        void Enqueue(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            // MediaPipe／TFLite 的初始化雜訊不轉進 Console
            if (line.StartsWith("W0000") || line.StartsWith("I0000") || line.StartsWith("INFO: Created TensorFlow")) return;
            lock (_lock) _lines.Enqueue(line);
        }

        /// <summary>命令列 -bridgedir 優先；否則用設定檔的資料夾，相對路徑以 Unity 專案資料夾（Assets 的上一層）為起點。</summary>
        string ResolveDir()
        {
            if (!string.IsNullOrEmpty(bridgeDir) && Directory.Exists(bridgeDir)) return bridgeDir;
            var projectDir = Path.GetDirectoryName(Application.dataPath);
            return Path.GetFullPath(Path.Combine(projectDir, settings.pythonBridgeFolder));
        }
    }
}
