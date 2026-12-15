r"""手部追蹤：鏡頭 → MediaPipe 關節點與手部去背 → UDP，給 Unity 的 ShadowCubes 場景。

平常不用手動跑：Unity 進 Play 會自己啟動（參數 --no-window --quit-on-stdin-eof，
Unity 關掉 stdin 就收工，Unity 當掉也不會留著鏡頭）。要單獨測試時，在 PythonBridge 資料夾：
    Windows：.venv\Scripts\python shadow_bridge.py              # 跳出預覽視窗，按 q 結束
    Mac：    .venv/bin/python shadow_bridge.py
    ... --camera 1                  # 換第 1 支鏡頭（預設 auto：Mac 內建鏡頭、Windows 第 0 支）
    ... --camera clip.mp4 --loop    # 用影片檔代替鏡頭（測試用）
    ... --matte landmarks           # 換去背方法（auto / seg / skin / landmarks）
    ... --record take.jsonl         # 邊送邊錄；--replay take.jsonl 不開鏡頭重播

送出三種資料：
    UDP 5065（--hand3d-port）：21 個 3D 關節點（bridge.py 的格式），Unity 的 MediaPipeHandSource 用來驅動 3D 手；--record3d 另存。
    UDP 5067（--port）：手的剪影遮罩與輪廓（格式見下面），剪影模式（V 鍵）用。
    TCP 5069（--preview-port）：預覽畫面 JPEG，顯示在 Unity 右下角。

去背流程（每一幀）：
    1. HandLandmarker 找出 21 個關節點，決定手的範圍（關節凸包往外擴，加上一小段前臂）。
    2. 在範圍內抓出手的像素：
       seg：MediaPipe 多類別人像分割的「身體皮膚」類別。
       skin：從手掌關節點附近取樣膚色，用 Lab 色彩空間的距離判斷。
       landmarks：不看像素，直接用關節點畫出手形（最穩，但形狀是推算的）。
       auto：用 skin，面積跟 landmarks 手形差太多就退到 landmarks。
       （seg 在近拍的手上很差，見 shadow_test/out 的評估，所以 auto 不用它。）
    3. 輸出低解析度遮罩（每像素 1 bit）給 Unity 畫影子，另外輸出簡化輪廓給 Unity 做 PolygonCollider2D。

每包 UDP 是一段 JSON（座標都已鏡像成自拍視角，x 往右＝使用者的右邊，y 往下，0 到 1）：
    {"t": 時間, "aspect": 寬/高, "mw": 遮罩寬, "mh": 遮罩高,
     "mask": 遮罩逐列由上到下、每像素 1 bit（np.packbits，第一個像素在最高位元）再 base64,
     "contours": [x0,y0,x1,y1,...], "contourLens": [每條輪廓的點數],
     "hands": [{"handedness", "score", "palm": [x,y], "pinchPt": [x,y], "pinch", "fist", "size", "lm": [21×(x,y)]}],
     "matte": 實際用的去背方法}
macOS 預設 UDP 單包上限 9216 bytes（sysctl net.inet.udp.maxdgram），超過就自動降遮罩解析度、加大輪廓簡化。
"""

import argparse
import base64
import json
import os
import socket
import subprocess
import sys
import threading
import time

import cv2
import mediapipe as mp
import numpy as np
from mediapipe.tasks.python import BaseOptions
from mediapipe.tasks.python import vision

from bridge import to_packet as hand3d_packet

HERE = os.path.dirname(os.path.abspath(__file__))
HAND_MODEL = os.path.join(HERE, "models", "hand_landmarker.task")
HAND_URL = "https://storage.googleapis.com/mediapipe-models/hand_landmarker/hand_landmarker/float16/latest/hand_landmarker.task"
SEG_MODEL = os.path.join(HERE, "models", "selfie_multiclass_256x256.tflite")
SEG_URL = "https://storage.googleapis.com/mediapipe-models/image_segmenter/selfie_multiclass_256x256/float32/latest/selfie_multiclass_256x256.tflite"
BODY_SKIN = 2  # selfie_multiclass：0 背景、1 頭髮、2 身體皮膚、3 臉部皮膚、4 衣服、5 其他

MAX_PACKET = 9000
PALM = [0, 1, 5, 9, 13, 17]
FINGERS = [[1, 2, 3, 4], [5, 6, 7, 8], [9, 10, 11, 12], [13, 14, 15, 16], [17, 18, 19, 20]]
# 手指粗細，以「手腕到中指根部」的長度為 1
FINGER_WIDTH = [0.26, 0.21, 0.22, 0.2, 0.17]


def ensure(path, url):
    if os.path.exists(path):
        return
    import urllib.request

    os.makedirs(os.path.dirname(path), exist_ok=True)
    print(f"[shadow] 下載模型 {url}")
    urllib.request.urlretrieve(url, path)


def make_landmarker(mode):
    ensure(HAND_MODEL, HAND_URL)
    opts = vision.HandLandmarkerOptions(
        base_options=BaseOptions(model_asset_path=HAND_MODEL),
        running_mode=mode,
        num_hands=2,
        min_hand_detection_confidence=0.5,
        min_hand_presence_confidence=0.5,
        min_tracking_confidence=0.5,
    )
    return vision.HandLandmarker.create_from_options(opts)


def make_segmenter(mode):
    ensure(SEG_MODEL, SEG_URL)
    opts = vision.ImageSegmenterOptions(
        base_options=BaseOptions(model_asset_path=SEG_MODEL),
        running_mode=mode,
        output_confidence_masks=True,
        output_category_mask=False,
    )
    return vision.ImageSegmenter.create_from_options(opts)


# ---------- 幾何 ----------

def hand_points(lm, w, h):
    return np.array([[p.x * w, p.y * h] for p in lm], dtype=np.float32)


def hand_size(pts):
    return float(np.linalg.norm(pts[9] - pts[0])) + 1e-3


def forearm_quad(pts, size, length=1.1, width=0.42):
    """從手腕往手臂方向延伸的一段四邊形，讓影子不會在手腕處斷掉。"""
    d = pts[0] - pts[9]
    d /= np.linalg.norm(d) + 1e-6
    n = np.array([-d[1], d[0]])
    w0 = width * size
    a = pts[0] + n * w0 * 1.05
    b = pts[0] - n * w0 * 1.05
    c = b + d * length * size - n * w0 * 0.1
    e = a + d * length * size + n * w0 * 0.1
    return np.array([a, b, c, e], dtype=np.int32)


def roi_mask(pts, shape):
    """手的範圍：關節凸包往外擴，加前臂。抓像素只在這裡面抓。"""
    size = hand_size(pts)
    m = np.zeros(shape[:2], np.uint8)
    hull = cv2.convexHull(pts.astype(np.int32))
    cv2.fillConvexPoly(m, hull, 255)
    # 用粗邊框代替大核膨脹（效果相同：凸包往外擴 k/2），整張畫面做膨脹一幀要 25 ms
    k = max(3, int(size * 0.32))
    cv2.polylines(m, [hull], True, 255, thickness=k, lineType=cv2.LINE_8)
    cv2.fillConvexPoly(m, forearm_quad(pts, size, length=1.2, width=0.55), 255)
    return m


def landmark_silhouette(pts, shape):
    """不看像素，直接用關節點畫手形。"""
    size = hand_size(pts)
    m = np.zeros(shape[:2], np.uint8)
    cv2.fillPoly(m, [cv2.convexHull(pts[PALM].astype(np.int32))], 255)
    for chain, wfrac in zip(FINGERS, FINGER_WIDTH):
        t = max(2, int(size * wfrac))
        seq = [0] + chain if chain[0] == 1 else chain
        for a, b in zip(seq[:-1], seq[1:]):
            cv2.line(m, tuple(pts[a].astype(int)), tuple(pts[b].astype(int)), 255, t, cv2.LINE_AA)
        tip = pts[chain[-1]].astype(int)
        cv2.circle(m, tuple(tip), t // 2, 255, -1, cv2.LINE_AA)
    cv2.fillConvexPoly(m, forearm_quad(pts, size), 255)
    return (m > 127).astype(np.uint8) * 255


def keep_touching(mask, pts):
    """只留碰到關節點的連通區塊，去掉範圍內其他零碎的誤判。"""
    n, labels = cv2.connectedComponents(mask)
    if n <= 1:
        return mask
    hw = mask.shape[1] - 1, mask.shape[0] - 1
    keep = set()
    for p in pts:
        x, y = int(min(max(p[0], 0), hw[0])), int(min(max(p[1], 0), hw[1]))
        if labels[y, x] > 0:
            keep.add(labels[y, x])
    if not keep:
        return mask
    return np.isin(labels, list(keep)).astype(np.uint8) * 255


def clean(mask, size):
    k = max(3, int(size * 0.06)) | 1
    el = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (k, k))
    mask = cv2.morphologyEx(mask, cv2.MORPH_OPEN, el)
    mask = cv2.morphologyEx(mask, cv2.MORPH_CLOSE, el)
    return mask


def skin_matte(frame_bgr, pts, roi):
    """從手掌與指根取樣膚色（Lab 的 a、b），在範圍內用馬氏距離判斷。"""
    lab = cv2.cvtColor(frame_bgr, cv2.COLOR_BGR2LAB).astype(np.float32)
    h, w = lab.shape[:2]
    size = hand_size(pts)
    samples = []
    r = max(2, int(size * 0.05))
    centers = [pts[[0, 5, 17]].mean(0), pts[[0, 9]].mean(0), pts[[5, 9, 13, 17]].mean(0)]
    centers += [(pts[a] + pts[b]) / 2 for a, b in [(5, 6), (9, 10), (13, 14), (17, 18), (2, 3)]]
    for c in centers:
        x, y = int(c[0]), int(c[1])
        if r <= x < w - r and r <= y < h - r:
            samples.append(lab[y - r:y + r, x - r:x + r, 1:].reshape(-1, 2))
    if not samples:
        return np.zeros((h, w), np.uint8)
    s = np.concatenate(samples)
    mu = np.median(s, 0)
    cov = np.cov((s - mu).T) + np.eye(2) * 6.0
    inv = np.linalg.inv(cov)
    d = lab[..., 1:] - mu
    m2 = np.einsum("...i,ij,...j->...", d, inv, d)
    mask = ((m2 < 9.0) & (roi > 0)).astype(np.uint8) * 255
    return mask


def fuse_with_landmarks(mask, ref, size):
    """膚色只在關節手形外圍一圈內才算數（擋掉溢到背景的部分），手形核心一定算（補掉反光或陰影造成的洞）。"""
    grow = max(3, int(size * 0.16)) | 1
    shrink = max(3, int(size * 0.07)) | 1
    near = cv2.dilate(ref, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (grow, grow)))
    core = cv2.erode(ref, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (shrink, shrink)))
    return cv2.bitwise_or(cv2.bitwise_and(mask, near), core)


def seg_matte(conf_skin, roi):
    return ((conf_skin > 0.5) & (roi > 0)).astype(np.uint8) * 255


def build_matte(frame_bgr, result, conf_skin, method):
    """回傳（原始畫面座標的遮罩, 實際用的方法, 每隻手的關節點）。"""
    h, w = frame_bgr.shape[:2]
    total = np.zeros((h, w), np.uint8)
    used = []
    all_pts = []
    for lm in result.hand_landmarks:
        pts = hand_points(lm, w, h)
        all_pts.append(pts)
        size = hand_size(pts)
        roi_full = roi_mask(pts, frame_bgr.shape)
        # 之後只在手的外框範圍內運算
        bx, by, bw, bh = cv2.boundingRect(roi_full)
        if bw == 0 or bh == 0:
            continue
        crop = frame_bgr[by:by + bh, bx:bx + bw]
        roi = roi_full[by:by + bh, bx:bx + bw]
        pts_c = pts - np.array([bx, by], np.float32)
        ref = landmark_silhouette(pts_c, crop.shape)
        ref_area = float((ref > 0).sum()) + 1.0

        def ok(m):
            return m is not None and 0.55 < (m > 0).sum() / ref_area < 1.8

        chosen, name = None, "landmarks"
        order = {"auto": ["skin"], "seg": ["seg"], "skin": ["skin"], "landmarks": []}[method]
        for cand in order:
            if cand == "seg" and conf_skin is not None:
                m = keep_touching(clean(seg_matte(conf_skin[by:by + bh, bx:bx + bw], roi), size), pts_c)
            elif cand == "skin":
                m = keep_touching(clean(skin_matte(crop, pts_c, roi), size), pts_c)
                m = fuse_with_landmarks(m, ref, size)
            else:
                continue
            if ok(m) or method != "auto":
                chosen, name = m, cand
                break
        if chosen is None:
            chosen = ref
        sub = total[by:by + bh, bx:bx + bw]
        np.bitwise_or(sub, chosen, out=sub)
        used.append(name)
    return total, used, all_pts


# ---------- 手勢 ----------

def gestures(pts):
    size = hand_size(pts)
    pinch_d = np.linalg.norm(pts[4] - pts[8]) / size
    pinch = float(np.clip((0.55 - pinch_d) / 0.35, 0, 1))
    ratios = []
    for tip, mcp in [(8, 5), (12, 9), (16, 13), (20, 17)]:
        ratios.append(np.linalg.norm(pts[tip] - pts[0]) / (np.linalg.norm(pts[mcp] - pts[0]) + 1e-3))
    fist = float(np.clip((1.75 - np.mean(ratios)) / 0.6, 0, 1))
    return pinch, fist


# ---------- 封包 ----------

def encode(mask_raw, result, all_pts, used, w, h, mask_w, eps):
    """原始畫面座標 → 鏡像的自拍視角，打包成 JSON。"""
    mask = cv2.flip(mask_raw, 1)
    mh = max(8, int(round(mask_w * h / w)))
    small = cv2.resize(mask, (mask_w, mh), interpolation=cv2.INTER_AREA)
    bits = np.packbits((small > 127).reshape(-1))  # 由上到下逐列，第一個像素在最高位元

    contours, _ = cv2.findContours(mask, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    flat, lens = [], []
    diag = float(np.hypot(w, h))
    for c in sorted(contours, key=cv2.contourArea, reverse=True)[:4]:
        if cv2.contourArea(c) < (0.004 * diag) ** 2 * 4:
            continue
        a = cv2.approxPolyDP(c, eps * diag, True).reshape(-1, 2)
        if len(a) < 3:
            continue
        lens.append(int(len(a)))
        for x, y in a:
            flat += [round(x / w, 4), round(y / h, 4)]

    hands = []
    for lm, hd, pts, name in zip(result.hand_landmarks, result.handedness, all_pts, used):
        pinch, fist = gestures(pts)
        mir = pts.copy()
        mir[:, 0] = w - mir[:, 0]
        norm = mir / np.array([w, h], np.float32)
        palm = norm[PALM].mean(0)
        pinch_pt = (norm[4] + norm[8]) / 2
        hands.append({
            "handedness": hd[0].category_name,
            "score": round(float(hd[0].score), 3),
            "palm": [round(float(v), 4) for v in palm],
            "pinchPt": [round(float(v), 4) for v in pinch_pt],
            "pinch": round(pinch, 3),
            "fist": round(fist, 3),
            "size": round(hand_size(pts) / h, 4),
            "lm": [round(float(v), 4) for v in norm.reshape(-1)],
        })
    return {
        "t": time.time(),
        "aspect": w / h,
        "mw": mask_w,
        "mh": mh,
        "mask": base64.b64encode(bits.tobytes()).decode(),
        "contours": flat,
        "contourLens": lens,
        "hands": hands,
        "matte": "+".join(used),
    }


def pack(mask_raw, result, all_pts, used, w, h, mask_w):
    """塞不進 UDP 上限就降解析度、加大簡化。"""
    eps = 0.0035
    while True:
        packet = encode(mask_raw, result, all_pts, used, w, h, mask_w, eps)
        data = json.dumps(packet, separators=(",", ":")).encode()
        if len(data) <= MAX_PACKET or mask_w <= 48:
            return packet, data
        mask_w = int(mask_w * 0.8)
        eps *= 1.3


# ---------- 預覽 ----------

def draw_preview(frame_bgr, mask_raw, all_pts, packet, fps):
    view = frame_bgr.copy()
    tint = np.zeros_like(view)
    tint[:] = (40, 20, 10)
    sel = mask_raw > 0
    view[sel] = (view[sel] * 0.35 + tint[sel] * 0.65).astype(np.uint8)
    for pts in all_pts:
        for p in pts:
            cv2.circle(view, tuple(p.astype(int)), 3, (255, 255, 255), -1)
    view = cv2.flip(view, 1)
    h, w = view.shape[:2]
    i = 0
    for n in packet["contourLens"]:
        poly = np.array(packet["contours"][i:i + 2 * n]).reshape(-1, 2) * [w, h]
        cv2.polylines(view, [poly.astype(np.int32)], True, (0, 255, 255), 2)
        i += 2 * n
    for hand in packet["hands"]:
        px, py = int(hand["pinchPt"][0] * w), int(hand["pinchPt"][1] * h)
        grab = max(hand["pinch"], hand["fist"])
        cv2.circle(view, (px, py), 10, (0, 0, 255) if grab > 0.7 else (0, 200, 0), 3)
        cv2.putText(view, f"pinch {hand['pinch']:.2f} fist {hand['fist']:.2f}", (px + 14, py),
                    cv2.FONT_HERSHEY_SIMPLEX, 0.6, (255, 255, 255), 2)
    cv2.putText(view, f"{fps:5.1f} fps  matte={packet['matte'] or '-'}  q=quit", (10, 30),
                cv2.FONT_HERSHEY_SIMPLEX, 0.8, (255, 255, 255), 2)
    return view


# ---------- 主迴圈 ----------

class Matter:
    """把 landmarker 與 segmenter 包在一起，方便 eval 腳本重用。"""

    def __init__(self, method, mode=vision.RunningMode.VIDEO):
        self.method = method
        self.mode = mode
        self.landmarker = make_landmarker(mode)
        self.segmenter = make_segmenter(mode) if method == "seg" else None

    def process(self, frame_bgr, ts_ms=0):
        image = mp.Image(image_format=mp.ImageFormat.SRGB, data=cv2.cvtColor(frame_bgr, cv2.COLOR_BGR2RGB))
        if self.mode == vision.RunningMode.VIDEO:
            result = self.landmarker.detect_for_video(image, ts_ms)
        else:
            result = self.landmarker.detect(image)
        conf = None
        if self.segmenter is not None and result.hand_landmarks:
            seg = (self.segmenter.segment_for_video(image, ts_ms) if self.mode == vision.RunningMode.VIDEO
                   else self.segmenter.segment(image))
            conf = np.squeeze(seg.confidence_masks[BODY_SKIN].numpy_view()).astype(np.float32)
            if conf.shape[:2] != frame_bgr.shape[:2]:
                conf = cv2.resize(conf, (frame_bgr.shape[1], frame_bgr.shape[0]))
        mask, used, pts = build_matte(frame_bgr, result, conf, self.method)
        return mask, used, pts, result


def list_avf_cameras():
    """用 ffmpeg 列出 macOS 鏡頭名稱。"""
    out = subprocess.run(["ffmpeg", "-hide_banner", "-f", "avfoundation", "-list_devices", "true", "-i", ""],
                         capture_output=True, text=True).stderr
    names, video = [], False
    for line in out.splitlines():
        if "video devices" in line:
            video = True
        elif "audio devices" in line:
            break
        elif video and "] [" in line:
            names.append(line.split("] ", 2)[-1].split("] ", 1)[-1].strip())
    return names


def pick_builtin_camera():
    # OpenCV 的鏡頭編號會隨 iPhone 接續互通相機連線與否改變，所以內建鏡頭用名稱找
    names = list_avf_cameras()
    for n in names:
        if ("MacBook" in n or "FaceTime" in n or "Built-in" in n) and "Desk View" not in n:
            return n
    sys.exit(f"[shadow] 找不到內建鏡頭，現有鏡頭：{names}。用 --camera \"名稱\" 指定。")


class PreviewSender:
    """預覽畫面用 TCP 傳給 Unity：每張是 4 bytes 長度（big-endian）＋ JPEG。

    UDP 單包在 macOS 上限 9216 bytes 放不下一張畫面，所以用 TCP。Unity 沒在聽就每秒重連一次；
    送不出去（Unity 讀太慢）就丟掉這張，不讓預覽拖慢主迴圈。
    """

    def __init__(self, port, width=480, quality=60, fps=15):
        self.addr = ("127.0.0.1", port)
        self.width, self.quality, self.interval = width, quality, 1.0 / fps
        self.sock, self.next_try, self.last_sent = None, 0.0, 0.0

    def send(self, view):
        now = time.monotonic()
        if now - self.last_sent < self.interval:
            return
        if self.sock is None:
            if now < self.next_try:
                return
            self.next_try = now + 1.0
            try:
                s = socket.create_connection(self.addr, timeout=0.2)
                s.setblocking(False)
                self.sock = s
            except OSError:
                return
        h, w = view.shape[:2]
        small = cv2.resize(view, (self.width, int(h * self.width / w)), interpolation=cv2.INTER_AREA)
        ok, jpg = cv2.imencode(".jpg", small, [cv2.IMWRITE_JPEG_QUALITY, self.quality])
        if not ok:
            return
        data = len(jpg).to_bytes(4, "big") + jpg.tobytes()
        try:
            n = self.sock.send(data)
            if n < len(data):
                # 只送出一半會讓串流錯位，乾脆斷線重連
                self.close()
                return
            self.last_sent = now
        except BlockingIOError:
            pass
        except OSError:
            self.close()

    def close(self):
        if self.sock is not None:
            try:
                self.sock.close()
            except OSError:
                pass
        self.sock = None


def watch_stdin(stop):
    """stdin 讀到 EOF（Unity 關掉管線或 Unity 不見了）就通知主迴圈收工。"""
    def run():
        try:
            while sys.stdin.readline():
                pass
        except (OSError, ValueError):
            pass
        stop.set()
    threading.Thread(target=run, daemon=True).start()


class FFmpegCamera:
    """用 ffmpeg 依名稱開 macOS 鏡頭，介面跟 cv2.VideoCapture 的 read/release 一樣。

    背景執行緒一直讀管線、只留最新一張；處理慢時舊畫面直接丟掉，延遲不會越積越大。
    """

    def __init__(self, name, width, height, fps=30):
        self.w, self.h = width, height
        self.proc = subprocess.Popen(
            ["ffmpeg", "-hide_banner", "-loglevel", "error", "-fflags", "nobuffer",
             "-f", "avfoundation", "-framerate", str(fps), "-video_size", f"{width}x{height}",
             "-pixel_format", "nv12", "-i", f"{name}:none", "-f", "rawvideo", "-pix_fmt", "bgr24", "-"],
            stdout=subprocess.PIPE, bufsize=0)
        self.cond = threading.Condition()
        self.frame, self.seq, self.taken, self.dropped = None, 0, 0, 0
        self.alive = True
        threading.Thread(target=self._pump, daemon=True).start()

    def _pump(self):
        n = self.w * self.h * 3
        while True:
            buf = bytearray(n)
            view, got = memoryview(buf), 0
            while got < n:
                k = self.proc.stdout.readinto(view[got:])
                if not k:
                    with self.cond:
                        self.alive = False
                        self.cond.notify_all()
                    return
                got += k
            with self.cond:
                if self.seq > self.taken:
                    self.dropped += 1
                self.frame = np.frombuffer(buf, np.uint8).reshape(self.h, self.w, 3)
                self.seq += 1
                self.cond.notify_all()

    def isOpened(self):
        return self.proc.poll() is None

    def read(self):
        with self.cond:
            self.cond.wait_for(lambda: self.seq > self.taken or not self.alive, timeout=1.0)
            if self.seq <= self.taken:
                return False, None
            self.taken = self.seq
            return True, self.frame

    def set(self, *_):
        return False

    def get(self, *_):
        return 0

    def release(self):
        self.proc.terminate()
        self.proc.wait()


class LatestFrameCamera:
    """包住 cv2.VideoCapture（Windows 或用編號開的鏡頭）：背景執行緒一直讀，只留最新一張。

    跟 FFmpegCamera 一樣，處理慢時舊畫面直接丟掉，延遲不會越積越大。
    """

    def __init__(self, cap):
        self.cap = cap
        self.cond = threading.Condition()
        self.frame, self.seq, self.taken, self.dropped = None, 0, 0, 0
        self.alive = cap.isOpened()
        if self.alive:
            threading.Thread(target=self._pump, daemon=True).start()

    def _pump(self):
        while True:
            ok, frame = self.cap.read()
            with self.cond:
                if not ok:
                    self.alive = False
                    self.cond.notify_all()
                    return
                if self.seq > self.taken:
                    self.dropped += 1
                self.frame = frame
                self.seq += 1
                self.cond.notify_all()

    def isOpened(self):
        return self.alive

    def read(self):
        with self.cond:
            self.cond.wait_for(lambda: self.seq > self.taken or not self.alive, timeout=1.0)
            if self.seq <= self.taken:
                return False, None
            self.taken = self.seq
            return True, self.frame

    def set(self, *_):
        return False

    def get(self, *_):
        return 0

    def release(self):
        self.cap.release()


def open_opencv_camera(index, width, height):
    """用編號開鏡頭。Windows 用 DirectShow（開得快、可以設解析度），其他平台用預設後端。"""
    win = sys.platform == "win32"
    backend = cv2.CAP_DSHOW if win else cv2.CAP_ANY

    def configure(cap, mjpg):
        cap.set(cv2.CAP_PROP_FRAME_WIDTH, width)
        cap.set(cv2.CAP_PROP_FRAME_HEIGHT, height)
        if mjpg:
            # 未壓縮的 720p 常被 USB 頻寬限制在 10 fps，改要 MJPG。
            # 一定要在解析度之後設：先設的話，改解析度時會被換回 YUY2（實測）
            cap.set(cv2.CAP_PROP_FPS, 30)
            cap.set(cv2.CAP_PROP_FOURCC, cv2.VideoWriter_fourcc(*"MJPG"))
        cap.set(cv2.CAP_PROP_BUFFERSIZE, 1)

    cap = cv2.VideoCapture(index, backend)
    if cap.isOpened():
        configure(cap, win)
        if win and not any(cap.read()[0] for _ in range(10)):
            print("[shadow] 鏡頭不接受 MJPG，改用預設格式")
            cap.release()
            cap = cv2.VideoCapture(index, backend)
            if cap.isOpened():
                configure(cap, False)
    if cap.isOpened():
        code = int(cap.get(cv2.CAP_PROP_FOURCC))
        name = "".join(chr(code >> 8 * i & 0xFF) for i in range(4))
        name = name if name.isascii() and name.isprintable() else str(code)
        print(f"[shadow] 鏡頭格式 {name}，{cap.get(cv2.CAP_PROP_FRAME_WIDTH):.0f}x{cap.get(cv2.CAP_PROP_FRAME_HEIGHT):.0f}，"
              f"標示 {cap.get(cv2.CAP_PROP_FPS):.0f} fps")
    return LatestFrameCamera(cap)


def run_camera(args, sock, addr):
    cam = str(args.camera)
    is_file = not cam.isdigit() and os.path.isfile(cam)
    mac = sys.platform == "darwin"
    if cam == "auto":
        cam = "builtin" if mac else "0"
    if is_file:
        cap = cv2.VideoCapture(cam)
    elif cam.isdigit():
        print(f"[shadow] 鏡頭：第 {cam} 支")
        cap = open_opencv_camera(int(cam), args.width, args.height)
    elif mac:
        # Mac 用名稱開：OpenCV 的鏡頭編號會隨 iPhone 接續互通相機連線與否改變
        name = pick_builtin_camera() if cam == "builtin" else cam
        print(f"[shadow] 鏡頭：{name}")
        cap = FFmpegCamera(name, args.width, args.height)
    else:
        print(f"[shadow] 這個平台不能用名稱開鏡頭（{cam}），改用第 0 支；要換鏡頭請在設定檔的 camera 填數字")
        cap = open_opencv_camera(0, args.width, args.height)
    if not cap.isOpened():
        sys.exit("[shadow] 打不開鏡頭。Windows：設定 > 隱私權與安全性 > 相機，打開「讓桌面應用程式存取相機」，"
                 "也確認沒有其他程式（視訊會議）正在用鏡頭；macOS：系統設定 > 隱私權與安全性 > 相機。")
    file_fps = cap.get(cv2.CAP_PROP_FPS) if is_file else 0
    matter = Matter(args.matte)
    rec = open(args.record, "w") if args.record else None
    rec3d = open(args.record3d, "w") if args.record3d else None
    addr3d = (args.host, args.hand3d_port) if args.hand3d_port else None
    writer = None
    t0 = time.monotonic()
    ts = 0
    last, fps = time.monotonic(), 0.0
    sent = 0
    last_ok = time.monotonic()
    last_report, proc_ms = time.monotonic(), []
    preview = PreviewSender(args.preview_port) if args.preview_port else None
    stop = threading.Event()
    if args.quit_on_stdin_eof:
        watch_stdin(stop)
    print(f"[shadow] 去背方法 {args.matte}，送到 udp://{addr[0]}:{addr[1]}，按 q 結束")
    try:
        while not stop.is_set():
            ok, frame = cap.read()
            if not ok:
                if is_file and args.loop:
                    cap.set(cv2.CAP_PROP_POS_FRAMES, 0)
                    continue
                # macOS 鏡頭剛開的前幾幀常讀不到，等一下再試
                if not is_file and time.monotonic() - last_ok < 3.0:
                    time.sleep(0.02)
                    continue
                break
            last_ok = time.monotonic()
            if args.max_width and frame.shape[1] > args.max_width:
                s = args.max_width / frame.shape[1]
                frame = cv2.resize(frame, None, fx=s, fy=s, interpolation=cv2.INTER_AREA)
            h, w = frame.shape[:2]
            ts = max(ts + 1, int((time.monotonic() - t0) * 1000))
            tp = time.monotonic()
            mask, used, pts, result = matter.process(frame, ts)
            proc_ms.append((time.monotonic() - tp) * 1000)
            packet, data = pack(mask, result, pts, used, w, h, args.mask_width)
            sock.sendto(data, addr)
            sent += 1
            if rec:
                rec.write(data.decode() + "\n")
            if addr3d or rec3d:
                d3 = json.dumps(hand3d_packet(result, w, h))
                if addr3d:
                    sock.sendto(d3.encode(), addr3d)
                if rec3d:
                    rec3d.write(d3 + "\n")
            now = time.monotonic()
            fps = 0.9 * fps + 0.1 / max(now - last, 1e-3)
            last = now
            if now - last_report > 5 and proc_ms:
                drop = getattr(cap, "dropped", 0)
                print(f"[shadow] {fps:4.1f} fps，去背平均 {np.mean(proc_ms):4.1f} ms、最慢 {max(proc_ms):4.1f} ms，丟掉舊畫面 {drop} 張", flush=True)
                proc_ms.clear()
                last_report = now
            if args.preview_video or not args.no_window or preview:
                view = draw_preview(frame, mask, pts, packet, fps)
                if preview:
                    preview.send(view)
                if args.preview_video:
                    if writer is None:
                        writer = cv2.VideoWriter(args.preview_video, cv2.VideoWriter_fourcc(*"mp4v"),
                                                 file_fps or 30, (view.shape[1], view.shape[0]))
                    writer.write(view)
                if not args.no_window:
                    cv2.imshow("Shadow hand -> Unity (q to quit)", view)
                    if cv2.waitKey(1) & 0xFF == ord("q"):
                        break
            if is_file and args.realtime and file_fps:
                # 影片檔照原本速度送，模擬鏡頭
                target = sent / file_fps
                lag = target - (time.monotonic() - t0)
                if lag > 0:
                    time.sleep(lag)
    finally:
        cap.release()
        if writer:
            writer.release()
        cv2.destroyAllWindows()
        if preview:
            preview.close()
        if rec:
            rec.close()
        if rec3d:
            rec3d.close()
        print(f"[shadow] 共送出 {sent} 包")


def run_replay(args, sock, addr):
    with open(args.replay) as f:
        lines = [line.strip() for line in f if line.strip()]
    if not lines:
        sys.exit("[shadow] 重播檔是空的")
    print(f"[shadow] 重播 {len(lines)} 包，{args.fps} fps 循環，Ctrl+C 結束")
    i = 0
    while True:
        p = json.loads(lines[i % len(lines)])
        p["t"] = time.time()
        sock.sendto(json.dumps(p, separators=(",", ":")).encode(), addr)
        i += 1
        if args.loops and i >= args.loops * len(lines):
            return
        time.sleep(1 / args.fps)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--host", default="127.0.0.1")
    ap.add_argument("--port", type=int, default=5067)
    ap.add_argument("--camera", default="auto", help="auto＝Mac 用內建鏡頭、其他平台用第 0 支；builtin＝Mac 內建鏡頭（用名稱找，不會開到 iPhone）；也可給 OpenCV 編號、Mac 鏡頭名稱或影片檔路徑")
    ap.add_argument("--width", type=int, default=1280)
    ap.add_argument("--height", type=int, default=720)
    ap.add_argument("--max-width", type=int, default=960, help="處理前把畫面縮到這個寬度，0 為不縮")
    ap.add_argument("--matte", default="auto", choices=["auto", "seg", "skin", "landmarks"])
    ap.add_argument("--mask-width", type=int, default=192, help="送給 Unity 的遮罩寬度")
    ap.add_argument("--no-window", action="store_true", help="不開預覽視窗")
    ap.add_argument("--loop", action="store_true", help="影片檔播完從頭再播")
    ap.add_argument("--realtime", action="store_true", help="影片檔照原本速度送")
    ap.add_argument("--preview-video", help="把預覽畫面存成 mp4（檢查去背用）")
    ap.add_argument("--record", help="把送出的資料逐行存成 jsonl")
    ap.add_argument("--hand3d-port", type=int, default=5065, help="3D 關節點送到這個 port（給 Unity 的 MediaPipeHandSource），0 為不送")
    ap.add_argument("--record3d", help="把 3D 關節點資料逐行存成 jsonl（bridge.py 格式，可用 bridge.py --replay 重播）")
    ap.add_argument("--replay", help="重播 jsonl，不開鏡頭")
    ap.add_argument("--preview-port", type=int, default=0, help="預覽畫面用 TCP 傳到這個 port（Unity 顯示用），0 為不傳")
    ap.add_argument("--quit-on-stdin-eof", action="store_true", help="stdin 關掉就結束（給 Unity 啟動用）")
    ap.add_argument("--fps", type=float, default=30)
    ap.add_argument("--loops", type=int, default=0, help="重播幾輪，0 為無限")
    args = ap.parse_args()

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    addr = (args.host, args.port)
    try:
        if args.replay:
            run_replay(args, sock, addr)
        else:
            run_camera(args, sock, addr)
    except KeyboardInterrupt:
        pass


if __name__ == "__main__":
    main()
