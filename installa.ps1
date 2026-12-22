# Installa Clash-MCP per l'utente corrente, senza diritti di amministratore:
#   1. il server MCP, come programma unico che non richiede altro;
#   2. il componente per Revit;
#   3. il collegamento in Claude Desktop, scrivendo nella sua configurazione oppure,
#      con -Estensione, creando il pacchetto Clash-MCP.mcpb da aprire con un doppio clic.
#
# Lavora in due modi, e sceglie da solo:
#   - dal pacchetto pronto (accanto a questo file c'e' la cartella "pronto"): copia i
#     programmi gia' compilati. Non serve nient'altro sul computer.
#   - dai sorgenti: compila qui, con le librerie del Revit installato. Serve l'SDK .NET 8,
#     che viene installato se manca. Con -Pacchetto crea anche il pacchetto pronto da dare
#     agli altri: e' l'unico modo di farlo, perche' il componente si compila solo dove c'e' Revit.
#
# Si avvia con un doppio clic su Installa.cmd, Installa-estensione.cmd o Crea-pacchetto.cmd.
# Niente lettere accentate in questo file: PowerShell 5.1 le leggerebbe male.

param(
    [string]$AnnoRevit = "2025",
    [string]$CartellaRevit = "",
    [string]$CartellaComponenti = "",
    [string]$ConfigClaude = "$env:APPDATA\Claude\claude_desktop_config.json",
    [string]$Destinazione = "$env:LOCALAPPDATA\Clash-MCP",
    [switch]$SenzaRevit,
    [switch]$SenzaClaude,
    [switch]$Estensione,
    [switch]$Pacchetto
)

$ErrorActionPreference = "Stop"
$qui = Split-Path -Parent $MyInvocation.MyCommand.Path
$registro = Join-Path $qui "installa-errori.txt"
if ($CartellaRevit -eq "") { $CartellaRevit = "C:\Program Files\Autodesk\Revit $AnnoRevit" }
if ($CartellaComponenti -eq "") { $CartellaComponenti = "$env:APPDATA\Autodesk\Revit\Addins\$AnnoRevit" }
$pronto = Join-Path $qui "pronto"
$daPronto = Test-Path (Join-Path $pronto "server\ClashMcp.Server.exe")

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

# Crea un archivio zip dai file indicati. I nomi dentro l'archivio vanno scritti a mano con la
# barra dritta: lasciando fare a PowerShell 5.1 escono con la barra rovesciata, che altri
# programmi non leggono. $voci e' un elenco di coppie (file, nome nell'archivio).
function Crea-Archivio($archivio, $voci) {
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (Test-Path $archivio) { Remove-Item $archivio -Force }
    $zip = [IO.Compression.ZipFile]::Open($archivio, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($voce in $voci) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $voce[0], $voce[1]) | Out-Null
        }
    } finally {
        $zip.Dispose()
    }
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
if ($daPronto) { Write-Host "Dal pacchetto pronto: non c'e' niente da compilare." }

# ---- controlli ------------------------------------------------------------

if ($Pacchetto -and $daPronto) { Ferma "Questo e' gia' un pacchetto pronto. Per crearne uno nuovo servono i sorgenti, scaricati da GitHub." }
if ($Pacchetto -and $SenzaRevit) { Ferma "Il pacchetto pronto contiene il componente per Revit: non si puo' creare con -SenzaRevit." }

if (-not $SenzaRevit) {
    if (-not (Test-Path (Join-Path $CartellaRevit "RevitAPI.dll"))) {
        Ferma "Revit $AnnoRevit non risulta installato in $CartellaRevit. Questo file va eseguito sul computer dove Revit $AnnoRevit e' installato."
    }
    if (Get-Process -Name Revit -ErrorAction SilentlyContinue) {
        Ferma "Revit e' aperto. Chiudilo e ripeti il doppio clic."
    }
}

if (-not $daPronto) {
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
}

# ---- server ---------------------------------------------------------------

Passo "Server MCP"
$server = Join-Path $Destinazione "ClashMcp.Server.exe"
if ($daPronto) {
    New-Item -ItemType Directory -Force $Destinazione | Out-Null
    Copy-Item (Join-Path $pronto "server\ClashMcp.Server.exe") $server -Force
    # Un file arrivato da internet porta un segno che fa comparire avvisi a ogni avvio.
    Unblock-File $server -ErrorAction SilentlyContinue
} else {
    Compila "La compilazione del server" "publish `"$qui\src\ClashMcp.Server`" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:DebugType=none -o `"$Destinazione`" --nologo"
}
if (-not (Test-Path $server)) { Ferma "Il server non e' stato creato in $Destinazione." }
$versione = (& $server --version | Select-Object -First 1)
if (-not $versione) { Ferma "Il server installato non risponde: $server" }
Write-Host "Installato: $server (versione $versione)"

# ---- componente per Revit -------------------------------------------------

$componente = Join-Path $CartellaComponenti "ClashMcp"
if (-not $SenzaRevit) {
    Passo "Componente per Revit $AnnoRevit"
    if ($daPronto) {
        New-Item -ItemType Directory -Force $componente | Out-Null
        Copy-Item (Join-Path $pronto "revit\ClashMcp\*") $componente -Force
        Copy-Item (Join-Path $pronto "revit\ClashMcp.addin") $CartellaComponenti -Force
        Get-ChildItem $componente | Unblock-File -ErrorAction SilentlyContinue
        Unblock-File (Join-Path $CartellaComponenti "ClashMcp.addin") -ErrorAction SilentlyContinue
    } else {
        Compila "La compilazione del componente per Revit" "build `"$qui\src\ClashMcp.Revit`" -c Release -p:Deploy=true -p:RevitYear=$AnnoRevit -p:RevitApiDir=`"$CartellaRevit`" -p:AddinsDir=`"$CartellaComponenti`" --nologo"
    }
    if (-not (Test-Path (Join-Path $componente "ClashMcp.Revit.dll"))) { Ferma "Il componente non e' stato copiato in $componente." }
    Write-Host "Installato in $CartellaComponenti"
}

# ---- pacchetto per Claude Desktop ------------------------------------------

# Un pacchetto .mcpb e' un archivio zip con manifest.json e il programma: Claude Desktop lo
# installa con un doppio clic, senza che nessuno tocchi il suo file di configurazione.
$fileEstensione = Join-Path $qui "Clash-MCP.mcpb"
if ($Estensione) {
    Passo "Pacchetto per Claude Desktop"
    $lavoro = Join-Path $env:TEMP ("clash-mcpb-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Force $lavoro | Out-Null
    try {
        # Il manifesto lo scrive il programma stesso, dalle tabelle che pubblica. L'uscita va
        # dritta nel file, cosi' PowerShell non ne cambia la codifica.
        Start-Process -FilePath $server -ArgumentList "--manifest" -RedirectStandardOutput "$lavoro\manifest.json" -NoNewWindow -Wait
        if (-not (Test-Path "$lavoro\manifest.json") -or (Get-Item "$lavoro\manifest.json").Length -eq 0) { Ferma "Il programma non ha scritto il manifesto del pacchetto." }
        Crea-Archivio $fileEstensione @(@("$lavoro\manifest.json", "manifest.json"), @($server, "server/ClashMcp.Server.exe"))
    } finally {
        Remove-Item $lavoro -Recurse -Force -ErrorAction SilentlyContinue
    }
    Write-Host "Creato: $fileEstensione"
    if ((Test-Path $ConfigClaude) -and ([IO.File]::ReadAllText($ConfigClaude) -match '"clash"\s*:')) {
        Write-Host "Attenzione: nella configurazione di Claude Desktop c'e' gia' un server 'clash' messo da Installa.cmd." -ForegroundColor Yellow
        Write-Host "Con il pacchetto diventerebbe doppio: togli quella voce da $ConfigClaude prima di aprire il pacchetto."
    }
}

# ---- Claude Desktop -------------------------------------------------------

if (-not $SenzaClaude -and -not $Estensione) {
    Passo "Collegamento a Claude Desktop"
    if (Collega-Claude $ConfigClaude $server) {
        Write-Host "Fatto. La configurazione di prima e' salvata in $ConfigClaude.prima-di-clash-mcp"
    } else {
        Write-Host "Non trovo la configurazione di Claude Desktop in $ConfigClaude" -ForegroundColor Yellow
        Write-Host "In Claude Desktop apri Impostazioni, Sviluppatore, Modifica configurazione e aggiungi:"
        Write-Host ('  "mcpServers": { "clash": { "command": "' + $server.Replace("\", "\\") + '" } }')
    }
}

# ---- pacchetto pronto per gli altri ---------------------------------------

# Dentro ci sono i programmi appena compilati su questo computer e questo stesso file, che
# trovando la cartella "pronto" li copia invece di compilare. Le librerie di Revit non ci sono:
# il componente le trova nel Revit di chi lo installa.
$archivio = Join-Path $qui "Clash-MCP-$versione.zip"
if ($Pacchetto) {
    Passo "Pacchetto pronto"
    $voci = @(
        @((Join-Path $qui "Installa.cmd"), "Installa.cmd"),
        @((Join-Path $qui "Installa-estensione.cmd"), "Installa-estensione.cmd"),
        @((Join-Path $qui "installa.ps1"), "installa.ps1"),
        @((Join-Path $qui "LICENSE"), "LICENSE.txt"),
        @((Join-Path $qui "LEGGIMI-pacchetto.txt"), "LEGGIMI.txt"),
        @($server, "pronto/server/ClashMcp.Server.exe"),
        @((Join-Path $CartellaComponenti "ClashMcp.addin"), "pronto/revit/ClashMcp.addin")
    )
    foreach ($file in Get-ChildItem $componente -File) { $voci += ,@($file.FullName, "pronto/revit/ClashMcp/$($file.Name)") }
    Crea-Archivio $archivio $voci
    Write-Host "Creato: $archivio"
}

Write-Host ""
Write-Host "INSTALLATO." -ForegroundColor Green
if (-not $SenzaRevit) {
    Write-Host "1. Apri Revit $AnnoRevit. Alla domanda sul componente Clash-MCP scegli 'Carica sempre'."
    Write-Host "2. Apri un modello: nella scheda Componenti aggiuntivi c'e' il pannello Clash-MCP. Premi Autoprova."
}
if ($Estensione) {
    Write-Host "3. Fai doppio clic su Clash-MCP.mcpb, in questa cartella: Claude Desktop chiede se installarlo."
    Write-Host "4. Con un modello aperto in Revit, scrivi a Claude: 'Da dove comincio?'"
} elseif (-not $SenzaClaude) {
    Write-Host "3. Chiudi del tutto Claude Desktop (anche dall'icona vicino all'orologio) e riaprilo."
    Write-Host "4. Con un modello aperto in Revit, scrivi a Claude: 'Da dove comincio?'"
}
if ($Pacchetto) {
    Write-Host ""
    Write-Host "Il pacchetto da dare agli altri e' $archivio" -ForegroundColor White
    Write-Host "Prima di darlo a qualcuno controlla su questo computer che l'Autoprova sia superata."
}
