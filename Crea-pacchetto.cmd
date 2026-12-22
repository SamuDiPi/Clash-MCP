@echo off
rem Da eseguire sul computer dove c'e' Revit: installa Clash-MCP come Installa.cmd e in piu'
rem crea il pacchetto pronto Clash-MCP-<versione>.zip, che gli altri installano senza compilare.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0installa.ps1" -Pacchetto %*
echo.
pause
