using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace ShadowDust.EditorTools
{
    /// <summary>
    /// 沒按 Play 時，Unity 編輯器跟 Arduino 的連線，同時當頭盔的中繼（跟 tools/arduino_relay.py 同一套協定）：
    ///   Arduino 的每一行 → 轉送到遊戲的 UDP 5071；遊戲送來的 "CMD:b" → 寫進序列埠。
    /// 全部在背景執行緒跑，Unity 視窗被蓋住或變慢時，頭盔也不會斷。不會自己送任何指令，只在關閉時送 e（全部放鬆）。
    /// </summary>
    public class ArduinoBridge
    {
        readonly ArduinoSerial serial = new ArduinoSerial();
        readonly ConcurrentQueue<string> log = new ConcurrentQueue<string>();
        readonly ConcurrentQueue<string> outbox = new ConcurrentQueue<string>();
        readonly Dictionary<string, DateTime> games = new Dictionary<string, DateTime>();
        readonly HashSet<string> blocked = new HashSet<string>();
        readonly HashSet<string> ignored = new HashSet<string>();
        Thread thread;
        UdpClient udp;
        volatile bool running;
        volatile string status = "";
        volatile string settings = "";
        volatile string gamesText = "";
        long lastLine;

        /// <summary>只收這個 IP 的遊戲，空白是全部都收。</summary>
        public volatile string OnlyGame = "";

        public bool Running => running;
        public bool PortOpen => serial.IsOpen;
        public string PortName => serial.PortName;
        /// <summary>最近 1.5 秒內收到 Arduino 的回報。</summary>
        public bool Alive => serial.IsOpen && DateTime.UtcNow.Ticks - Interlocked.Read(ref lastLine) < TimeSpan.TicksPerMillisecond * 1500;
        /// <summary>最新的一行 "SL:..,SR:..,BIND:..,STRUGGLE:.."。</summary>
        public string Status => status;
        /// <summary>最新的一行 "SET: ..."。</summary>
        public string Settings => settings;
        public bool Relaying => udp != null;
        public string Games => gamesText;
        public bool TryReadLog(out string line) => log.TryDequeue(out line);

        public void Start(string port, bool relay)
        {
            if (running) return;
            running = true;
            if (relay)
            {
                try
                {
                    udp = new UdpClient(new IPEndPoint(IPAddress.Any, ArduinoLink.RelayPort)) { EnableBroadcast = true };
                    udp.Client.Blocking = false;
                    if (Environment.OSVersion.Platform == PlatformID.Win32NT)
                        try { udp.Client.IOControl(-1744830452, new byte[] { 0, 0, 0, 0 }, null); } catch (Exception) { }
                }
                catch (SocketException)
                {
                    udp = null;
                    log.Enqueue("頭盔中繼沒開成：另一個中繼程式（arduino_relay）正在跑，先把那個視窗關掉再連線");
                }
            }
            serial.Start(port, ArduinoLink.Baud);
            thread = new Thread(Loop) { IsBackground = true, Name = "ArduinoBridge" };
            thread.Start();
        }

        /// <summary>送 e（全部放鬆）後放開序列埠和 UDP。</summary>
        public void Stop()
        {
            if (!running) return;
            running = false;
            thread?.Join(1000);
            serial.Stop();
            udp?.Close();
            udp = null;
        }

        public void Send(string text) => outbox.Enqueue(text);

        void Loop()
        {
            var nextBeacon = DateTime.MinValue;
            while (running)
            {
                while (serial.TryReadEvent(out var note)) log.Enqueue(note);
                while (serial.TryReadLine(out var line))
                {
                    Interlocked.Exchange(ref lastLine, DateTime.UtcNow.Ticks);
                    if (line.StartsWith("SL:")) status = line;
                    else
                    {
                        if (line.StartsWith("SET:")) settings = line;
                        log.Enqueue("Arduino：" + line);
                    }
                    SendGames(line);
                }
                while (outbox.TryDequeue(out var text)) Write(text, "Unity");
                if (udp != null)
                {
                    ReceiveGames();
                    if (DateTime.UtcNow >= nextBeacon)
                    {
                        nextBeacon = DateTime.UtcNow.AddSeconds(1);
                        var state = serial.IsOpen ? "RELAY:OK" : "RELAY:NOARDUINO";
                        // 指定了頭盔時不廣播，免得別台一直來連
                        if (OnlyGame.Length == 0) SendTo(state, IPAddress.Broadcast.ToString());
                        ForgetGames();
                        SendGames(state);
                    }
                }
                Thread.Sleep(5);
            }
        }

        void Write(string text, string source)
        {
            if (!serial.IsOpen) { log.Enqueue($"Arduino 沒接上，{source} 的指令 {text} 沒送出"); return; }
            serial.Write(text);
            if (text != "c" && text != "a") log.Enqueue($"{source} → Arduino：{text}"); // 充氣校準每 0.1 秒送的 c、第三關持續充氣每 0.5 秒送的 a，不記
        }

        void ReceiveGames()
        {
            while (true)
            {
                string text;
                var from = new IPEndPoint(IPAddress.Any, 0);
                try
                {
                    if (udp.Available == 0) return;
                    text = Encoding.UTF8.GetString(udp.Receive(ref from)).Trim();
                }
                catch (SocketException) { return; }
                var ip = from.Address.ToString();
                if (OnlyGame.Length > 0 && ip != OnlyGame)
                {
                    if (ignored.Add(ip)) log.Enqueue($"遊戲 {ip} 不是指定的頭盔，不理它");
                    continue;
                }
                if (!games.ContainsKey(ip)) log.Enqueue($"遊戲 {ip} 連上了");
                games[ip] = DateTime.UtcNow;
                gamesText = string.Join("、", games.Keys);
                if (text.StartsWith("CMD:")) Write(text.Substring(4), "遊戲 " + ip);
            }
        }

        void ForgetGames()
        {
            foreach (var ip in new List<string>(games.Keys))
            {
                if ((DateTime.UtcNow - games[ip]).TotalSeconds <= 5 && (OnlyGame.Length == 0 || ip == OnlyGame)) continue;
                games.Remove(ip);
                log.Enqueue($"遊戲 {ip} 離開了");
            }
            gamesText = string.Join("、", games.Keys);
        }

        void SendGames(string text)
        {
            if (udp == null) return;
            foreach (var ip in games.Keys) SendTo(text, ip);
        }

        void SendTo(string text, string ip)
        {
            var data = Encoding.UTF8.GetBytes(text);
            try
            {
                udp.Send(data, data.Length, new IPEndPoint(IPAddress.Parse(ip), ArduinoLink.GamePort));
                blocked.Remove(ip);
            }
            catch (SocketException e)
            {
                if (ip == IPAddress.Broadcast.ToString() || !blocked.Add(ip)) return;
                log.Enqueue($"傳不到遊戲 {ip}（{e.SocketErrorCode}）。Mac：系統設定 → 隱私權與安全性 → 區域網路，打開 Unity。Windows：防火牆允許 Unity");
            }
        }
    }
}
