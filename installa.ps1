# Installa Clash-MCP per l'utente corrente, senza diritti di amministratore:
#   1. il componente per Revit;
#   2. l'estensione di Claude Desktop, cioe' il file Clash-MCP.mcpb, che viene aperto
#      alla fine perche' Claude Desktop chieda se installarlo.
#
# Lavora in due modi, e sceglie da solo:
#   - dal pacchetto pronto (accanto a questo file c'e' la cartella "pronto"): copia il
#     componente gia' compilato e usa l'estensione gia' fatta. Non serve nient'altro.
#   - dai sorgenti: compila qui, con le librerie del Revit installato. Serve l'SDK .NET della
#     generazione usata da quel Revit (8 oppure 10), che viene installato se manca. Con -Pacchetto crea anche il pacchetto pronto da dare
#     agli altri: e' l'unico modo di farlo, perche' il componente si compila solo dove c'e' Revit.
#
# Si avvia con un doppio clic su Installa.cmd o su Crea-pacchetto.cmd.
# Niente lettere accentate in questo file: PowerShell 5.1 le leggerebbe male.
# Attenzione ai nomi: per PowerShell $pacchetto e -Pacchetto sono la stessa variabile.

param(
    [string]$AnnoRevit = "2025",
    [string]$CartellaRevit = "",
    [string]$CartellaComponenti = "",
    [switch]$SenzaRevit,
    [switch]$SenzaClaude,
    [switch]$Pacchetto
)

$ErrorActionPreference = "Stop"
$qui = Split-Path -Parent $MyInvocation.MyCommand.Path
$registro = Join-Path $qui "installa-errori.txt"
if ($CartellaRevit -eq "") { $CartellaRevit = "C:\Program Files\Autodesk\Revit $AnnoRevit" }
if ($CartellaComponenti -eq "") { $CartellaComponenti = "$env:APPDATA\Autodesk\Revit\Addins\$AnnoRevit" }
$pronto = Join-Path $qui "pronto"
$daPronto = Test-Path (Join-Path $pronto "revit\ClashMcp\ClashMcp.Revit.dll")
$fileEstensione = Join-Path $qui "Clash-MCP.mcpb"
$configClaude = "$env:APPDATA\Claude\claude_desktop_config.json"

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

# Il componente va compilato per il .NET su cui gira il Revit installato, che cambia con gli
# aggiornamenti: lo dice la libreria di Revit stessa, nei suoi riferimenti. Viene solo letta.
function Leggi-NetDiRevit($cartella) {
    try {
        $libreria = [Reflection.Assembly]::ReflectionOnlyLoadFrom((Join-Path $cartella "RevitAPI.dll"))
        $riferimento = $libreria.GetReferencedAssemblies() | Where-Object { $_.Name -eq "System.Runtime" } | Select-Object -First 1
        if ($riferimento -and $riferimento.Version.Major -ge 8) { return [int]$riferimento.Version.Major }
    } catch { }
    return 8
}

Write-Host "Installazione di Clash-MCP" -ForegroundColor White
if ($daPronto) { Write-Host "Dal pacchetto pronto: non c'e' niente da compilare." }

# ---- controlli ------------------------------------------------------------

if ($Pacchetto -and $daPronto) { Ferma "Questo e' gia' un pacchetto pronto. Per crearne uno nuovo servono i sorgenti, scaricati da GitHub." }
if ($Pacchetto -and $SenzaRevit) { Ferma "Il pacchetto pronto contiene il componente per Revit: non si puo' creare con -SenzaRevit." }
if ($daPronto -and -not (Test-Path $fileEstensione)) { Ferma "Nel pacchetto manca il file Clash-MCP.mcpb. Estrai di nuovo tutto l'archivio e riprova." }

if (-not $SenzaRevit) {
    if (-not (Test-Path (Join-Path $CartellaRevit "RevitAPI.dll"))) {
        Ferma "Revit $AnnoRevit non risulta installato in $CartellaRevit. Questo file va eseguito sul computer dove Revit $AnnoRevit e' installato."
    }
    if (Get-Process -Name Revit -ErrorAction SilentlyContinue) {
        Ferma "Revit e' aperto. Chiudilo e ripeti il doppio clic."
    }
}

$netRevit = 8
if (-not $SenzaRevit) {
    $netRevit = Leggi-NetDiRevit $CartellaRevit
    Write-Host "Il Revit installato usa .NET $netRevit."
}
if ($daPronto -and -not $SenzaRevit) {
    $netPacchetto = 8
    if (Test-Path (Join-Path $pronto "net.txt")) { $netPacchetto = [int](Get-Content (Join-Path $pronto "net.txt") | Select-Object -First 1) }
    if ($netPacchetto -gt $netRevit) {
        Ferma "Questo pacchetto e' fatto per un Revit $AnnoRevit che usa .NET $netPacchetto, mentre quello installato qui usa .NET $netRevit. Aggiorna Revit $AnnoRevit all'ultimo aggiornamento, oppure chiedi un pacchetto creato su un Revit come il tuo."
    }
}

if (-not $daPronto) {
    Passo "Strumenti di compilazione"
    # Serve un SDK almeno della generazione del .NET di Revit: uno piu' nuovo compila anche per le precedenti.
    $sdk = $null
    if (Get-Command dotnet -ErrorAction SilentlyContinue) {
        $sdk = (cmd /c "dotnet --list-sdks 2>nul") | Where-Object { $_ -match "^(\d+)\." -and [int]$Matches[1] -ge $netRevit }
    }
    if (-not $sdk) {
        Write-Host "Manca l'SDK .NET $netRevit di Microsoft: lo installo con winget (qualche minuto)."
        if (-not (Get-Command winget -ErrorAction SilentlyContinue)) {
            Ferma "Manca anche winget. Installa a mano l'SDK .NET $netRevit da https://dotnet.microsoft.com/download/dotnet/$netRevit.0 e ripeti."
        }
        winget install --id "Microsoft.DotNet.SDK.$netRevit" -e --accept-package-agreements --accept-source-agreements --disable-interactivity
        $env:Path = "$env:ProgramFiles\dotnet;$env:Path"
        $sdk = $null
        if (Get-Command dotnet -ErrorAction SilentlyContinue) {
            $sdk = (cmd /c "dotnet --list-sdks 2>nul") | Where-Object { $_ -match "^(\d+)\." -and [int]$Matches[1] -ge $netRevit }
        }
        if (-not $sdk) { Ferma "L'SDK .NET $netRevit non si e' installato. Installalo a mano da https://dotnet.microsoft.com/download/dotnet/$netRevit.0 e ripeti." }
    }
    Write-Host "Presenti."
}

# ---- estensione di Claude Desktop -----------------------------------------

# Un file .mcpb e' un archivio zip con manifest.json e il programma del server: Claude
# Desktop lo installa con un doppio clic e lo elenca tra le estensioni.
Passo "Estensione di Claude Desktop"
if ($daPronto) {
    $versione = ""
    if (Test-Path (Join-Path $pronto "versione.txt")) { $versione = (Get-Content (Join-Path $pronto "versione.txt") | Select-Object -First 1) }
    # Un file arrivato da internet porta un segno che fa comparire avvisi a ogni avvio.
    Unblock-File $fileEstensione -ErrorAction SilentlyContinue
    Write-Host "Pronta: $fileEstensione (versione $versione)"
} else {
    $lavoro = Join-Path $env:TEMP ("clash-mcp-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Force $lavoro | Out-Null
    try {
        Compila "La compilazione del server" "publish `"$qui\src\ClashMcp.Server`" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:DebugType=none -o `"$lavoro\server`" --nologo"
        $server = Join-Path $lavoro "server\ClashMcp.Server.exe"
        if (-not (Test-Path $server)) { Ferma "Il programma del server non e' stato creato." }
        $versione = (& $server --version | Select-Object -First 1)
        if (-not $versione) { Ferma "Il programma del server non risponde." }
        # Il manifesto lo scrive il programma stesso, dalle tabelle che pubblica. L'uscita va
        # dritta nel file, cosi' PowerShell non ne cambia la codifica.
        Start-Process -FilePath $server -ArgumentList "--manifest" -RedirectStandardOutput "$lavoro\manifest.json" -NoNewWindow -Wait
        if (-not (Test-Path "$lavoro\manifest.json") -or (Get-Item "$lavoro\manifest.json").Length -eq 0) { Ferma "Il programma non ha scritto il manifesto dell'estensione." }
        Crea-Archivio $fileEstensione @(@("$lavoro\manifest.json", "manifest.json"), @($server, "server/ClashMcp.Server.exe"))
    } finally {
        Remove-Item $lavoro -Recurse -Force -ErrorAction SilentlyContinue
    }
    Write-Host "Creata: $fileEstensione (versione $versione)"
}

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
        Compila "La compilazione del componente per Revit" "build `"$qui\src\ClashMcp.Revit`" -c Release -p:Deploy=true -p:RevitYear=$AnnoRevit -p:RevitNet=$netRevit -p:TreatWarningsAsErrors=false -p:RevitApiDir=`"$CartellaRevit`" -p:AddinsDir=`"$CartellaComponenti`" --nologo"
    }
    if (-not (Test-Path (Join-Path $componente "ClashMcp.Revit.dll"))) { Ferma "Il componente non e' stato copiato in $componente." }
    Write-Host "Installato in $CartellaComponenti"
}

# ---- pacchetto pronto per gli altri ---------------------------------------

# Dentro ci sono l'estensione e il componente appena compilati su questo computer, e questo
# stesso file, che trovando la cartella "pronto" li usa invece di compilare. Le librerie di
# Revit non ci sono: il componente le trova nel Revit di chi lo installa.
$archivio = Join-Path $qui "Clash-MCP-$versione.zip"
if ($Pacchetto) {
    Passo "Pacchetto pronto"
    $nota = Join-Path $env:TEMP ("clash-mcp-versione-" + [guid]::NewGuid().ToString("N") + ".txt")
    $notaNet = Join-Path $env:TEMP ("clash-mcp-net-" + [guid]::NewGuid().ToString("N") + ".txt")
    [IO.File]::WriteAllText($nota, $versione)
    [IO.File]::WriteAllText($notaNet, "$netRevit")
    try {
        $voci = @(
            @((Join-Path $qui "Installa.cmd"), "Installa.cmd"),
            @((Join-Path $qui "installa.ps1"), "installa.ps1"),
            @((Join-Path $qui "Disinstalla.cmd"), "Disinstalla.cmd"),
            @((Join-Path $qui "disinstalla.ps1"), "disinstalla.ps1"),
            @((Join-Path $qui "LICENSE"), "LICENSE.txt"),
            @((Join-Path $qui "LEGGIMI-pacchetto.txt"), "LEGGIMI.txt"),
            @($fileEstensione, "Clash-MCP.mcpb"),
            @($nota, "pronto/versione.txt"),
            @($notaNet, "pronto/net.txt"),
            @((Join-Path $CartellaComponenti "ClashMcp.addin"), "pronto/revit/ClashMcp.addin")
        )
        foreach ($file in Get-ChildItem $componente -File) { $voci += ,@($file.FullName, "pronto/revit/ClashMcp/$($file.Name)") }
        Crea-Archivio $archivio $voci
    } finally {
        Remove-Item $nota, $notaNet -Force -ErrorAction SilentlyContinue
    }
    Write-Host "Creato: $archivio"
}

# ---- fine -----------------------------------------------------------------

Write-Host ""
Write-Host "INSTALLATO." -ForegroundColor Green
$n = 1
if (-not $SenzaRevit) {
    Write-Host "$n. Apri Revit $AnnoRevit. Alla domanda sul componente Clash-MCP scegli 'Carica sempre'."; $n++
    Write-Host "$n. Apri un modello: nella scheda Componenti aggiuntivi c'e' il pannello Clash-MCP. Premi Autoprova."; $n++
}
if (-not $SenzaClaude) {
    # Una versione vecchia scriveva il server nella configurazione: con l'estensione sarebbe doppio.
    if ((Test-Path $configClaude) -and ([IO.File]::ReadAllText($configClaude) -match '"clash"\s*:')) {
        Write-Host "Attenzione: nella configurazione di Claude Desktop c'e' un server 'clash' messo da una versione precedente." -ForegroundColor Yellow
        Write-Host "Togli quella voce da $configClaude, altrimenti il server compare due volte."
    }
    $aperta = $false
    try { Start-Process $fileEstensione; $aperta = $true } catch { }
    if ($aperta) {
        Write-Host "$n. Si e' aperto Claude Desktop con la richiesta di installare l'estensione Clash-MCP: conferma."; $n++
    } else {
        Write-Host "$n. Apri Claude Desktop, vai in Impostazioni, Estensioni, e trascina li' il file Clash-MCP.mcpb che trovi in questa cartella."; $n++
    }
    Write-Host "$n. Con un modello aperto in Revit, scrivi a Claude: 'Da dove comincio?'"
}
if ($Pacchetto) {
    Write-Host ""
    Write-Host "Il pacchetto da dare agli altri e' $archivio" -ForegroundColor White
    Write-Host "Prima di darlo a qualcuno controlla su questo computer che l'Autoprova sia superata."
}
