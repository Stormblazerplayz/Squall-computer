@echo off
rem Builds Squall.exe with the .NET Framework C# compiler (no SDK needed). Close Squall first.
rem One exe (1 Dec): the page, the two WebView2 files and a starting team go inside it (tools\bundle.ps1); nothing else is needed beside it.
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set OUT=%~1
if "%OUT%"=="" set OUT=.
if not exist "%OUT%" mkdir "%OUT%"
powershell -NoProfile -ExecutionPolicy Bypass -File tools\stamp.ps1 || exit /b 1
if not exist src\tempest.ico powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-icon.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\bundle.ps1 -Out "%OUT%" || exit /b 1
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /win32icon:src\squall.ico /out:"%OUT%\Squall.exe" /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:lib\Microsoft.Web.WebView2.Core.dll @obj\bundle.rsp src\*.cs || exit /b 1
if exist "%OUT%\Microsoft.Web.WebView2.Core.dll" del "%OUT%\Microsoft.Web.WebView2.Core.dll"
if exist "%OUT%\WebView2Loader.dll" del "%OUT%\WebView2Loader.dll"
echo Built %OUT%\Squall.exe (one exe)
