# Toglie Clash-MCP da Revit per l'utente corrente, senza diritti di amministratore:
#   1. il componente per Revit (la cartella ClashMcp e il file ClashMcp.addin);
#   2. il diario (la cartella Clash-MCP nei dati locali dell'utente).
#
# Non tocca i registri delle interferenze (i file .clash.json accanto ai modelli o in
# Documenti\Clash-MCP): sono il lavoro fatto, e restano dove sono.
# Non tocca Claude Desktop: l'estensione si toglie da li', dalle sue impostazioni.
#
# Si avvia con un doppio clic su Disinstalla.cmd.
# Niente lettere accentate in questo file: PowerShell 5.1 le leggerebbe male.

param(
    [string]$AnnoRevit = "2025",
    [string]$CartellaComponenti = "",
    [string]$CartellaDiario = ""
)

$ErrorActionPreference = "Stop"
if ($CartellaComponenti -eq "") { $CartellaComponenti = "$env:APPDATA\Autodesk\Revit\Addins\$AnnoRevit" }
if ($CartellaDiario -eq "") { $CartellaDiario = "$env:LOCALAPPDATA\Clash-MCP" }

function Ferma($testo) { Write-Host ""; Write-Host "NON DISINSTALLATO: $testo" -ForegroundColor Red; exit 1 }

if (Get-Process -Name Revit -ErrorAction SilentlyContinue) {
    Ferma "Revit e' aperto. Chiudilo e ripeti il doppio clic."
}

$componente = Join-Path $CartellaComponenti "ClashMcp"
$manifesto = Join-Path $CartellaComponenti "ClashMcp.addin"
$tolto = $false

try {
    # Solo questi due nomi precisi: nella cartella ci sono i componenti di altri programmi.
    if (Test-Path $manifesto) { Remove-Item $manifesto -Force; $tolto = $true; Write-Host "Tolto: $manifesto" }
    if (Test-Path $componente) { Remove-Item $componente -Recurse -Force; $tolto = $true; Write-Host "Tolto: $componente" }
    if (Test-Path (Join-Path $CartellaDiario "log")) { Remove-Item $CartellaDiario -Recurse -Force; Write-Host "Tolto il diario: $CartellaDiario" }
} catch {
    Ferma "Un file non si lascia cancellare: $($_.Exception.Message) Chiudi Revit e Claude Desktop e riprova."
}

Write-Host ""
if ($tolto) {
    Write-Host "Clash-MCP e' stato tolto da Revit $AnnoRevit." -ForegroundColor Green
} else {
    Write-Host "Clash-MCP non risultava installato in Revit $AnnoRevit ($CartellaComponenti)." -ForegroundColor Yellow
}
Write-Host ""
Write-Host "Restano da fare a mano, se vuoi:"
Write-Host " - in Claude Desktop: Impostazioni, Estensioni, Clash-MCP, Disinstalla;"
Write-Host " - i registri delle interferenze (file .clash.json accanto ai modelli, o in Documenti\Clash-MCP)"
Write-Host "   non sono stati toccati: cancellali tu se non ti servono piu'."
