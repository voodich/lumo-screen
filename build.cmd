@echo off
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /out:Lumo\LumoScreen.exe Studio.cs Capture.cs Compress.cs Hotkeys.cs
