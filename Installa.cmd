@echo off
rem Doppio clic per installare Clash-MCP su questo computer.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0installa.ps1" %*
echo.
pause
