# Installa Clash-MCP per l'utente corrente, senza diritti di amministratore:
#   1. il server MCP, come programma unico che non richiede altro;
#   2. il componente per Revit, compilato qui con le librerie del Revit installato;
#   3. il collegamento in Claude Desktop.
# Si avvia con un doppio clic su Installa.cmd. Niente lettere accentate in questo file:
# PowerShell 5.1 le leggerebbe male.

param(
    [string]$AnnoRevit = "2025",
    [string]$CartellaRevit = "",
    [string]$ConfigClaude = "$env:APPDATA\Claude\claude_desktop_config.json",
    [string]$Destinazione = "$env:LOCALAPPDATA\Clash-MCP",
    [switch]$SenzaRevit,
    [switch]$SenzaClaude
)

$ErrorActionPreference = "Stop"
$qui = Split-Path -Parent $MyInvocation.MyCommand.Path
$registro = Join-Path $qui "installa-errori.txt"
if ($CartellaRevit -eq "") { $CartellaRevit = "C:\Program Files\Autodesk\Revit $AnnoRevit" }

function Passo($testo) { Write-Host ""; Write-Host "== $testo" -ForegroundColor Cyan }
function Ferma($testo) { Write-Host ""; Write-Host "NON INSTALLATO: $testo" -ForegroundColor Red; exit 1 }

# Esegue dotnet salvando tutto quello che scrive, e si ferma con un messaggio chiaro se fallisce.
function Compila($descrizione, $argomenti) {
    cmd /c "dotnet $argomenti > `"$registro`" 2>&1"
    if ($LASTEXITCODE -ne 0) {
        Get-Content $registro | Select-String -Pattern "error" | Select-Object -First 15 | ForEach-Object { Write-Host $_.Line }
        Ferma "$descrizione non riuscita. I dettagli sono nel file $registro : mandalo a chi segue il progetto."
    }
    Remove-Item $registro -ErrorAction SilentlyContinue
}

# Aggiunge il server alla configurazione di Claude Desktop lasciando intatto il resto.
function Collega-Claude($file, $programma) {
    $cartella = Split-Path -Parent $file
    if (-not (Test-Path $cartella)) { return $false }
    $config = New-Object PSObject
    if (Test-Path $file) {
        $testo = [IO.File]::ReadAllText($file)
        if ($testo.Trim() -ne "") { $config = $testo | ConvertFrom-Json }
        Copy-Item $file "$file.prima-di-clash-mcp" -Force
    }
    if (-not ($config.PSObject.Properties.Name -contains "mcpServers")) {
        $config | Add-Member -NotePropertyName mcpServers -NotePropertyValue (New-Object PSObject)
    }
    $voce = New-Object PSObject -Property @{ command = $programma }
    if ($config.mcpServers.PSObject.Properties.Name -contains "clash") { $config.mcpServers.clash = $voce }
    else { $config.mcpServers | Add-Member -NotePropertyName clash -NotePropertyValue $voce }
    $json = $config | ConvertTo-Json -Depth 30
    [IO.File]::WriteAllText($file, $json, (New-Object Text.UTF8Encoding($false)))
    return $true
}

Write-Host "Installazione di Clash-MCP" -ForegroundColor White

# ---- controlli ------------------------------------------------------------

if (-not $SenzaRevit) {
    if (-not (Test-Path (Join-Path $CartellaRevit "RevitAPI.dll"))) {
        Ferma "Revit $AnnoRevit non risulta installato in $CartellaRevit. Questo file va eseguito sul computer dove Revit $AnnoRevit e' installato."
    }
    if (Get-Process -Name Revit -ErrorAction SilentlyContinue) {
        Ferma "Revit e' aperto. Chiudilo e ripeti il doppio clic su Installa.cmd."
    }
}

Passo "Strumenti di compilazione"
$sdk = $null
if (Get-Command dotnet -ErrorAction SilentlyContinue) { $sdk = (cmd /c "dotnet --list-sdks 2>nul") | Where-Object { $_ -match "^(8|9|1\d)\." } }
if (-not $sdk) {
    Write-Host "Manca l'SDK .NET 8 di Microsoft: lo installo con winget (qualche minuto)."
    if (-not (Get-Command winget -ErrorAction SilentlyContinue)) {
        Ferma "Manca anche winget. Installa a mano l'SDK .NET 8 da https://dotnet.microsoft.com/download/dotnet/8.0 e ripeti."
    }
    winget install --id Microsoft.DotNet.SDK.8 -e --accept-package-agreements --accept-source-agreements --disable-interactivity
    $env:Path = "$env:ProgramFiles\dotnet;$env:Path"
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { Ferma "L'SDK .NET 8 non si e' installato. Installalo a mano e ripeti." }
}
Write-Host "Presenti."

# ---- server ---------------------------------------------------------------

Passo "Server MCP"
$server = Join-Path $Destinazione "ClashMcp.Server.exe"
Compila "La compilazione del server" "publish `"$qui\src\ClashMcp.Server`" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:DebugType=none -o `"$Destinazione`" --nologo"
if (-not (Test-Path $server)) { Ferma "Il server non e' stato creato in $Destinazione." }
Write-Host "Installato: $server"

# ---- componente per Revit -------------------------------------------------

if (-not $SenzaRevit) {
    Passo "Componente per Revit $AnnoRevit"
    Compila "La compilazione del componente per Revit" "build `"$qui\src\ClashMcp.Revit`" -c Release -p:Deploy=true -p:RevitYear=$AnnoRevit -p:RevitApiDir=`"$CartellaRevit`" --nologo"
    Write-Host "Installato in $env:APPDATA\Autodesk\Revit\Addins\$AnnoRevit"
}

# ---- Claude Desktop -------------------------------------------------------

if (-not $SenzaClaude) {
    Passo "Collegamento a Claude Desktop"
    if (Collega-Claude $ConfigClaude $server) {
        Write-Host "Fatto. La configurazione di prima e' salvata in $ConfigClaude.prima-di-clash-mcp"
    } else {
        Write-Host "Non trovo la configurazione di Claude Desktop in $ConfigClaude" -ForegroundColor Yellow
        Write-Host "In Claude Desktop apri Impostazioni, Sviluppatore, Modifica configurazione e aggiungi:"
        Write-Host ('  "mcpServers": { "clash": { "command": "' + $server.Replace("\", "\\") + '" } }')
    }
}

Write-Host ""
Write-Host "INSTALLATO." -ForegroundColor Green
if (-not $SenzaRevit) {
    Write-Host "1. Apri Revit $AnnoRevit. Alla domanda sul componente Clash-MCP scegli 'Carica sempre'."
    Write-Host "2. Apri un modello: nella scheda Componenti aggiuntivi c'e' il pannello Clash-MCP."
}
if (-not $SenzaClaude) {
    Write-Host "3. Chiudi del tutto Claude Desktop (anche dall'icona vicino all'orologio) e riaprilo."
    Write-Host "4. Chiedi a Claude: 'Dimmi lo stato del modello aperto in Revit'."
}
