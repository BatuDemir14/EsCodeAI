@echo off
title EsCode AI IDE Launcher
echo Starting EsCode AI IDE (.NET 10 SOLID Backend + Electron Desktop)...
rem Arguments are passed on, e.g. "Start-EsCode.bat -SmokeTest".
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Start-EsCode.ps1" %*
exit /b %ERRORLEVEL%
