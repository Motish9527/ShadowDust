r"""MediaPipe 手部辨識 → UDP 的封包格式與轉換（shadow_bridge.py 用 to_packet 送 3D 關節點）。

平常用 shadow_bridge.py 就好；這支也能單獨跑，只送 3D 關節點（在 PythonBridge 資料夾）：
    .venv/bin/python bridge.py                     # Windows 是 .venv\Scripts\python；跳出預覽視窗，按 q 結束
    ... bridge.py --camera clip.mp4                # 用影片檔代替鏡頭（測試用）
    ... bridge.py --record take.jsonl              # 邊送邊錄，之後可用 --replay 重播
    ... bridge.py --image hand.jpg --dump packet.json  # 單張圖測試，存下一包資料

每包 UDP 是一段 JSON：
    {"t": 時間, "aspect": 寬/高, "hands": [{"handedness": "Left", "score": 0.98,
      "image": [21×(x,y,z)], "world": [21×(x,y,z)]}]}
偵測用原始（沒鏡像）畫面，MediaPipe 1.2 在這種畫面上左右手標籤才對（實測：已知的右手渲染圖判成 Right，
翻轉後變 Left）。送出前把座標鏡像成自拍視角：image 的 x 改成 1-x、world 的 x 取負號，
所以封包裡 x 往右＝使用者的右邊。預覽視窗也顯示鏡像畫面，像照鏡子。
"""

import argparse
import json
import os
import socket
import sys
import time

import cv2
import mediapipe as mp
from mediapipe.tasks.python import BaseOptions
from mediapipe.tasks.python import vision

HERE = os.path.dirname(os.path.abspath(__file__))
MODEL = os.path.join(HERE, "models", "hand_landmarker.task")
MODEL_URL = "https://storage.googleapis.com/mediapipe-models/hand_landmarker/hand_landmarker/float16/latest/hand_landmarker.task"

CONNECTIONS = [(c.start, c.end) for c in vision.HandLandmarksConnections.HAND_CONNECTIONS]


def ensure_model():
    if os.path.exists(MODEL):
        return
    import urllib.request

    os.makedirs(os.path.dirname(MODEL), exist_ok=True)
    print(f"[bridge] 下載模型 {MODEL_URL}")
    urllib.request.urlretrieve(MODEL_URL, MODEL)


def make_landmarker(mode):
    ensure_model()
    opts = vision.HandLandmarkerOptions(
        base_options=BaseOptions(model_asset_path=MODEL),
        running_mode=mode,
        num_hands=2,
        min_hand_detection_confidence=0.5,
        min_hand_presence_confidence=0.5,
        min_tracking_confidence=0.5,
    )
    return vision.HandLandmarker.create_from_options(opts)


def to_packet(result, width, height):
    """result 來自原始畫面；輸出鏡像成自拍視角的座標。"""
    hands = []
    for lm, wl, hd in zip(result.hand_landmarks, result.hand_world_landmarks, result.handedness):
        hands.append(
            {
                "handedness": hd[0].category_name,
                "score": round(float(hd[0].score), 3),
                "image": [round(v, 5) for p in lm for v in (1.0 - p.x, p.y, p.z)],
                "world": [round(v, 5) for p in wl for v in (-p.x, p.y, p.z)],
            }
        )
    return {"t": time.time(), "aspect": width / height, "hands": hands}


def draw(frame, packet, fps):
    h, w = frame.shape[:2]
    for hand in packet["hands"]:
        pts = [(int(hand["image"][3 * i] * w), int(hand["image"][3 * i + 1] * h)) for i in range(21)]
        color = (80, 200, 255) if hand["handedness"] == "Left" else (120, 255, 120)
        for a, b in CONNECTIONS:
            cv2.line(frame, pts[a], pts[b], color, 2)
        for p in pts:
            cv2.circle(frame, p, 4, (255, 255, 255), -1)
        cv2.putText(frame, f"{hand['handedness']} {hand['score']:.2f}", (pts[0][0] - 30, pts[0][1] + 30),
                    cv2.FONT_HERSHEY_SIMPLEX, 0.7, color, 2)
    cv2.putText(frame, f"{fps:5.1f} fps  hands={len(packet['hands'])}  q=quit", (10, 30),
                cv2.FONT_HERSHEY_SIMPLEX, 0.8, (255, 255, 255), 2)


def run_camera(args, sock, addr):
    is_file = not str(args.camera).isdigit()
    cap = cv2.VideoCapture(args.camera if is_file else int(args.camera))
    if not cap.isOpened():
        sys.exit("[bridge] 打不開鏡頭。macOS 要在「系統設定 > 隱私權與安全性 > 相機」允許你用的終端機程式。")
    if not is_file:
        cap.set(cv2.CAP_PROP_FRAME_WIDTH, args.width)
        cap.set(cv2.CAP_PROP_FRAME_HEIGHT, args.height)
    landmarker = make_landmarker(vision.RunningMode.VIDEO)
    rec = open(args.record, "w") if args.record else None
    t0 = time.monotonic()
    last, fps = time.monotonic(), 0.0
    print(f"[bridge] 送到 udp://{addr[0]}:{addr[1]}，按 q 結束")
    try:
        while True:
            ok, frame = cap.read()
            if not ok:
                if is_file:
                    break  # 影片檔播完
                continue
            h, w = frame.shape[:2]
            image = mp.Image(image_format=mp.ImageFormat.SRGB, data=cv2.cvtColor(frame, cv2.COLOR_BGR2RGB))
            result = landmarker.detect_for_video(image, int((time.monotonic() - t0) * 1000))
            packet = to_packet(result, w, h)
            frame = cv2.flip(frame, 1)  # 預覽用鏡像畫面，跟封包座標一致
            sock.sendto(json.dumps(packet).encode(), addr)
            if rec:
                rec.write(json.dumps(packet) + "\n")
            now = time.monotonic()
            fps = 0.9 * fps + 0.1 / max(now - last, 1e-3)
            last = now
            if not args.no_window:
                draw(frame, packet, fps)
                cv2.imshow("MediaPipe -> Unity (q to quit)", frame)
                if cv2.waitKey(1) & 0xFF == ord("q"):
                    break
    finally:
        cap.release()
        cv2.destroyAllWindows()
        if rec:
            rec.close()


def run_replay(args, sock, addr):
    with open(args.replay) as f:
        packets = [json.loads(line) for line in f if line.strip()]
    if not packets:
        sys.exit("[bridge] 重播檔是空的")
    print(f"[bridge] 重播 {len(packets)} 包，{args.fps} fps 循環，Ctrl+C 結束")
    i = 0
    while True:
        p = dict(packets[i % len(packets)])
        p["t"] = time.time()
        sock.sendto(json.dumps(p).encode(), addr)
        i += 1
        if args.loops and i >= args.loops * len(packets):
            return
        time.sleep(1 / args.fps)


def run_image(args, sock, addr):
    frame = cv2.imread(args.image)
    if frame is None:
        sys.exit(f"[bridge] 讀不到圖 {args.image}")
    if args.selfie:
        frame = cv2.flip(frame, 1)  # 輸入本來就是鏡像畫面時，先轉回原始畫面
    h, w = frame.shape[:2]
    landmarker = make_landmarker(vision.RunningMode.IMAGE)
    image = mp.Image(image_format=mp.ImageFormat.SRGB, data=cv2.cvtColor(frame, cv2.COLOR_BGR2RGB))
    packet = to_packet(landmarker.detect(image), w, h)
    frame = cv2.flip(frame, 1)
    print(f"[bridge] {args.image}: {len(packet['hands'])} 隻手 {[x['handedness'] for x in packet['hands']]}")
    if args.dump:
        with open(args.dump, "w") as f:
            json.dump(packet, f)
    if args.annotate:
        draw(frame, packet, 0)
        cv2.imwrite(args.annotate, frame)
    sock.sendto(json.dumps(packet).encode(), addr)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--host", default="127.0.0.1")
    ap.add_argument("--port", type=int, default=5065)
    ap.add_argument("--camera", default="0", help="鏡頭編號，或影片檔路徑（測試用）")
    ap.add_argument("--width", type=int, default=1280)
    ap.add_argument("--height", type=int, default=720)
    ap.add_argument("--no-window", action="store_true", help="不開預覽視窗")
    ap.add_argument("--record", help="把送出的資料逐行存成 jsonl")
    ap.add_argument("--replay", help="重播 jsonl，不開鏡頭")
    ap.add_argument("--fps", type=float, default=30)
    ap.add_argument("--loops", type=int, default=0, help="重播幾輪，0 為無限")
    ap.add_argument("--image", help="單張圖片測試")
    ap.add_argument("--selfie", action="store_true", help="單張圖本身是鏡像的自拍畫面")
    ap.add_argument("--dump", help="--image 模式下把結果存成 json")
    ap.add_argument("--annotate", help="--image 模式下輸出畫上骨架的圖")
    args = ap.parse_args()

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    addr = (args.host, args.port)
    try:
        if args.replay:
            run_replay(args, sock, addr)
        elif args.image:
            run_image(args, sock, addr)
        else:
            run_camera(args, sock, addr)
    except KeyboardInterrupt:
        pass


if __name__ == "__main__":
    main()
