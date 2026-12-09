@echo off
chcp 65001 >nul
cd /d "%~dp0"

echo Генерация иконок app.ico...
powershell -NoProfile -ExecutionPolicy Bypass -File "generate_icons.ps1"

echo Сборка StudentAgent.exe (v3.0.2)...
dotnet publish "StudentAgent\StudentAgent.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "Release"
if errorlevel 1 goto err

echo Сборка TeacherAdmin.exe (v3.0.2)...
dotnet publish "TeacherAdmin\TeacherAdmin.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "Release"
if errorlevel 1 goto err

echo.
echo Готово! Оба .exe с иконками лежат в папке Release\
pause
exit /b 0

:err
echo.
echo ОШИБКА СБОРКИ! Проверьте текст выше.
pause