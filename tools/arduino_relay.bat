@echo off
rem ShadowDust Arduino relay. Double-click to run. To pick a port: arduino_relay.bat COM5
chcp 65001 >nul
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0arduino_relay.ps1" %1
pause
