@echo off
cd /d "%~dp0"

echo [1/3] Generating app.ico icons...
powershell -NoProfile -ExecutionPolicy Bypass -File "generate_icons.ps1"

echo [2/3] Building student_agent.exe (v3.0.2)...
dotnet publish "StudentAgent\StudentAgent.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "Release"
if errorlevel 1 goto err

echo [3/3] Building teacher_admin.exe (v3.0.2)...
dotnet publish "TeacherAdmin\TeacherAdmin.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "Release"
if errorlevel 1 goto err

echo.
echo DONE! Both .exe files are in Release\
pause
exit /b 0

:err
echo.
echo BUILD ERROR! Check the text above.
pause
