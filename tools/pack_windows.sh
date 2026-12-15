#!/bin/bash
# 打包給 Windows 的 zip：git 裡的檔案（不含 Unity 快取）＋免安裝 Python（python_win）。
# 輸出 dist/ShadowDust_<日期>.zip，解壓後用 Unity Hub 加 ShadowDust 資料夾就能開。
set -euo pipefail
cd "$(dirname "$0")/.."

[ -x PythonBridge/python_win/python.exe ] || [ -f PythonBridge/python_win/python.exe ] || tools/make_python_win.sh
if [ -n "$(git status --porcelain)" ]; then
  echo "還有沒 commit 的改動，zip 只會帶 commit 過的檔案；先 commit 再打包。" >&2
  exit 1
fi

NAME=ShadowDust_Package
OUT="dist/ShadowDust_$(date +%F).zip"
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT

git archive --format=tar --prefix="$NAME/" HEAD | tar -x -C "$WORK"
cp -R PythonBridge/python_win "$WORK/$NAME/PythonBridge/python_win"
mkdir -p dist
rm -f "$OUT"
# 用 Python 壓：中文檔名會標成 UTF-8，Windows 解壓才不會變亂碼（macOS 的 zip 指令不會標）
python3 - "$WORK" "$NAME" "$OUT" <<'EOF'
import os, sys, zipfile
work, name, out = sys.argv[1:]
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
    for root, dirs, files in os.walk(os.path.join(work, name)):
        dirs.sort()
        for f in sorted(files):
            p = os.path.join(root, f)
            z.write(p, os.path.relpath(p, work))
EOF
echo "完成：${OUT}（$(du -h "$OUT" | cut -f1)）"
