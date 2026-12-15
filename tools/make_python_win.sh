#!/bin/bash
# 產生 PythonBridge/python_win：Windows 免安裝的 Python 3.12＋手部追蹤套件，收到 zip 的人不用另外裝 Python。
# 在 Mac 上跑就行（下載 Windows 版的安裝檔，不需要 Windows）。這個資料夾很大，不進 git，打包時才放進 zip。
set -euo pipefail
cd "$(dirname "$0")/.."

PY_VERSION=3.12.10   # 3.12 最後一個有官方免安裝版（embed zip）的版本
OUT=PythonBridge/python_win
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT

curl -sSL -o "$WORK/embed.zip" "https://www.python.org/ftp/python/$PY_VERSION/python-$PY_VERSION-embed-amd64.zip"
rm -rf "$OUT"
mkdir -p "$OUT/Lib/site-packages"
unzip -q "$WORK/embed.zip" -d "$OUT"

# msvc-runtime：mediapipe、opencv 需要的 VC++ DLL，對方電腦沒裝 VC++ 可轉散發套件也能跑
pip3 install --quiet --target "$WORK/site" --platform win_amd64 --python-version 3.12 --implementation cp \
  --only-binary=:all: -r PythonBridge/requirements.txt msvc-runtime

# VC++ DLL 要放在 python.exe 旁邊才找得到
mv "$WORK"/site/*.dll "$OUT/"
rm -rf "$WORK/site/bin" "$WORK/site/share" "$WORK/site/Scripts"
cp -R "$WORK"/site/. "$OUT/Lib/site-packages/"
find "$OUT" -name __pycache__ -type d -prune -exec rm -rf {} +

# 免安裝版只看 ._pth 列的路徑：要加 site-packages，還有 ..（PythonBridge，shadow_bridge.py 要 import bridge.py）
cat > "$OUT/python312._pth" <<'EOF'
python312.zip
.
..
Lib\site-packages
import site
EOF

echo "完成：${OUT}（$(du -sh "$OUT" | cut -f1)）"
