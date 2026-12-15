@echo off
setlocal
cd /d "%~dp0"
if exist VPXVRC-Media-Grabber.exe (
  start "" VPXVRC-Media-Grabber.exe
  exit /b 0
)
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
"%CSC%" /nologo /target:winexe /out:VPXVRC-Media-Grabber.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /win32icon:icon.ico Helper.cs
if errorlevel 1 (
  echo Build failed. Screenshot this window and send it to Spacegoogie.
  pause
  exit /b 1
)
start "" VPXVRC-Media-Grabber.exe
