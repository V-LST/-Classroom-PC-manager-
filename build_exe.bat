@echo off
cd /d "%~dp0"

python --version >nul 2>&1
if errorlevel 1 (
    echo Python not found! Installing Python...
    winget install -e --id Python.Python.3.12 --accept-package-agreements --accept-source-agreements
    echo.
    echo Python installed! Close this window and run build_exe.bat AGAIN.
    pause
    exit /b
)

echo Installing required libraries...
python -m pip install --upgrade pip
python -m pip install pillow mss pyautogui customtkinter pystray pyinstaller

echo Building student_agent.exe...
python -m PyInstaller --onefile --noconsole --collect-all pystray --hidden-import=pystray._win32 --hidden-import=PIL.ImageTk student_agent.py

echo Building teacher_admin.exe...
python -m PyInstaller --onefile --noconsole --collect-all customtkinter --hidden-import=PIL.ImageTk teacher_admin.py

echo.
echo Done! Opening dist folder...
explorer "%~dp0dist"
pause