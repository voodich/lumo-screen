@echo off
setlocal
set "W=%TEMP%\Lumo-smoke-%RANDOM%-%RANDOM%-%RANDOM%"
if exist "%W%" exit /b 1
mkdir "%W%" || exit /b 1
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "APP=%~dp0..\dist\LumoScreen.exe"
if not "%~1"=="" set "APP=%~1"
"%CSC%" /nologo /target:exe /platform:x64 /codepage:65001 /out:"%W%\Smoke.exe" "%~dp0PortableSmoke.cs"
if errorlevel 1 goto failed
"%W%\Smoke.exe" "%APP%"
set "RETURN=%ERRORLEVEL%"
goto cleanup
:failed
set "RETURN=1"
:cleanup
if exist "%W%\Smoke.exe" del "%W%\Smoke.exe"
rmdir "%W%"
exit /b %RETURN%
