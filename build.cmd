@echo off
setlocal
set "W=%TEMP%\Lumo-builder-%RANDOM%-%RANDOM%-%RANDOM%"
if exist "%W%" exit /b 1
mkdir "%W%" || exit /b 1
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
"%CSC%" /nologo /target:exe /platform:x64 /codepage:65001 /r:System.Web.Extensions.dll /out:"%W%\BuildPortable.exe" "%~dp0BuildPortable.cs"
if errorlevel 1 goto failed
"%W%\BuildPortable.exe" "%~dp0." %*
set "RETURN=%ERRORLEVEL%"
goto cleanup
:failed
set "RETURN=1"
:cleanup
if exist "%W%\BuildPortable.exe" del "%W%\BuildPortable.exe"
rmdir "%W%"
exit /b %RETURN%
