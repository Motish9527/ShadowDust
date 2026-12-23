using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 跟 Arduino（影子之名：伺服拉繩、氣囊、陀螺儀）溝通。Arduino 用 USB 接在電腦上，有兩種接法：
///
/// 1. 用 Quest Link 玩（Unity 在電腦上跑：編輯器按 Play 或 Windows 執行檔）：
///    直接開 Arduino 的序列埠（115200），跟 Unity_Arduino_Communication_Example 一樣，不用開中繼。
///    預設自動找 USB 序列埠（跳過藍牙），要指定就在執行檔加 -arduinoport COM5，或改 PreferredPort。
/// 2. 頭盔單機玩（APK）：頭盔碰不到電腦的序列埠，改由電腦跑 tools/arduino_relay.bat（Mac：tools/arduino_relay.command）轉成 UDP：
///      遊戲 → 電腦：UDP 5072，"HELLO"（每秒一次，讓電腦知道頭盔在哪）、"CMD:b"（送給 Arduino 的字母）
///      電腦 → 遊戲：UDP 5071，"RELAY:..."（電腦的狀態）、Arduino 的每一行原文
///    在電腦上跑時如果中繼已經佔住序列埠，也會自動改走中繼。
///
/// 不需要放進場景：遊戲一開始就自動建立，換場景也不會消失。沒接 Arduino 時，送出的指令直接丟掉，遊戲照常進行。
/// 回到主選單時自動送 e（全部解除）和 z（換下一位玩家，充氣總量歸零）。
/// 進正式關卡（TransitAirScenes）時送 n：換關充氣 10 秒，額度跟束縛分開算。
/// 在 Level003（HoldAirScene）裡每 0.5 秒送一次 a：Arduino 持續充氣，只有掙脫後停 5 秒；停送 1.5 秒 Arduino 就停泵。
/// </summary>
public class ArduinoLink : MonoBehaviour
{
    public const int GamePort = 5071;
    public const int RelayPort = 5072;
    const string MainMenuScene = "00. MainMenu";

    /// <summary>進這些場景時送 n（換關充氣）。</summary>
    static readonly string[] TransitAirScenes = { "Level001", "Level002", "Level003" };

    /// <summary>在這個場景裡持續送 a（持續充氣）。</summary>
    const string HoldAirScene = "Level003";
    const float HoldAirInterval = 0.5f;

    static ArduinoLink instance;

    /// <summary>Arduino 回報的事件，不含 "EVENT:"，例如 READY、ESCAPE、TIMEOUT、AIRFULL。在主執行緒呼叫。</summary>
    public static event Action<string> EventReceived;

    /// <summary>最近 1.5 秒內收到 Arduino 的回報（每 0.1 秒一行），表示 Arduino 有接上而且在動。</summary>
    public static bool Connected => instance != null && Time.unscaledTime - instance.lastArduinoLine < 1.5f;

    /// <summary>電腦上的中繼有回應（Arduino 不一定有接）。</summary>
    public static bool RelayFound => instance != null && instance.relay != null;

    /// <summary>給設定面板看的連線狀態。</summary>
    public static string StatusText => Connected ? "Arduino 已連上" : RelayFound || SerialOpen ? "Arduino 沒訊號" : "Arduino 未連線";

    /// <summary>Unity 自己開著 Arduino 的序列埠（用 Link 在電腦上玩時）。</summary>
    public static bool SerialOpen => instance != null && instance.serial.IsOpen;

    /// <summary>直接接序列埠時優先用哪個埠；"auto" 是自動找 USB 序列埠。執行檔可用 -arduinoport COM5 覆寫。</summary>
    public static string PreferredPort = "auto";
    public const int Baud = 115200;

    public static float ShakeLeft { get; private set; }
    public static float ShakeRight { get; private set; }
    public static bool Binding { get; private set; }
    /// <summary>掙脫進度 0–100。</summary>
    public static int Struggle { get; private set; }

    /// <summary>Arduino 目前的 WIND_MS（從全鬆到全緊轉幾毫秒），從 "SET:" 那行讀到；還沒讀到時是程式預設的 5000。</summary>
    public static int WindMs { get; private set; } = 5000;

    const string NoAirKey = "ArduinoNoAir2"; // 預設改成會充氣時換了名字，頭盔裡以前存的「不充氣」不會留下來

    /// <summary>
    /// 不充氣（預設關，也就是會充氣）：b 同時管充氣和束縛拉繩，打開後只有 Arduino 回報氣泵鎖住（PumpLocked）時才送，這時只會拉繩。
    /// 氣泵沒鎖、或還不知道有沒有鎖時，任何地方送的 b 都擋下。
    /// 右下角設定可以切換，會存起來。打開時如果正在束縛，馬上送 e 解除。
    /// </summary>
    public static bool NoAir
    {
        get => PlayerPrefs.GetInt(NoAirKey, 0) != 0;
        set
        {
            PlayerPrefs.SetInt(NoAirKey, value ? 1 : 0);
            PlayerPrefs.Save();
            Debug.Log("[ArduinoLink] " + (value ? "不充氣" : "會充氣"));
            if (value && Binding && !PumpLocked) Send('e');
        }
    }

    /// <summary>Arduino 在 "SET:" 裡回報 AIR_READY=0：板子上的程式鎖住氣泵，任何指令都不會打氣。重開機或斷線後要重新確認。</summary>
    public static bool PumpLocked { get; private set; }

    /// <summary>可以送 b（束縛拉繩）：允許充氣，或確定氣泵鎖住、只會拉繩。</summary>
    public static bool CanBind => !NoAir || PumpLocked;

    /// <summary>氣泵正在打氣（Arduino 每 0.1 秒回報的 PUMP:1）。</summary>
    public static bool Pumping { get; private set; }

    /// <summary>這次充氣校準累積打了幾毫秒：Arduino 停泵時回報的 EVENT:CAL=，z 或重開機後歸零。</summary>
    public static int CalUsedMs { get; private set; }

    /// <summary>板子上的程式支援充氣校準（SET: 裡有 AIR_CAL=）。舊版程式沒有，要重燒 shadow_rope。</summary>
    public static bool CalSupported { get; private set; }

    const string AirCalKey = "ArduinoAirCalMs";

    /// <summary>
    /// 這位玩家校準好的充氣時間（毫秒，0＝沒校準）。Arduino 收到 K 之後，束縛（b）期間一直打氣，這位玩家累積不超過這麼久。
    /// 會存起來；Arduino 重開機後從 SET: 的 AIR_CAL= 發現不一樣，自動再送一次 K。
    /// </summary>
    public static int AirCalMs
    {
        get => Mathf.Max(0, PlayerPrefs.GetInt(AirCalKey, 0));
        set
        {
            value = Mathf.Max(0, value);
            PlayerPrefs.SetInt(AirCalKey, value);
            PlayerPrefs.Save();
            Debug.Log($"[ArduinoLink] 充氣時間 {value} 毫秒" + (value == 0 ? "（沒校準）" : ""));
            SendText("K" + value);
        }
    }

    /// <summary>送一個指令字母給 Arduino（例如 'b' 束縛開始）。中繼不在時直接丟掉。</summary>
    public static void Send(char command) => SendText(command.ToString());

    /// <summary>送一串指令給 Arduino，例如 "W100l"。中繼不在時直接丟掉。quiet：不記 log（充氣校準每 0.1 秒送的 c）。</summary>
    public static void SendText(string commands, bool quiet = false)
    {
        if (instance == null || string.IsNullOrEmpty(commands)) return;
        if (commands.IndexOf('b') >= 0 && !CanBind)
        {
            Debug.Log($"[ArduinoLink] 不充氣：擋下 {commands} 裡的 b");
            commands = commands.Replace("b", "");
            if (commands.Length == 0) return;
        }
        if (instance.serial.IsOpen)
        {
            if (!quiet) Debug.Log($"[ArduinoLink] 送出 {commands}（{instance.serial.PortName}）");
            instance.serial.Write(commands);
        }
        else if (instance.relay != null)
        {
            if (!quiet) Debug.Log($"[ArduinoLink] 送出 {commands}（中繼）");
            instance.SendRaw("CMD:" + commands, instance.relay);
        }
        else
        {
            if (!quiet) Debug.Log($"[ArduinoLink] 沒接上 Arduino（序列埠和中繼都沒有），指令 {commands} 沒送出");
            return;
        }
        // 照送出的指令推算拉繩現在是不是在「全鬆」位置（Arduino 不會回報 level）
        for (int i = 0; i < commands.Length; i++)
        {
            char c = commands[i];
            if (c == 'l' || c == 't' || c == 'b') Loose = false;
            else if (c == 'r' || c == 'x' || c == 'e' || c == 's' || c == 'j') Loose = true;
        }
    }

    /// <summary>
    /// 拉繩在「全鬆」位置：遊戲送過 l、t、b 之後是 false，送過 r、x、e、s、j，
    /// 或 Arduino 重開機（READY）、掙脫（ESCAPE、TIMEOUT）之後是 true。只算遊戲送的指令，中繼視窗打的不算。
    /// </summary>
    public static bool Loose { get; private set; } = true;

    /// <summary>這段時間內不從 "SET:" 更新 WindMs：微調拉力時會暫時改 WIND_MS，不能當成真正的設定。</summary>
    public static void IgnoreSettingsFor(float seconds)
    {
        if (instance != null) instance.ignoreSettingsUntil = Time.unscaledTime + seconds;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Create()
    {
        if (instance != null) return;
        var go = new GameObject("Arduino Link");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<ArduinoLink>();
    }

    UdpClient udp;
    Thread thread;
    volatile bool running;
    readonly ConcurrentQueue<(string text, IPEndPoint from)> inbox = new ConcurrentQueue<(string, IPEndPoint)>();
    IPEndPoint relay;
    float lastArduinoLine = -999f;
    float lastRelayPacket = -999f;
    float nextHello;
    float ignoreSettingsUntil;
    bool gotSettings;
    float nextAskSettings;
    float nextCalSync;
    float nextHoldAir;
    bool holdingAir;
    readonly ArduinoSerial serial = new ArduinoSerial();
    bool greetSerial;

    void Awake()
    {
        var args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "-arduinoport") PreferredPort = args[i + 1];
        serial.Start(PreferredPort, Baud);

        try
        {
            udp = new UdpClient();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, GamePort));
            udp.EnableBroadcast = true;
            // Windows：送到沒人在聽的位址後，下一次 Receive 會丟例外（SIO_UDP_CONNRESET）。Android 沒有這個選項
            try { udp.Client.IOControl(-1744830452, new byte[] { 0, 0, 0, 0 }, null); } catch (Exception) { }
            running = true;
            thread = new Thread(Receive) { IsBackground = true, Name = "ArduinoLink" };
            thread.Start();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[ArduinoLink] 開不了 UDP {GamePort}，不接 Arduino：{e.Message}");
            udp = null;
        }
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        serial.Stop(); // 關掉前送 e 放鬆
        running = false;
        udp?.Close();
        udp = null;
        if (instance == this) instance = null;
    }

    void OnApplicationQuit()
    {
        Send('e'); // 關遊戲時一定放鬆、停氣泵
    }

    void OnApplicationPause(bool paused)
    {
        if (paused) Send('e'); // 拿下頭盔或按 Meta 鍵離開時也放鬆
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (Array.IndexOf(TransitAirScenes, scene.name) >= 0)
        {
            // 換關充氣：額度跟束縛分開算，Arduino 自己管上限；設定成「不充氣」時不送
            if (NoAir) Debug.Log($"[ArduinoLink] 不充氣：進 {scene.name} 不送換關充氣 n");
            else Send('n');
            return;
        }
        if (scene.name != MainMenuScene) return;
        Send('e');
        Send('z');
    }

    void Receive()
    {
        var any = new IPEndPoint(IPAddress.Any, 0);
        while (running)
        {
            try
            {
                var data = udp.Receive(ref any);
                inbox.Enqueue((Encoding.UTF8.GetString(data), any));
            }
            catch (SocketException) { if (!running) return; }
            catch (ObjectDisposedException) { return; }
        }
    }

    void Update()
    {
        UpdateHoldAir();

        while (serial.TryReadEvent(out var note))
        {
            Debug.Log("[ArduinoLink] " + note);
            if (note.StartsWith("已接上")) greetSerial = true;
        }
        while (serial.TryReadLine(out var line))
        {
            Handle(line);
            // 開序列埠會讓 Arduino 重開機，開機期間送的字會掉：等它開始回報再補送主選單的 e、z
            if (greetSerial)
            {
                greetSerial = false;
                if (SceneManager.GetActiveScene().name == MainMenuScene)
                {
                    Send('e');
                    Send('z');
                }
            }
        }

        if (udp == null) return;

        while (inbox.TryDequeue(out var packet))
        {
            bool found = relay == null;
            relay = new IPEndPoint(packet.from.Address, RelayPort);
            if (found)
            {
                Debug.Log("[ArduinoLink] 找到電腦中繼 " + packet.from.Address);
                // 遊戲一開就在主選單，那時還沒找到中繼，e、z 沒送出去：現在補送
                if (SceneManager.GetActiveScene().name == MainMenuScene)
                {
                    Send('e');
                    Send('z');
                }
            }
            lastRelayPacket = Time.unscaledTime;
            foreach (var line in packet.text.Split('\n'))
                Handle(line.Trim());
        }

        if (relay != null && Time.unscaledTime - lastRelayPacket > 5f)
        {
            Debug.Log("[ArduinoLink] 電腦中繼沒有回應，重新尋找");
            relay = null;
        }
        if (Time.unscaledTime - lastArduinoLine > 5f) ForgetSettings(); // 斷線後可能換了一塊板子

        if (Time.unscaledTime >= nextHello)
        {
            nextHello = Time.unscaledTime + 1f;
            if (relay != null) SendRaw("HELLO", relay);
            else
            {
                // 還不知道電腦在哪：對整個區網和本機喊一聲，中繼收到會回覆
                SendRaw("HELLO", new IPEndPoint(IPAddress.Broadcast, RelayPort));
                SendRaw("HELLO", new IPEndPoint(IPAddress.Loopback, RelayPort));
            }
        }
    }

    /// <summary>在 Level003 裡每 0.5 秒送一次 a，讓 Arduino 持續充氣；離開或設定成不充氣時停送，Arduino 1.5 秒後自己停泵。</summary>
    void UpdateHoldAir()
    {
        bool hold = !NoAir && SceneManager.GetActiveScene().name == HoldAirScene;
        if (hold != holdingAir)
        {
            holdingAir = hold;
            Debug.Log(hold ? "[ArduinoLink] 第三關：開始持續充氣（每 0.5 秒送 a）" : "[ArduinoLink] 停止持續充氣（不再送 a）");
            nextHoldAir = 0f;
        }
        if (!hold || Time.unscaledTime < nextHoldAir) return;
        nextHoldAir = Time.unscaledTime + HoldAirInterval;
        SendText("a", quiet: true);
    }

    void ForgetSettings()
    {
        PumpLocked = false;
        CalSupported = false;
        Pumping = false;
        gotSettings = false;
        nextAskSettings = 0f;
    }

    void Handle(string line)
    {
        if (line.Length == 0) return;

        if (line.StartsWith("RELAY:"))
            return; // 中繼的心跳，只用來知道它在哪

        if (line.StartsWith("EVENT:"))
        {
            lastArduinoLine = Time.unscaledTime;
            var name = line.Substring(6);
            Debug.Log("[ArduinoLink] Arduino 事件 " + name);
            if (name == "READY" || name == "ESCAPE" || name == "TIMEOUT") Loose = true;
            if (name == "READY") { ForgetSettings(); CalUsedMs = 0; } // 重開機後設定回到程式裡的數字，再問一次
            if (name.StartsWith("CAL="))
                CalUsedMs = Mathf.Max(0, ParseInt(name, 4));
            EventReceived?.Invoke(name);
            return;
        }

        if (line.StartsWith("SET:"))
        {
            lastArduinoLine = Time.unscaledTime;
            gotSettings = true;
            PumpLocked = line.Contains(" AIR_READY=0");
            int cal = line.IndexOf(" AIR_CAL=");
            CalSupported = cal >= 0;
            if (CalSupported)
            {
                int used = line.IndexOf(" CAL_USED=");
                if (used >= 0) CalUsedMs = Mathf.Max(0, ParseInt(line, used + 10));
                // Arduino 重開機或換了板子，K 回到 0：把存著的充氣時間再送一次（送 K 後它會再回一行 SET:，一樣就不再送；最多 3 秒送一次）
                if (ParseInt(line, cal + 9) != AirCalMs && Time.unscaledTime >= nextCalSync)
                {
                    nextCalSync = Time.unscaledTime + 3f;
                    SendText("K" + AirCalMs);
                }
            }
            int at = line.IndexOf("WIND_MS=");
            if (at >= 0 && Time.unscaledTime >= ignoreSettingsUntil)
            {
                int end = at + 8;
                while (end < line.Length && char.IsDigit(line[end])) end++;
                if (int.TryParse(line.Substring(at + 8, end - at - 8), out int wind) && wind > 0)
                    WindMs = wind;
            }
            Debug.Log("[ArduinoLink] Arduino：" + line);
            return;
        }

        if (line.StartsWith("SL:"))
        {
            lastArduinoLine = Time.unscaledTime;
            if (!gotSettings && Time.unscaledTime >= nextAskSettings)
            {
                nextAskSettings = Time.unscaledTime + 3f;
                SendText("?"); // 一接上就問設定，知道 WIND_MS 是多少、氣泵有沒有鎖住；沒收到就 3 秒後再問
            }
            foreach (var part in line.Split(','))
            {
                int colon = part.IndexOf(':');
                if (colon < 0) continue;
                var key = part.Substring(0, colon);
                var value = part.Substring(colon + 1);
                switch (key)
                {
                    case "SL": ShakeLeft = ParseFloat(value); break;
                    case "SR": ShakeRight = ParseFloat(value); break;
                    case "BIND": Binding = value == "1"; break;
                    case "STRUGGLE": Struggle = (int)ParseFloat(value); break;
                    case "PUMP": Pumping = value == "1"; break;
                }
            }
            return;
        }

        lastArduinoLine = Time.unscaledTime;
        Debug.Log("[ArduinoLink] Arduino：" + line); // DEMO:、SET: 等其他訊息
    }

    /// <summary>從 start 開始讀連續的數字；沒有數字時是 -1。</summary>
    static int ParseInt(string s, int start)
    {
        int end = start;
        while (end < s.Length && char.IsDigit(s[end])) end++;
        return end > start && int.TryParse(s.Substring(start, end - start), out int v) ? v : -1;
    }

    static float ParseFloat(string s) =>
        float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0f;

    void SendRaw(string text, IPEndPoint to)
    {
        if (udp == null) return;
        try
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            udp.Send(bytes, bytes.Length, to);
        }
        catch (Exception) { } // 沒有網路時不影響遊戲
    }
}
