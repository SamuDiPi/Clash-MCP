# Aggiorna Clash-MCP su un computer dove c'e' gia': scarica l'ultima versione pubblicata dalla
# repo su GitHub, ne mostra l'impronta SHA-256, la estrae in una cartella di lavoro e lancia da
# li' l'installazione, che ricompila e rimette al loro posto il componente per Revit e
# l'estensione di Claude Desktop.
#
# Non tocca i registri delle interferenze (.clash.json), le regole e le impostazioni salvate.
# Non tocca la cartella da cui viene lanciato: lavora in %LOCALAPPDATA%\Clash-MCP\aggiornamento.
#
# Si avvia con un doppio clic su Aggiorna.cmd, con Revit chiuso.
# -Archivio: uno zip della repo gia' scaricato, invece di scaricarlo (per lavorare senza rete).
# -Versione: la versione da scaricare (per esempio 0.9.0-beta.1); di norma l'ultima pubblicata.
# -Impronta: l'impronta SHA-256 attesa dell'archivio; se non coincide non si installa nulla.
# -Ramo: scarica lo stato attuale di un ramo (per esempio main) invece di una versione pubblicata.
# Gli altri parametri passano cosi' come sono all'installazione.
# Niente lettere accentate in questo file: PowerShell 5.1 le leggerebbe male.

param(
    [string]$Archivio = "",
    [string]$Ramo = "",
    [string]$Versione = "",
    [string]$Impronta = "",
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

# L'etichetta della versione pubblicata piu' recente (vX.Y.Z o vX.Y.Z-beta.N), o $null se non ce ne sono.
# Una versione definitiva viene dopo le sue prove (beta) con lo stesso numero.
function Ultima-Etichetta {
    try {
        $elenco = Invoke-RestMethod -UseBasicParsing -Uri "https://api.github.com/repos/SamuDiPi/Clash-MCP/tags?per_page=100"
    } catch {
        Ferma "Non riesco a leggere le versioni pubblicate ($($_.Exception.Message)). Controlla la connessione, oppure indica la versione con -Versione."
    }
    $migliore = $null; $chiaveMigliore = $null
    foreach ($t in @($elenco)) {
        $m = [regex]::Match([string]$t.name, '^v(\d+)\.(\d+)\.(\d+)(?:-([A-Za-z]+)\.(\d+))?$')
        if (-not $m.Success) { continue }
        $definitiva = 1; $prova = 0
        if ($m.Groups[4].Success) { $definitiva = 0; $prova = [int]$m.Groups[5].Value }
        $chiave = "{0:D6}.{1:D6}.{2:D6}.{3}.{4:D6}" -f [int]$m.Groups[1].Value, [int]$m.Groups[2].Value, [int]$m.Groups[3].Value, $definitiva, $prova
        if ($null -eq $chiaveMigliore -or [string]::CompareOrdinal($chiave, $chiaveMigliore) -gt 0) { $migliore = [string]$t.name; $chiaveMigliore = $chiave }
    }
    return $migliore
}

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
$etichetta = $null
if ($Archivio -ne "") {
    Passo "Archivio indicato"
    if (-not (Test-Path $Archivio)) { Ferma "Non trovo l'archivio $Archivio." }
    Copy-Item $Archivio $zip
} else {
    # PowerShell 5.1 di suo non usa TLS 1.2, che GitHub richiede.
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    if ($Ramo -eq "") {
        if ($Versione -ne "") {
            $etichetta = $Versione
            if (-not $etichetta.StartsWith("v")) { $etichetta = "v$etichetta" }
        } else {
            Passo "Ricerca dell'ultima versione pubblicata"
            $etichetta = Ultima-Etichetta
            if ($null -eq $etichetta) {
                Write-Host "  Nessuna versione pubblicata trovata: scarico lo stato attuale del ramo main, senza un'impronta da confrontare." -ForegroundColor Yellow
                $Ramo = "main"
            }
        }
    }
    if ($Ramo -ne "") {
        $indirizzo = "$repo/archive/refs/heads/$Ramo.zip"
        Passo "Scaricamento da GitHub (ramo $Ramo)"
    } else {
        $indirizzo = "$repo/archive/refs/tags/$etichetta.zip"
        Passo "Scaricamento da GitHub (versione $etichetta)"
    }
    try {
        Invoke-WebRequest -UseBasicParsing -Uri $indirizzo -OutFile $zip
    } catch {
        Ferma "Lo scaricamento non e' riuscito ($($_.Exception.Message)). Controlla la connessione, oppure scarica a mano lo zip da $repo (Code, Download ZIP) ed estrai tutto, poi fai doppio clic su Installa.cmd."
    }
}

# ---- impronta dell'archivio ---------------------------------------------------------------
# L'impronta SHA-256 permette di confrontare l'archivio con quella pubblicata da chi ha preparato
# la versione (per esempio nel canale di Teams): se coincidono, l'archivio e' proprio quello.
$impronta = (Get-FileHash -Algorithm SHA256 -Path $zip).Hash.ToLowerInvariant()
Write-Host "  Impronta SHA-256 dell'archivio: $impronta"
if ($Impronta -ne "") {
    if ($impronta -ne $Impronta.Trim().ToLowerInvariant()) {
        Ferma "L'impronta dell'archivio non coincide con quella indicata ($Impronta). Non installo nulla: l'archivio potrebbe essere stato alterato o essere un'altra versione."
    }
    Write-Host "  Coincide con l'impronta indicata." -ForegroundColor Green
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
if ($etichetta -and $Ramo -eq "" -and "v$nuova" -ne $etichetta) {
    Ferma "L'archivio della versione $etichetta dichiara invece la versione ${nuova}: non installo nulla."
}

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
