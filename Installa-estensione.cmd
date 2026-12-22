@echo off
rem Come Installa.cmd, ma invece di scrivere nella configurazione di Claude Desktop
rem crea il pacchetto Clash-MCP.mcpb, da aprire con un doppio clic.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0installa.ps1" -Estensione %*
echo.
pause
