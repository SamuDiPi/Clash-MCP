@echo off
rem Doppio clic per aggiornare Clash-MCP su questo computer, con Revit chiuso.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0aggiorna.ps1" %*
echo.
pause
