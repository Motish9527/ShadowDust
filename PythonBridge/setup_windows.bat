@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo [1/3] 建立 Python 環境（.venv）
where py >nul 2>nul
if errorlevel 1 goto use_python
py -3.12 -m venv .venv
if exist .venv\Scripts\python.exe goto install
py -3 -m venv .venv
goto check
:use_python
python -m venv .venv
:check
if exist .venv\Scripts\python.exe goto install
echo 找不到 Python。請到 https://www.python.org/downloads/ 安裝 Python 3.12，
echo 安裝畫面最下面要勾「Add python.exe to PATH」，裝好後再執行一次這個檔案。
pause
exit /b 1
:install
echo [2/3] 安裝 mediapipe、opencv（第一次約 1 到 3 分鐘）
.venv\Scripts\python -m pip install --upgrade pip
.venv\Scripts\python -m pip install -r requirements.txt
if errorlevel 1 goto failed
echo [3/3] 檢查
.venv\Scripts\python -c "import mediapipe, cv2; print('mediapipe', mediapipe.__version__, ' opencv', cv2.__version__)"
if errorlevel 1 goto failed
echo.
echo 完成。回 Unity 打開 ShadowCubes 場景按 Play，手部追蹤會自動啟動。
pause
exit /b 0
:failed
echo 安裝失敗，請把上面的訊息截圖給負責的人。
pause
exit /b 1
