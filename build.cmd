@echo off
setlocal
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /win32manifest:DeskFit.manifest /win32icon:DeskFit.ico /out:DeskFit.exe DeskFit.cs Layout.cs
exit /b %errorlevel%
