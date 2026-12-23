# Scrive l'elenco dei componenti di Clash-MCP (SBOM) nel formato CycloneDX 1.6, in JSON.
#
# Legge i dati che la compilazione del server lascia in obj\project.assets.json: i pacchetti usati,
# il motore .NET incluso nel programma e il nucleo. Ci aggiunge il componente per Revit e, come
# "escluse", le librerie di Revit, che il componente usa dal Revit installato e che non distribuiamo.
# Va lanciato dopo "dotnet publish" del server per win-x64, come fanno installa.ps1 e le prove su GitHub.
#
#   powershell -NoProfile -File strumenti\sbom.ps1 -Uscita sbom.cdx.json
#
# Non usa programmi di terzi. Niente lettere accentate in questo file: PowerShell 5.1 le leggerebbe male.

param(
    [Parameter(Mandatory = $true)][string]$Uscita,
    [string]$Radice = "",
    [string]$Piattaforma = "win-x64"
)

$ErrorActionPreference = "Stop"
if ($Radice -eq "") { $Radice = Split-Path -Parent $PSScriptRoot }

function Ferma($testo) { Write-Host "SBOM NON CREATO: $testo" -ForegroundColor Red; exit 1 }

$assetsFile = Join-Path $Radice "src\ClashMcp.Server\obj\project.assets.json"
if (-not (Test-Path $assetsFile)) { Ferma "Manca $assetsFile : compila prima il server con dotnet publish -r $Piattaforma." }
$assets = Get-Content $assetsFile -Raw -Encoding UTF8 | ConvertFrom-Json

$props = Get-Content (Join-Path $Radice "Directory.Build.props") -Raw
$m = [regex]::Match($props, "<Version>([^<]+)</Version>")
if (-not $m.Success) { Ferma "Non trovo la versione in Directory.Build.props." }
$versione = $m.Groups[1].Value

# Il componente per Revit non viene compilato dove manca Revit: si controlla che non usi pacchetti,
# altrimenti questo elenco sarebbe incompleto.
$revitProj = Join-Path $Radice "src\ClashMcp.Revit\ClashMcp.Revit.csproj"
if ((Get-Content $revitProj -Raw) -match "<PackageReference") {
    Ferma "Il componente per Revit usa dei pacchetti: questo script va aggiornato perche' li elenchi."
}

$repo = "https://github.com/SamuDiPi/Clash-MCP"
$mit = @(@{ license = @{ id = "MIT" } })
$microsoft = @{ name = "Microsoft Corporation"; url = @("https://dotnet.microsoft.com") }
$noi = @{ name = "SamuDiPi"; url = @($repo) }

$target = $null
foreach ($t in $assets.targets.PSObject.Properties) { if ($t.Name -like "*/$Piattaforma") { $target = $t.Value; $quadro = ($t.Name -split "/")[0] } }
if ($null -eq $target) { Ferma "La compilazione non e' per $Piattaforma : lancia dotnet publish -r $Piattaforma." }

$componenti = @()
$usati = @()

# Il nucleo e gli altri progetti nostri.
foreach ($voce in $target.PSObject.Properties) {
    $nome, $ver = $voce.Name -split "/", 2
    if ($voce.Value.type -eq "project") {
        $ref = "progetto:$nome"
        $componenti += [ordered]@{ type = "library"; "bom-ref" = $ref; name = $nome; version = $ver; supplier = $noi; licenses = $mit; description = "Parte di Clash-MCP, dentro il programma." }
        $usati += $ref
    }
}

# I pacchetti: dentro il programma se portano file per l'esecuzione, altrimenti servono solo a compilare.
foreach ($voce in $target.PSObject.Properties) {
    $nome, $ver = $voce.Name -split "/", 2
    if ($voce.Value.type -ne "package") { continue }
    $eseguiti = @()
    foreach ($tipo in @("runtime", "native", "runtimeTargets")) {
        if ($voce.Value.PSObject.Properties[$tipo]) { $eseguiti += @($voce.Value.$tipo.PSObject.Properties | Where-Object { $_.Name -notlike "*_._" }) }
    }
    $purl = "pkg:nuget/$nome@$ver"
    $c = [ordered]@{ type = "library"; "bom-ref" = $purl; name = $nome; version = $ver; purl = $purl }
    if ($eseguiti.Count -gt 0) {
        $c.description = "Pacchetto dentro il programma."
        $usati += $purl
    } else {
        $c.scope = "excluded"
        $c.description = "Serve solo a compilare: non e' dentro il programma."
    }
    $componenti += $c
}

# Il motore .NET incluso nel programma, che e' autonomo: un pacchetto di esecuzione per ogni quadro usato.
$fw = $assets.project.frameworks.$quadro
$scaricati = @{}
foreach ($d in @($fw.downloadDependencies)) { $scaricati[$d.name] = ($d.version -replace "[\[\]\s]", "" -split ",")[0] }
foreach ($ref in $fw.frameworkReferences.PSObject.Properties) {
    $pacchetto = "$($ref.Name).Runtime.$Piattaforma"
    if (-not $scaricati.ContainsKey($pacchetto)) { Ferma "Non trovo la versione del motore $pacchetto." }
    $ver = $scaricati[$pacchetto]
    $purl = "pkg:nuget/$pacchetto@$ver"
    $componenti += [ordered]@{ type = "framework"; "bom-ref" = $purl; name = $pacchetto; version = $ver; purl = $purl; supplier = $microsoft; licenses = $mit
        description = "Motore .NET dentro il programma; la sua licenza e i suoi avvisi sono nella cartella licenze dell'estensione." }
    $usati += $purl
}

# Il componente per Revit e le librerie di Revit, che non distribuiamo.
$componenti += [ordered]@{ type = "library"; "bom-ref" = "progetto:ClashMcp.Revit"; name = "ClashMcp.Revit"; version = $versione; supplier = $noi; licenses = $mit
    description = "Componente aggiuntivo per Revit, nel pacchetto pronto e non nell'estensione di Claude Desktop." }
$componenti += [ordered]@{ type = "library"; "bom-ref" = "esterno:RevitAPI"; name = "RevitAPI, RevitAPIUI"; scope = "excluded"; supplier = @{ name = "Autodesk, Inc." }
    description = "Librerie del Revit installato, usate dal componente sul posto: non sono distribuite con Clash-MCP." }

$bom = [ordered]@{
    bomFormat = "CycloneDX"
    specVersion = "1.6"
    serialNumber = "urn:uuid:" + [guid]::NewGuid().ToString()
    version = 1
    metadata = [ordered]@{
        timestamp = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
        tools = @{ components = @(@{ type = "application"; name = "strumenti/sbom.ps1"; version = $versione }) }
        component = [ordered]@{ type = "application"; "bom-ref" = "clash-mcp"; name = "Clash-MCP"; version = $versione
            purl = "pkg:github/SamuDiPi/Clash-MCP@v$versione"; supplier = $noi; licenses = $mit
            externalReferences = @(@{ type = "vcs"; url = $repo }, @{ type = "security-contact"; url = "$repo/security" }) }
    }
    components = $componenti
    dependencies = @(
        [ordered]@{ ref = "clash-mcp"; dependsOn = @($usati + "progetto:ClashMcp.Revit") },
        [ordered]@{ ref = "progetto:ClashMcp.Revit"; dependsOn = @("progetto:ClashMcp.Core", "esterno:RevitAPI") }
    )
}

$testo = $bom | ConvertTo-Json -Depth 12
# Scritto in UTF-8 senza BOM, come vuole il formato.
[IO.File]::WriteAllText($Uscita, $testo, (New-Object Text.UTF8Encoding($false)))
Write-Host "Elenco dei componenti: $Uscita ($($componenti.Count) voci)"
