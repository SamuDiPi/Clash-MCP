# Installa Clash-MCP per l'utente corrente, senza diritti di amministratore:
#   1. il componente per Revit, in ogni Revit dal 2025 in poi che trova su questo computer;
#   2. l'estensione di Claude Desktop, cioe' il file Clash-MCP.mcpb, che viene aperto
#      alla fine perche' Claude Desktop chieda se installarlo.
#
# Lavora in due modi, e sceglie da solo:
#   - dal pacchetto pronto (accanto a questo file c'e' la cartella "pronto"): copia il
#     componente gia' compilato e usa l'estensione gia' fatta. Non serve nient'altro.
#   - dai sorgenti: compila qui, con le librerie del Revit installato. Serve l'SDK .NET 10 (o
#     quello piu' nuovo usato da Revit), che viene installato se manca. Con -Pacchetto crea anche il pacchetto pronto da dare
#     agli altri: e' l'unico modo di farlo, perche' il componente si compila solo dove c'e' Revit.
#
# Si avvia con un doppio clic su Installa.cmd o su Crea-pacchetto.cmd.
# Niente lettere accentate in questo file: PowerShell 5.1 le leggerebbe male.
# Attenzione ai nomi: per PowerShell $pacchetto e -Pacchetto sono la stessa variabile.

param(
    [string]$AnnoRevit = "",
    [string]$CartellaProgrammi = "",
    [string]$CartellaComponenti = "",
    [switch]$SenzaRevit,
    [switch]$SenzaClaude,
    [switch]$Pacchetto
)

$ErrorActionPreference = "Stop"
$qui = Split-Path -Parent $MyInvocation.MyCommand.Path
$registro = Join-Path $qui "installa-errori.txt"
# -AnnoRevit: solo quel Revit; vuoto, tutti quelli trovati. -CartellaProgrammi: dove stanno le
# cartelle "Revit <anno>". -CartellaComponenti: dove stanno le cartelle dei componenti, una per anno.
if ($CartellaProgrammi -eq "") { $CartellaProgrammi = "$env:ProgramFiles\Autodesk" }
if ($CartellaComponenti -eq "") { $CartellaComponenti = "$env:APPDATA\Autodesk\Revit\Addins" }
$pronto = Join-Path $qui "pronto"
$daPronto = Test-Path (Join-Path $pronto "versione.txt")
$fileEstensione = Join-Path $qui "Clash-MCP.mcpb"
$fileSbom = Join-Path $qui "sbom.cdx.json"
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

# I Revit installati su questo computer, dal piu' vecchio: le cartelle "Revit <anno>" che
# contengono la libreria RevitAPI.dll.
function Trova-Revit {
    $trovati = @()
    if (Test-Path $CartellaProgrammi) {
        foreach ($c in (Get-ChildItem $CartellaProgrammi -Directory | Where-Object { $_.Name -match '^Revit \d{4}$' })) {
            if (Test-Path (Join-Path $c.FullName "RevitAPI.dll")) {
                $trovati += [pscustomobject]@{ Anno = [int]($c.Name.Substring(6)); Cartella = $c.FullName; Net = 8; Componenti = "" }
            }
        }
    }
    return @($trovati | Sort-Object Anno)
}

# Come Compila, ma un errore non ferma tutto: serve quando un Revit non si lascia compilare e gli altri si'.
function Prova-Compila($argomenti, $file) {
    cmd /c "dotnet $argomenti > `"$file`" 2>&1"
    if ($LASTEXITCODE -ne 0) {
        Get-Content $file | Select-String -Pattern "error" | Select-Object -First 8 | ForEach-Object { Write-Host $_.Line }
        return $false
    }
    Remove-Item $file -ErrorAction SilentlyContinue
    return $true
}

Write-Host "Installazione di Clash-MCP" -ForegroundColor White
if ($daPronto) { Write-Host "Dal pacchetto pronto: non c'e' niente da compilare." }

# ---- controlli ------------------------------------------------------------

if ($Pacchetto -and $daPronto) { Ferma "Questo e' gia' un pacchetto pronto. Per crearne uno nuovo servono i sorgenti, scaricati da GitHub." }
if ($Pacchetto -and $SenzaRevit) { Ferma "Il pacchetto pronto contiene il componente per Revit: non si puo' creare con -SenzaRevit." }
if ($daPronto -and -not (Test-Path $fileEstensione)) { Ferma "Nel pacchetto manca il file Clash-MCP.mcpb. Estrai di nuovo tutto l'archivio e riprova." }

# Il componente e' scritto per i Revit che girano su .NET moderno: dal 2025 in poi.
$annoMinimo = 2025
$revit = @()
if (-not $SenzaRevit) {
    $tutti = Trova-Revit
    if ($AnnoRevit -ne "") {
        $tutti = @($tutti | Where-Object { "$($_.Anno)" -eq $AnnoRevit })
        if ($tutti.Count -eq 0) { Ferma "Revit $AnnoRevit non risulta installato in $CartellaProgrammi." }
    }
    if ($tutti.Count -eq 0) { Ferma "Revit non risulta installato in $CartellaProgrammi. Questo file va eseguito sul computer dove Revit e' installato." }
    foreach ($r in $tutti) {
        if ($r.Anno -lt $annoMinimo) { Write-Host "Revit $($r.Anno): non ancora supportato, serve Revit $annoMinimo o successivo. Lo salto." -ForegroundColor Yellow }
    }
    $revit = @($tutti | Where-Object { $_.Anno -ge $annoMinimo })
    if ($revit.Count -eq 0) { Ferma "Su questo computer c'e' solo un Revit precedente al $annoMinimo, che non e' ancora supportato." }
    if (Get-Process -Name Revit -ErrorAction SilentlyContinue) {
        Ferma "Revit e' aperto. Chiudilo e ripeti il doppio clic."
    }
    foreach ($r in $revit) {
        $r.Net = Leggi-NetDiRevit $r.Cartella
        $r.Componenti = Join-Path $CartellaComponenti "$($r.Anno)"
        Write-Host "Revit $($r.Anno): usa .NET $($r.Net)."
    }
}
$netRevit = 8
foreach ($r in $revit) { if ($r.Net -gt $netRevit) { $netRevit = $r.Net } }
# Il connettore usa .NET 10, ancora seguito da Microsoft per la sicurezza; il componente usa il .NET
# del Revit installato. Un SDK della generazione piu' alta compila per tutte e due.
$netSdk = 10
if ($netRevit -gt $netSdk) { $netSdk = $netRevit }

if (-not $daPronto) {
    Passo "Strumenti di compilazione"
    $sdk = $null
    if (Get-Command dotnet -ErrorAction SilentlyContinue) {
        $sdk = (cmd /c "dotnet --list-sdks 2>nul") | Where-Object { $_ -match "^(\d+)\." -and [int]$Matches[1] -ge $netSdk }
    }
    if (-not $sdk) {
        Write-Host "Manca l'SDK .NET $netSdk di Microsoft: lo installo con winget (qualche minuto)."
        if (-not (Get-Command winget -ErrorAction SilentlyContinue)) {
            Ferma "Manca anche winget. Installa a mano l'SDK .NET $netSdk da https://dotnet.microsoft.com/download/dotnet/$netSdk.0 e ripeti."
        }
        winget install --id "Microsoft.DotNet.SDK.$netSdk" -e --accept-package-agreements --accept-source-agreements --disable-interactivity
        $env:Path = "$env:ProgramFiles\dotnet;$env:Path"
        $sdk = $null
        if (Get-Command dotnet -ErrorAction SilentlyContinue) {
            $sdk = (cmd /c "dotnet --list-sdks 2>nul") | Where-Object { $_ -match "^(\d+)\." -and [int]$Matches[1] -ge $netSdk }
        }
        if (-not $sdk) { Ferma "L'SDK .NET $netSdk non si e' installato. Installalo a mano da https://dotnet.microsoft.com/download/dotnet/$netSdk.0 e ripeti." }
    }
    Write-Host "Presenti."
}

# ---- estensione di Claude Desktop -----------------------------------------

# Un file .mcpb e' un archivio zip con manifest.json e il programma del server: Claude
# Desktop lo installa con un doppio clic e lo elenca tra le estensioni.
Passo "Estensione di Claude Desktop"
if ($daPronto) {
    $versione = (Get-Content (Join-Path $pronto "versione.txt") | Select-Object -First 1)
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
        # L'elenco dei componenti (SBOM), dai dati di questa compilazione.
        $global:LASTEXITCODE = 0
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $qui "strumenti\sbom.ps1") -Uscita $fileSbom -Radice $qui
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path $fileSbom)) { Ferma "L'elenco dei componenti non e' stato creato: leggi il messaggio qui sopra." }
        # Con il programma vanno la licenza di Clash-MCP, gli avvisi sui componenti di terzi e la
        # licenza e gli avvisi del motore .NET che il programma contiene, presi dal .NET usato qui.
        $voci = @(
            @("$lavoro\manifest.json", "manifest.json"),
            @($server, "server/ClashMcp.Server.exe"),
            @((Join-Path $qui "LICENSE"), "LICENSE.txt"),
            @((Join-Path $qui "THIRD-PARTY-NOTICES.txt"), "THIRD-PARTY-NOTICES.txt"),
            @($fileSbom, "sbom.cdx.json")
        )
        $radiceNet = Split-Path -Parent (Get-Command dotnet).Source
        foreach ($nota in @("LICENSE.txt", "ThirdPartyNotices.txt")) {
            $fileNota = Join-Path $radiceNet $nota
            if (Test-Path $fileNota) { $voci += ,@($fileNota, "licenze/dotnet-$nota") }
            else { Ferma "Manca il file $fileNota del .NET installato: serve per accompagnare il programma con la licenza del motore .NET." }
        }
        Crea-Archivio $fileEstensione $voci
    } finally {
        Remove-Item $lavoro -Recurse -Force -ErrorAction SilentlyContinue
    }
    Write-Host "Creata: $fileEstensione (versione $versione)"
}

# ---- componente per Revit -------------------------------------------------

# Uno per ogni Revit trovato: ognuno ha le sue librerie e la sua cartella dei componenti.
# Se uno non riesce gli altri vanno avanti, e alla fine si dice quali.
$installati = @()
$falliti = @()
foreach ($r in $revit) {
    Passo "Componente per Revit $($r.Anno)"
    $componente = Join-Path $r.Componenti "ClashMcp"
    if ($daPronto) {
        $origine = Join-Path $pronto "revit\$($r.Anno)"
        if (-not (Test-Path (Join-Path $origine "ClashMcp\ClashMcp.Revit.dll"))) {
            Write-Host "Questo pacchetto non contiene il componente per Revit $($r.Anno): va creato su un computer che ha quel Revit." -ForegroundColor Yellow
            $falliti += $r.Anno; continue
        }
        $netPacchetto = 8
        if (Test-Path (Join-Path $origine "net.txt")) { $netPacchetto = [int](Get-Content (Join-Path $origine "net.txt") | Select-Object -First 1) }
        if ($netPacchetto -gt $r.Net) {
            Write-Host "Il pacchetto e' fatto per un Revit $($r.Anno) che usa .NET $netPacchetto, mentre quello installato qui usa .NET $($r.Net). Aggiorna Revit $($r.Anno) all'ultimo aggiornamento, oppure chiedi un pacchetto creato su un Revit come il tuo." -ForegroundColor Yellow
            $falliti += $r.Anno; continue
        }
        New-Item -ItemType Directory -Force $componente | Out-Null
        Copy-Item (Join-Path $origine "ClashMcp\*") $componente -Force
        Copy-Item (Join-Path $origine "ClashMcp.addin") $r.Componenti -Force
        Get-ChildItem $componente | Unblock-File -ErrorAction SilentlyContinue
        Unblock-File (Join-Path $r.Componenti "ClashMcp.addin") -ErrorAction SilentlyContinue
    } else {
        $errori = Join-Path $qui "installa-errori-$($r.Anno).txt"
        $riuscita = Prova-Compila "build `"$qui\src\ClashMcp.Revit`" -c Release -p:Deploy=true -p:RevitYear=$($r.Anno) -p:RevitNet=$($r.Net) -p:TreatWarningsAsErrors=false -p:RevitApiDir=`"$($r.Cartella)`" -p:AddinsDir=`"$($r.Componenti)`" --nologo" $errori
        if (-not $riuscita) {
            Write-Host "La compilazione per Revit $($r.Anno) non e' riuscita. I dettagli sono nel file $errori : mandalo a chi segue il progetto." -ForegroundColor Yellow
            $falliti += $r.Anno; continue
        }
    }
    if (-not (Test-Path (Join-Path $componente "ClashMcp.Revit.dll"))) {
        Write-Host "Il componente non e' stato copiato in $componente." -ForegroundColor Yellow
        $falliti += $r.Anno; continue
    }
    Write-Host "Installato in $($r.Componenti)"
    $installati += $r
}
if (-not $SenzaRevit -and $installati.Count -eq 0) { Ferma "Il componente non e' stato installato in nessun Revit." }

# ---- pacchetto pronto per gli altri ---------------------------------------

# Dentro ci sono l'estensione e i componenti appena compilati su questo computer, uno per ogni
# Revit, e questo stesso file, che trovando la cartella "pronto" li usa invece di compilare.
# Le librerie di Revit non ci sono: il componente le trova nel Revit di chi lo installa.
$archivio = Join-Path $qui "Clash-MCP-$versione.zip"
if ($Pacchetto) {
    Passo "Pacchetto pronto"
    $note = Join-Path $env:TEMP ("clash-mcp-note-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Force $note | Out-Null
    [IO.File]::WriteAllText((Join-Path $note "versione.txt"), $versione)
    try {
        $voci = @(
            @((Join-Path $qui "Installa.cmd"), "Installa.cmd"),
            @((Join-Path $qui "installa.ps1"), "installa.ps1"),
            @((Join-Path $qui "Disinstalla.cmd"), "Disinstalla.cmd"),
            @((Join-Path $qui "disinstalla.ps1"), "disinstalla.ps1"),
            @((Join-Path $qui "LICENSE"), "LICENSE.txt"),
            @((Join-Path $qui "THIRD-PARTY-NOTICES.txt"), "THIRD-PARTY-NOTICES.txt"),
            @((Join-Path $qui "SECURITY.md"), "SECURITY.md"),
            @((Join-Path $qui "PRIVACY.md"), "PRIVACY.md"),
            @((Join-Path $qui "CHANGELOG.md"), "NOVITA.md"),
            @($fileSbom, "sbom.cdx.json"),
            @((Join-Path $qui "LEGGIMI-pacchetto.txt"), "LEGGIMI.txt"),
            @($fileEstensione, "Clash-MCP.mcpb"),
            @((Join-Path $note "versione.txt"), "pronto/versione.txt")
        )
        foreach ($r in $installati) {
            $notaNet = Join-Path $note "net-$($r.Anno).txt"
            [IO.File]::WriteAllText($notaNet, "$($r.Net)")
            $voci += ,@($notaNet, "pronto/revit/$($r.Anno)/net.txt")
            $voci += ,@((Join-Path $r.Componenti "ClashMcp.addin"), "pronto/revit/$($r.Anno)/ClashMcp.addin")
            foreach ($file in Get-ChildItem (Join-Path $r.Componenti "ClashMcp") -File) { $voci += ,@($file.FullName, "pronto/revit/$($r.Anno)/ClashMcp/$($file.Name)") }
        }
        Crea-Archivio $archivio $voci
    } finally {
        Remove-Item $note -Recurse -Force -ErrorAction SilentlyContinue
    }
    Write-Host "Creato: $archivio (per Revit $(($installati | ForEach-Object { $_.Anno }) -join ', '))"
}

# ---- fine -----------------------------------------------------------------

Write-Host ""
Write-Host "INSTALLATO." -ForegroundColor Green
if ($falliti.Count -gt 0) { Write-Host "Non installato per Revit $($falliti -join ', '): vedi sopra." -ForegroundColor Yellow }
$n = 1
if (-not $SenzaRevit) {
    $anni = ($installati | ForEach-Object { $_.Anno }) -join ", "
    Write-Host "$n. Apri Revit ($anni). Alla domanda sul componente Clash-MCP scegli 'Carica sempre'."; $n++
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
        Write-Host "$n. Apri Claude Desktop, vai in Impostazioni, Estensioni, e trascina li' il file $fileEstensione"; $n++
    }
    Write-Host "$n. Con un modello aperto in Revit, scrivi a Claude: 'Da dove comincio?'"
}
if ($Pacchetto) {
    Write-Host ""
    Write-Host "Il pacchetto da dare agli altri e' $archivio" -ForegroundColor White
    Write-Host "Prima di darlo a qualcuno controlla su questo computer che l'Autoprova sia superata."
}
exit 0
