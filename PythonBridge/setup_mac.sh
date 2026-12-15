#!/bin/bash
# Mac 用：建 .venv、裝套件。Mac 的鏡頭用 ffmpeg 依名稱開，沒有 ffmpeg 要先 brew install ffmpeg
set -e
cd "$(dirname "$0")"
python3 -m venv .venv
.venv/bin/python -m pip install --upgrade pip
.venv/bin/python -m pip install -r requirements.txt
.venv/bin/python -c "import mediapipe, cv2; print('mediapipe', mediapipe.__version__, ' opencv', cv2.__version__)"
command -v ffmpeg >/dev/null || echo "還沒有 ffmpeg：執行 brew install ffmpeg"
echo "完成。回 Unity 打開 ShadowCubes 場景按 Play。"
