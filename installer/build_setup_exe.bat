@echo off
setlocal
cd /d "%~dp0"

echo Checking PyInstaller...
python -m pip show pyinstaller >nul 2>&1
if errorlevel 1 (
    echo Installing PyInstaller...
    python -m pip install pyinstaller
    if errorlevel 1 goto :err
)

echo Preparing installer data pack...
python ..\scripts\export_installer_pack.py
if errorlevel 1 goto :err

echo.
echo Building Silksong_Arabic_Setup.exe...
pyinstaller --noconfirm --clean --onefile --windowed --add-data "data;data" --name "Silksong_Arabic_Setup" SilksongArabicSetup.py
if errorlevel 1 goto :err

echo.
echo SUCCESS! Your standalone Setup EXE is ready at:
echo %~dp0dist\Silksong_Arabic_Setup.exe
pause
exit /b 0

:err
echo.
echo Build failed. Make sure Python and pip are installed.
pause
exit /b 1
