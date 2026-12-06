@echo off
setlocal EnableExtensions

set "ROOT_DIR=%~dp0"
set "EXE_PATH=%ROOT_DIR%MonitorBlackout.exe"
set "MANIFEST_PATH=%ROOT_DIR%src\app.manifest"
set "CSC_PATH=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if not exist "%CSC_PATH%" (
    set "CSC_PATH=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
)

if not exist "%CSC_PATH%" (
    echo [MonitorBlackout] ERROR: Could not find .NET Framework 4.x C# compiler ^(csc.exe^).
    echo Expected at:
    echo   %SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
    echo   %SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe
    pause
    exit /b 1
)

set "NEED_BUILD=0"
if not exist "%EXE_PATH%" (
    set "NEED_BUILD=1"
) else (
    powershell -NoProfile -ExecutionPolicy Bypass -Command "$exe = (Get-Item -LiteralPath $env:EXE_PATH).LastWriteTimeUtc; $srcDir = Join-Path $env:ROOT_DIR 'src'; $newer = Get-ChildItem -LiteralPath $srcDir -Filter *.cs | Where-Object { $_.LastWriteTimeUtc -gt $exe }; if (-not $newer -and (Test-Path -LiteralPath $env:MANIFEST_PATH)) { if ((Get-Item -LiteralPath $env:MANIFEST_PATH).LastWriteTimeUtc -gt $exe) { $newer = $true } }; if ($newer) { exit 1 } else { exit 0 }" >nul 2>&1
    if errorlevel 1 set "NEED_BUILD=1"
)

if "%NEED_BUILD%"=="1" (
    echo [MonitorBlackout] Building MonitorBlackout.exe...
    "%CSC_PATH%" /nologo /target:winexe /optimize+ /win32manifest:"%~dp0src\app.manifest" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:"%~dp0MonitorBlackout.exe" "%~dp0src\*.cs"
    if errorlevel 1 (
        echo.
        echo [MonitorBlackout] Compilation failed. Review the compiler errors above.
        pause
        exit /b 1
    )
)

start "" "%~dp0MonitorBlackout.exe" %*
exit /b 0
