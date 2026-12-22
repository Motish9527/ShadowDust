#!/bin/bash
# 影子之名 Arduino 中繼（Mac）：雙擊執行。要指定序列埠：./arduino_relay.command /dev/cu.usbmodem11101
cd "$(dirname "$0")"
python3 arduino_relay.py "$@"
read -n 1 -s -r -p "按任意鍵關閉"
