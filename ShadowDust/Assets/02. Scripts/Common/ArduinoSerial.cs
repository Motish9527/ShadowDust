using System.Collections.Concurrent;
using System.Threading;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN || UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
using System;
using System.Collections.Generic;
using System.IO.Ports;
#endif
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
using Microsoft.Win32;
#endif

/// <summary>
/// Unity 在 Windows 上跑時（編輯器按 Play、Quest Link、Windows 執行檔）直接開 Arduino 的序列埠，
/// 做法跟 Unity_Arduino_Communication_Example 的 SerialManager 一樣用 System.IO.Ports.SerialPort，差別是：
/// - 在背景執行緒一次讀一整行（Arduino 每 0.1 秒送一行狀態），不在 Update 裡逐字讀，畫面不會卡；
/// - 沒接、被拔掉或被別的程式佔住時每 2 秒重試，不會丟例外；
/// - 自動找 USB 序列埠，跳過藍牙的虛擬 COM 埠。
/// Mac 上（編輯器、Mac 測試版）也一樣直接開 /dev/cu.usbmodem…。
/// 頭盔（Android）上沒有序列埠，這裡什麼都不做，ArduinoLink 改走電腦中繼。
/// 專案的 API Compatibility Level 要是 .NET Framework 才有 System.IO.Ports。
/// </summary>
public class ArduinoSerial
{
    readonly ConcurrentQueue<string> lines = new ConcurrentQueue<string>();
    readonly ConcurrentQueue<string> events = new ConcurrentQueue<string>();
    volatile bool open;
    volatile bool running;
    volatile string portName = "";

    public bool IsOpen => open;
    public string PortName => portName;

    /// <summary>Arduino 送來的一行（已去掉換行）。在主執行緒呼叫。</summary>
    public bool TryReadLine(out string line) => lines.TryDequeue(out line);

    /// <summary>連線狀態的說明（已接上、斷線、被佔住…），給 log 用。接上時是「已接上 COMx」。</summary>
    public bool TryReadEvent(out string note) => events.TryDequeue(out note);

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN || UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
    const int RetryMs = 2000;
    readonly object writeLock = new object();
    SerialPort port;
    Thread thread;
    string preferred;
    int baud;
    string lastProblem;

    public void Start(string preferredPort, int baudRate)
    {
        if (running) return;
        preferred = preferredPort;
        baud = baudRate;
        running = true;
        thread = new Thread(Loop) { IsBackground = true, Name = "ArduinoSerial" };
        thread.Start();
    }

    /// <summary>送 e（全部放鬆）後關閉序列埠。</summary>
    public void Stop()
    {
        if (!running) return;
        running = false;
        if (open) Write("e");
        Close();
        thread?.Join(1000);
    }

    public void Write(string text)
    {
        lock (writeLock)
        {
            if (!open || port == null) return;
            try { port.Write(text); }
            catch (Exception e) { events.Enqueue($"{portName} 寫入失敗：{e.Message}"); }
        }
    }

    void Loop()
    {
        while (running)
        {
            if (!open && !TryOpen())
            {
                Thread.Sleep(RetryMs);
                continue;
            }
            try
            {
                var line = port.ReadLine().Trim();
                if (line.Length > 0) lines.Enqueue(line);
            }
            catch (TimeoutException) { }
            catch (Exception e)
            {
                if (!running) return;
                events.Enqueue($"{portName} 斷線（{e.GetType().Name}），每 2 秒重試");
                Close();
                lastProblem = null;
            }
        }
        Close(); // Stop() 剛好碰上正在開埠時，開好的埠也要關掉，不然會一直佔住
    }

    bool TryOpen()
    {
        var candidates = FindPorts(preferred);
        if (candidates.Count == 0)
        {
            Report("找不到 Arduino 的 USB 序列埠（有插 USB 線嗎？），改等電腦中繼");
            return false;
        }
        foreach (var name in candidates)
        {
            try
            {
                var p = new SerialPort(name, baud)
                {
                    DtrEnable = true, // 跟中繼一樣：開埠時 Arduino 重開機，從 READY 開始
                    ReadTimeout = 500,
                    WriteTimeout = 500,
                    NewLine = "\n",
                };
                p.Open();
                lock (writeLock)
                {
                    port = p;
                    portName = name;
                    open = true;
                }
                lastProblem = null;
                events.Enqueue($"已接上 {name}（{baud}）");
                return true;
            }
            catch (Exception e) when (e is UnauthorizedAccessException || e.Message.IndexOf("busy", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Report($"{name} 被別的程式佔住（電腦中繼或 Arduino IDE 的序列埠監控視窗），改走電腦中繼");
            }
            catch (Exception e)
            {
                Report($"{name} 開不了：{e.Message}");
            }
        }
        return false;
    }

    /// <summary>同一個問題只記一次 log，不要每 2 秒洗一次。</summary>
    void Report(string problem)
    {
        if (problem == lastProblem) return;
        lastProblem = problem;
        events.Enqueue(problem);
    }

    void Close()
    {
        lock (writeLock)
        {
            open = false;
            try { port?.Close(); } catch (Exception) { }
            port = null;
        }
    }

    /// <summary>
    /// 要試的序列埠。指定了就只試那個；auto 時從登錄檔 HARDWARE\DEVICEMAP\SERIALCOMM 找，
    /// 那裡記著每個 COM 埠背後的裝置：\Device\USBSER000 是 Arduino Mega 這類 USB 序列埠，\Device\BthModem0 是藍牙，跳過。
    /// </summary>
    public static List<string> FindPorts(string preferred)
    {
        var result = new List<string>();
        if (!string.IsNullOrEmpty(preferred) && preferred != "auto")
        {
            result.Add(preferred);
            return result;
        }
#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
        // Mac：Arduino 原廠板是 cu.usbmodem…，副廠板（CH340、CP210x、FTDI）是 cu.wchusbserial…、cu.SLAB_USBtoUART、cu.usbserial…；
        // 藍牙和 debug-console 不列
        foreach (var pattern in new[] { "cu.usbmodem*", "cu.usbserial*", "cu.wchusbserial*", "cu.SLAB_USBtoUART*" })
        {
            try
            {
                var found = System.IO.Directory.GetFiles("/dev", pattern);
                Array.Sort(found, StringComparer.Ordinal);
                result.AddRange(found);
            }
            catch (Exception) { }
        }
        return result;
#else
        try
        {
            using (var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM"))
            {
                if (key != null)
                {
                    var usb = new List<string>();
                    var other = new List<string>();
                    foreach (var device in key.GetValueNames())
                    {
                        if (!(key.GetValue(device) is string com)) continue;
                        if (device.IndexOf("Bth", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        bool isUsb = device.IndexOf("USBSER", StringComparison.OrdinalIgnoreCase) >= 0 // Arduino 原廠板
                                  || device.IndexOf("VCP", StringComparison.OrdinalIgnoreCase) >= 0 // FTDI
                                  || device.IndexOf("Silab", StringComparison.OrdinalIgnoreCase) >= 0 // CP210x
                                  || device.IndexOf("CH34", StringComparison.OrdinalIgnoreCase) >= 0; // 副廠板
                        (isUsb ? usb : other).Add(com);
                    }
                    result.AddRange(usb);
                    result.AddRange(other);
                    return result;
                }
            }
        }
        catch (Exception) { }
        result.AddRange(SerialPort.GetPortNames()); // 讀不到登錄檔就全部試
        return result;
#endif
    }
#else
    // 頭盔（Android）：沒有可以直接開的序列埠
    public void Start(string preferredPort, int baudRate) { }
    public void Stop() { }
    public void Write(string text) { }
    public static System.Collections.Generic.List<string> FindPorts(string preferred) => new System.Collections.Generic.List<string>();
#endif
}
