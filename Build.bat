@echo off
setlocal EnableExtensions

set "CSC_PATH=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC_PATH%" (
    set "CSC_PATH=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
)

if not exist "%CSC_PATH%" (
    echo [Build] ERROR: Could not find .NET Framework 4.x C# compiler ^(csc.exe^).
    echo Expected at:
    echo   %SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
    echo   %SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe
    pause
    exit /b 1
)

echo [Build] Using compiler: "%CSC_PATH%"
echo [Build] Compiling MonitorBlackout.exe...
echo.

"%CSC_PATH%" /target:winexe /optimize+ /win32manifest:"%~dp0src\app.manifest" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:"%~dp0MonitorBlackout.exe" "%~dp0src\*.cs"
if errorlevel 1 (
    echo.
    echo [Build] FAILED. Please review the errors above.
    pause
    exit /b 1
)

echo.
echo [Build] SUCCEEDED: "%~dp0MonitorBlackout.exe"
pause
exit /b 0
