@echo off
setlocal
cd /d "%~dp0"

echo Building patch_data.zip...
python ..\scripts\build_cs_pack.py
if errorlevel 1 goto :err

set "CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo ERROR: .NET Framework C# compiler not found at %CSC%
    goto :err
)

echo Compiling native Silksong_Arabic_Setup.exe...
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /out:Silksong_Arabic_Setup.exe /resource:patch_data.zip,patch_data.zip /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xml.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll SilksongArabicSetup.cs
if errorlevel 1 goto :err

echo.
echo SUCCESS! Native Windows Setup built:
echo %~dp0Silksong_Arabic_Setup.exe
exit /b 0

:err
echo Build failed.
exit /b 1
