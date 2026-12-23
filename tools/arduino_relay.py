#!/usr/bin/env python3
"""影子之名：Arduino 中繼（Mac／Windows／Linux 都能跑，跟 arduino_relay.ps1 同一套協定）

Arduino（Mega 2560）用 USB 接在這台電腦上，這個程式把序列埠轉成 UDP，讓頭盔（或編輯器）裡的遊戲收發。
  Arduino → 遊戲：每一行原文轉送到遊戲的 UDP 5071
  遊戲 → Arduino：遊戲送 "CMD:b" 到這台電腦的 UDP 5072，這裡把 b 寫進序列埠
  遊戲每秒送 "HELLO"，這裡就知道頭盔的 IP；這裡每秒也廣播 "RELAY:..."，讓頭盔找到這台電腦
視窗裡可以直接打指令再按 Enter 送給 Arduino（例如 b、e、q、?、A91），跟 Arduino IDE 的序列埠視窗一樣。
Ctrl+C 結束時會先送 e（全部解除）。

用法：python3 arduino_relay.py [序列埠]        例如 python3 arduino_relay.py /dev/cu.usbmodem11101
      Mac 上也可以直接雙擊 arduino_relay.command
需要 pyserial：python3 -m pip install pyserial
"""
import glob
import os
import queue
import signal
import socket
import sys
import threading
import time

try:
    import serial
    from serial.tools import list_ports
except ImportError:
    print("缺 pyserial，先執行：python3 -m pip install pyserial")
    sys.exit(1)

GAME_PORT = 5071
RELAY_PORT = 5072
BAUD = 115200


def find_port():
    """自動找 Arduino 的 USB 序列埠，跳過藍牙。找不到回傳 None（2 秒後再找）。"""
    if sys.platform == "darwin":
        names = []
        for pattern in ("cu.usbmodem*", "cu.usbserial*", "cu.wchusbserial*", "cu.SLAB_USBtoUART*"):
            names += sorted(glob.glob("/dev/" + pattern))
        return names[0] if names else None
    ports = [p for p in list_ports.comports() if "bluetooth" not in (p.description or "").lower()
             and "藍牙" not in (p.description or "")]
    for p in ports:
        text = f"{p.description} {p.manufacturer or ''}"
        if any(k in text for k in ("Arduino", "Mega", "CH340", "USB Serial", "USB-SERIAL")):
            return p.device
    return ports[0].device if len(ports) == 1 else (ports[0].device if ports else None)


def lock_port(ser):
    """Mac／Linux：pyserial 的 exclusive 只是 flock，擋不住 Unity；TIOCEXCL 才會讓別的程式開不了（busy）。"""
    if os.name == "posix":
        import fcntl
        import termios
        fcntl.ioctl(ser.fileno(), termios.TIOCEXCL)


def local_ips():
    ips = set()
    try:
        s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        s.connect(("10.255.255.255", 1))
        ips.add(s.getsockname()[0])
        s.close()
    except OSError:
        pass
    return ", ".join(sorted(ips)) or "（查不到，確認有連 Wi-Fi）"


def stop(*_):
    raise KeyboardInterrupt


def main():
    signal.signal(signal.SIGTERM, stop)  # 被關掉（不是 Ctrl+C）時也先送 e 再結束
    fixed_port = sys.argv[1] if len(sys.argv) > 1 else ""
    udp = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    udp.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    udp.setsockopt(socket.SOL_SOCKET, socket.SO_BROADCAST, 1)
    udp.bind(("", RELAY_PORT))
    udp.setblocking(False)

    clients = {}  # 遊戲的 IP → 最後一次收到封包的時間
    ser = None
    next_open = 0.0
    next_beacon = 0.0
    buf = b""
    typed = queue.Queue()

    def read_keyboard():
        for line in sys.stdin:
            typed.put(line.strip())

    if sys.stdin and sys.stdin.isatty():
        threading.Thread(target=read_keyboard, daemon=True).start()

    blocked = set()

    def send_game(text, ip):
        try:
            udp.sendto(text.encode("utf-8"), (ip, GAME_PORT))
        except OSError as e:
            # Mac 沒開「區域網路」權限時，傳到頭盔會一直失敗（Errno 65），遊戲那邊就顯示未連線
            if ip != "255.255.255.255" and ip not in blocked:
                blocked.add(ip)
                print(f"[中繼] 傳不到遊戲 {ip}：{e}。Mac 請到 系統設定 → 隱私權與安全性 → 區域網路，打開執行這個程式的 App", flush=True)
        else:
            blocked.discard(ip)

    def send_all(text):
        now = time.time()
        for ip in list(clients):
            if now - clients[ip] > 5:
                print(f"[中繼] 遊戲 {ip} 離開了", flush=True)
                del clients[ip]
                continue
            send_game(text, ip)

    def write_arduino(text, source):
        nonlocal ser
        if ser is None:
            print(f"[中繼] Arduino 沒接上，{source} 的指令 {text} 沒送出", flush=True)
            return
        try:
            ser.write(text.encode("utf-8"))
            if text not in ("c", "a"):  # 充氣校準每 0.1 秒送的 c、第三關持續充氣每 0.5 秒送的 a，不印
                print(f"[{source} → Arduino] {text}", flush=True)
        except (OSError, serial.SerialException) as e:
            print(f"[中繼] 寫入序列埠失敗：{e}", flush=True)

    print(f"影子之名 Arduino 中繼：遊戲收 UDP {GAME_PORT}，這裡收 UDP {RELAY_PORT}", flush=True)
    print(f"這台電腦的 IP：{local_ips()}（頭盔要連同一個 Wi-Fi）", flush=True)
    print("在這裡打指令再按 Enter 可以直接送給 Arduino，Ctrl+C 結束", flush=True)
    last_status = ""
    try:
        while True:
            now = time.time()

            # ---- 序列埠：沒開就每 2 秒試一次 ----
            if ser is None and now >= next_open:
                next_open = now + 2
                name = fixed_port or find_port()
                if name:
                    try:
                        # exclusive：佔住序列埠，Unity 編輯器就會改走中繼，不會兩邊搶著讀
                        ser = serial.Serial(name, BAUD, timeout=0, exclusive=True)
                        lock_port(ser)
                        ser.dtr = True  # Mega 會重開機，開機後印 EVENT:READY
                        buf = b""
                        print(f"[中繼] 已連上 Arduino（{name}，{BAUD}）", flush=True)
                    except (OSError, serial.SerialException) as e:
                        print(f"[中繼] 開不了 {name}：{e}（Arduino IDE 的序列埠視窗、Unity 要先關掉）", flush=True)
                        ser = None

            # ---- Arduino → 遊戲 ----
            if ser is not None:
                try:
                    chunk = ser.read(4096)
                    if chunk:
                        buf += chunk
                except (OSError, serial.SerialException) as e:
                    print(f"[中繼] Arduino 斷線了：{e}", flush=True)
                    try:
                        ser.close()
                    except Exception:
                        pass
                    ser = None
                while b"\n" in buf:
                    raw, buf = buf.split(b"\n", 1)
                    line = raw.decode("utf-8", "replace").strip()
                    if not line:
                        continue
                    send_all(line)
                    if line.startswith("SL:"):
                        if line != last_status and sys.stdout.isatty():
                            last_status = line
                            sys.stdout.write(f"\x1b]0;Arduino 中繼 {line} 遊戲 {len(clients)} 個\x07")
                            sys.stdout.flush()
                    else:
                        print(f"[Arduino] {line}", flush=True)

            # ---- 遊戲 → Arduino ----
            while True:
                try:
                    data, (ip, _) = udp.recvfrom(2048)
                except (BlockingIOError, OSError):
                    break
                text = data.decode("utf-8", "replace").strip()
                if ip not in clients:
                    print(f"[中繼] 遊戲 {ip} 連上了", flush=True)
                clients[ip] = time.time()
                if text.startswith("CMD:"):
                    write_arduino(text[4:], f"遊戲 {ip}")

            # ---- 每秒：讓遊戲知道這台電腦在哪、Arduino 有沒有接上 ----
            if now >= next_beacon:
                next_beacon = now + 1
                state = "RELAY:OK" if ser is not None else "RELAY:NOARDUINO"
                send_game(state, "255.255.255.255")
                send_all(state)

            # ---- 鍵盤：打字再按 Enter 送給 Arduino ----
            while not typed.empty():
                text = typed.get()
                if text:
                    write_arduino(text, "鍵盤")

            time.sleep(0.005)
    except KeyboardInterrupt:
        pass
    finally:
        if ser is not None:
            try:
                ser.write(b"e")
                time.sleep(0.1)
                ser.close()
            except Exception:
                pass
            print("\n[中繼] 已送 e（全部解除）並關閉序列埠", flush=True)
        udp.close()


if __name__ == "__main__":
    main()
