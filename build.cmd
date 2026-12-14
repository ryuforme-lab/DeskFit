@echo off
setlocal
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /win32manifest:DeskFit.manifest /win32icon:DeskFit.ico /out:DeskFit-v1.5.exe DeskFit.cs Layout.cs Drag.cs Placement.cs Settings.cs Neighbors.cs MapInput.cs MiniMap.cs Glass.cs Tip.cs
exit /b %errorlevel%


