# Toglie Clash-MCP da Revit per l'utente corrente, senza diritti di amministratore:
#   1. il componente per Revit (la cartella ClashMcp e il file ClashMcp.addin), in ogni Revit dove c'e';
#   2. il diario (la cartella Clash-MCP nei dati locali dell'utente).
#
# Non tocca i registri delle interferenze (i file .clash.json accanto ai modelli o in
# Documenti\Clash-MCP): sono il lavoro fatto, e restano dove sono.
# Non tocca Claude Desktop: l'estensione si toglie da li', dalle sue impostazioni.
#
# Si avvia con un doppio clic su Disinstalla.cmd.
# Niente lettere accentate in questo file: PowerShell 5.1 le leggerebbe male.

param(
    [string]$CartellaComponenti = "",
    [string]$CartellaDiario = ""
)

$ErrorActionPreference = "Stop"
if ($CartellaComponenti -eq "") { $CartellaComponenti = "$env:APPDATA\Autodesk\Revit\Addins" }
if ($CartellaDiario -eq "") { $CartellaDiario = "$env:LOCALAPPDATA\Clash-MCP" }

function Ferma($testo) { Write-Host ""; Write-Host "NON DISINSTALLATO: $testo" -ForegroundColor Red; exit 1 }

if (Get-Process -Name Revit -ErrorAction SilentlyContinue) {
    Ferma "Revit e' aperto. Chiudilo e ripeti il doppio clic."
}

$tolti = @()

try {
    # Una cartella per ogni anno di Revit. Solo questi due nomi precisi: li' ci sono i componenti di altri programmi.
    $anni = @()
    if (Test-Path $CartellaComponenti) { $anni = @(Get-ChildItem $CartellaComponenti -Directory | Where-Object { $_.Name -match '^\d{4}$' }) }
    foreach ($anno in $anni) {
        $componente = Join-Path $anno.FullName "ClashMcp"
        $manifesto = Join-Path $anno.FullName "ClashMcp.addin"
        $cera = $false
        if (Test-Path $manifesto) { Remove-Item $manifesto -Force; $cera = $true; Write-Host "Tolto: $manifesto" }
        if (Test-Path $componente) { Remove-Item $componente -Recurse -Force; $cera = $true; Write-Host "Tolto: $componente" }
        if ($cera) { $tolti += $anno.Name }
    }
    if (Test-Path (Join-Path $CartellaDiario "log")) { Remove-Item $CartellaDiario -Recurse -Force; Write-Host "Tolto il diario: $CartellaDiario" }
} catch {
    Ferma "Un file non si lascia cancellare: $($_.Exception.Message) Chiudi Revit e Claude Desktop e riprova."
}

Write-Host ""
if ($tolti.Count -gt 0) {
    Write-Host "Clash-MCP e' stato tolto da Revit $($tolti -join ', ')." -ForegroundColor Green
} else {
    Write-Host "Clash-MCP non risultava installato in nessun Revit ($CartellaComponenti)." -ForegroundColor Yellow
}
Write-Host ""
Write-Host "Restano da fare a mano, se vuoi:"
Write-Host " - in Claude Desktop: Impostazioni, Estensioni, Clash-MCP, Disinstalla;"
Write-Host " - i registri delle interferenze (file .clash.json accanto ai modelli, o in Documenti\Clash-MCP)"
Write-Host "   non sono stati toccati: cancellali tu se non ti servono piu'."
