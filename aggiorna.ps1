# Aggiorna Clash-MCP su un computer dove c'e' gia': scarica l'ultima versione dalla repo
# su GitHub, la estrae in una cartella di lavoro e lancia da li' l'installazione, che
# ricompila e rimette al loro posto il componente per Revit e l'estensione di Claude Desktop.
#
# Non tocca i registri delle interferenze (.clash.json), le regole e le impostazioni salvate.
# Non tocca la cartella da cui viene lanciato: lavora in %LOCALAPPDATA%\Clash-MCP\aggiornamento.
#
# Si avvia con un doppio clic su Aggiorna.cmd, con Revit chiuso.
# -Archivio: uno zip della repo gia' scaricato, invece di scaricarlo (per lavorare senza rete).
# -Ramo: il ramo da scaricare, di norma main.
# Gli altri parametri passano cosi' come sono all'installazione.
# Niente lettere accentate in questo file: PowerShell 5.1 le leggerebbe male.

param(
    [string]$Archivio = "",
    [string]$Ramo = "main",
    [string]$CartellaLavoro = "",
    [string]$AnnoRevit = "",
    [string]$CartellaProgrammi = "",
    [string]$CartellaComponenti = "",
    [switch]$SenzaRevit,
    [switch]$SenzaClaude
)

$ErrorActionPreference = "Stop"
$repo = "https://github.com/SamuDiPi/Clash-MCP"
if ($CartellaLavoro -eq "") { $CartellaLavoro = "$env:LOCALAPPDATA\Clash-MCP\aggiornamento" }
if ($CartellaComponenti -eq "") { $CartellaComponenti = "$env:APPDATA\Autodesk\Revit\Addins" }

function Passo($testo) { Write-Host ""; Write-Host "== $testo" -ForegroundColor Cyan }
function Ferma($testo) { Write-Host ""; Write-Host "NON AGGIORNATO: $testo" -ForegroundColor Red; exit 1 }

# ---- Revit deve essere chiuso: il componente in uso non si puo' sostituire -------------
if (-not $SenzaRevit -and (Get-Process -Name "Revit" -ErrorAction SilentlyContinue)) {
    Ferma "Revit e' aperto. Chiudi tutte le finestre di Revit e fai di nuovo doppio clic su Aggiorna.cmd."
}

# ---- versione installata ------------------------------------------------------------------
$prima = @()
if (Test-Path $CartellaComponenti) {
    foreach ($anno in Get-ChildItem $CartellaComponenti -Directory) {
        $dll = Join-Path $anno.FullName "ClashMcp\ClashMcp.Revit.dll"
        if (Test-Path $dll) { $prima += "Revit $($anno.Name): $((Get-Item $dll).VersionInfo.ProductVersion)" }
    }
}
Passo "Versione installata"
if ($prima.Count -gt 0) { $prima | ForEach-Object { Write-Host "  $_" } } else { Write-Host "  Nessun componente trovato: verra' installato da zero." }

# ---- scaricamento ---------------------------------------------------------------------------
if (Test-Path $CartellaLavoro) { Remove-Item $CartellaLavoro -Recurse -Force }
New-Item -ItemType Directory -Force $CartellaLavoro | Out-Null
$zip = Join-Path $CartellaLavoro "Clash-MCP.zip"
if ($Archivio -ne "") {
    Passo "Archivio indicato"
    if (-not (Test-Path $Archivio)) { Ferma "Non trovo l'archivio $Archivio." }
    Copy-Item $Archivio $zip
} else {
    Passo "Scaricamento dell'ultima versione da GitHub ($Ramo)"
    # PowerShell 5.1 di suo non usa TLS 1.2, che GitHub richiede.
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    try {
        Invoke-WebRequest -UseBasicParsing -Uri "$repo/archive/refs/heads/$Ramo.zip" -OutFile $zip
    } catch {
        Ferma "Lo scaricamento non e' riuscito ($($_.Exception.Message)). Controlla la connessione, oppure scarica a mano lo zip da $repo (Code, Download ZIP) ed estrai tutto, poi fai doppio clic su Installa.cmd."
    }
}

$estratta = Join-Path $CartellaLavoro "sorgenti"
try { Expand-Archive -Path $zip -DestinationPath $estratta -Force } catch { Ferma "L'archivio non si apre: $($_.Exception.Message)" }
# Lo zip di GitHub contiene una sola cartella, Clash-MCP-<ramo>.
$radice = Get-ChildItem $estratta -Directory | Where-Object { Test-Path (Join-Path $_.FullName "installa.ps1") } | Select-Object -First 1
if ($null -eq $radice) { Ferma "Nell'archivio non c'e' installa.ps1: non e' la repo di Clash-MCP." }

$nuova = "?"
$props = Join-Path $radice.FullName "Directory.Build.props"
if (Test-Path $props) {
    $m = [regex]::Match((Get-Content $props -Raw), "<Version>([^<]+)</Version>")
    if ($m.Success) { $nuova = $m.Groups[1].Value }
}
Write-Host "  Versione scaricata: $nuova"

# ---- installazione ----------------------------------------------------------------------
Passo "Installazione"
$argomenti = @{}
if ($AnnoRevit -ne "") { $argomenti["AnnoRevit"] = $AnnoRevit }
if ($CartellaProgrammi -ne "") { $argomenti["CartellaProgrammi"] = $CartellaProgrammi }
$argomenti["CartellaComponenti"] = $CartellaComponenti
if ($SenzaRevit) { $argomenti["SenzaRevit"] = $true }
if ($SenzaClaude) { $argomenti["SenzaClaude"] = $true }
$global:LASTEXITCODE = 0
& (Join-Path $radice.FullName "installa.ps1") @argomenti
if ($LASTEXITCODE -ne 0) { Ferma "L'installazione non e' andata a buon fine: leggi i messaggi qui sopra. Gli errori restano in $($radice.FullName)." }

$estensione = Join-Path $radice.FullName "Clash-MCP.mcpb"
Write-Host ""
Write-Host "Clash-MCP e' aggiornato alla versione $nuova." -ForegroundColor Green
if (-not $SenzaClaude) {
    Write-Host "Se Claude Desktop non ha sostituito l'estensione: Impostazioni, Estensioni, togli Clash-MCP e trascina li' questo file:"
    Write-Host "  $estensione"
    Write-Host "Poi chiudi del tutto Claude Desktop e riaprilo."
}
