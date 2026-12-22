@echo off
rem Doppio clic per togliere Clash-MCP da Revit su questo computer.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0disinstalla.ps1" %*
echo.
pause
