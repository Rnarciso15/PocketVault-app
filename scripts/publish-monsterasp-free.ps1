<#
.SYNOPSIS
    Gera localmente o pacote ZIP win-x64 da Web para o MonsterASP, com manifesto e SHA-256.
.DESCRIPTION
    Compatível com Windows PowerShell 5.1 e PowerShell 7+ (sem parâmetros nem APIs exclusivos
    do PowerShell 7 ou do .NET moderno). Não publica, não liga ao host e não lê
    segredos: recusa configuração com ligações, perfis de publicação e dados de utilizador.
#>
param([string]$OutputDirectory)

$ErrorActionPreference = 'Stop'
$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $stamp = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')
    $OutputDirectory = Join-Path $repositoryRoot "artifacts/monsterasp-free-preproduction-$stamp"
}

$outputPath = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $outputPath) {
    throw 'The output directory already exists. Choose a new path to preserve previous artifacts.'
}

$publishPath = Join-Path $outputPath 'publish'
$archivePath = Join-Path $outputPath 'PocketVault-MonsterASP-Free-preproduction.zip'
New-Item -ItemType Directory -Path $publishPath -Force | Out-Null

Push-Location $repositoryRoot
try {
    & dotnet restore PocketVault.slnx --runtime win-x64 -m:1
    if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed with exit code $LASTEXITCODE." }

    & dotnet publish src/PocketVault.Web/PocketVault.Web.csproj `
        --configuration Release --runtime win-x64 --self-contained false --no-restore -m:1 `
        -p:DebugSymbols=false -p:DebugType=None --output $publishPath
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }
}
finally { Pop-Location }

$publishRoot = (Resolve-Path -LiteralPath $publishPath).Path.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
foreach ($symbol in Get-ChildItem -LiteralPath $publishPath -Filter '*.pdb' -File -Recurse) {
    if (-not $symbol.FullName.StartsWith($publishRoot, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'A symbol file lies outside the publish folder.'
    }
    Remove-Item -LiteralPath $symbol.FullName -Force
}

$requiredFiles = @(
    (Join-Path $publishPath 'web.config'),
    (Join-Path $publishPath 'PocketVault.Web.dll'),
    (Join-Path $publishPath 'wwwroot/marketing/index.html'),
    (Join-Path $publishPath 'wwwroot/marketing/en/index.html'))
foreach ($required in $requiredFiles) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
        throw "Required IIS publish output is missing: $([IO.Path]::GetFileName($required))"
    }
}

if (Test-Path -LiteralPath (Join-Path $publishPath 'appsettings.Development.json')) {
    throw 'Development settings were included in the publish output.'
}

$configurationFiles = Get-ChildItem -LiteralPath $publishPath -Filter 'appsettings*.json' -File -Recurse
foreach ($file in $configurationFiles) {
    $settings = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json
    $connections = $settings.PSObject.Properties['ConnectionStrings']
    if ($null -eq $connections -or $null -eq $connections.Value) { continue }
    foreach ($connection in $connections.Value.PSObject.Properties) {
        if (-not [string]::IsNullOrWhiteSpace([string]$connection.Value)) {
            throw "The publish output contains a configured database connection in $($file.Name)."
        }
    }
}

$allFiles = @(Get-ChildItem -LiteralPath $publishPath -File -Recurse)
$forbidden = @($allFiles | Where-Object {
    $_.Name -match '(?i)^secrets.*[.]json$|^[.]env|[.]env$|[.]pubxml$|[.]publishsettings$|[.](vault|db|sqlite|sqlite3)$|[.]Development[.]' -or
    $_.FullName -match '[\\/]Properties[\\/]PublishProfiles[\\/]|[\\/]UserSecrets[\\/]'
})
if ($forbidden.Count -gt 0) {
    throw 'The publish output contains a local profile, secret, Development setting or user-data file.'
}

function Get-RelativePublishPath([string]$FullName) {
    return $FullName.Substring($publishPath.Length).TrimStart([char]92, [char]47).Replace([string][char]92, '/')
}

$sha256 = [Security.Cryptography.SHA256]::Create()
function Get-FileSha256([string]$Path) {
    $stream = [IO.File]::OpenRead($Path)
    try { return ([BitConverter]::ToString($sha256.ComputeHash($stream)).Replace('-', '')).ToLowerInvariant() }
    finally { $stream.Dispose() }
}

$sortedFiles = @($allFiles | Sort-Object { Get-RelativePublishPath $_.FullName })
$manifestFiles = foreach ($file in $sortedFiles) {
    [pscustomobject]@{
        Path = Get-RelativePublishPath $file.FullName
        Length = $file.Length
        Sha256 = Get-FileSha256 $file.FullName
    }
}

$revision = ((& git -C $repositoryRoot rev-parse --short HEAD) | Out-String).Trim()
$workingTreeDirty = (@(& git -C $repositoryRoot status --porcelain)).Count -gt 0
$manifest = [ordered]@{
    Product = 'PocketVault Web'
    Package = 'MonsterASP.NET Free pre-production'
    Configuration = 'Release'
    Runtime = '.NET 10 framework-dependent; win-x64; IIS ASP.NET Core Module'
    SourceRevision = $revision
    SourceWorkingTreeDirty = $workingTreeDirty
    GeneratedUtc = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')
    Files = @($manifestFiles)
}
$manifestPath = Join-Path $publishPath 'manifest.json'
[IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 8), (New-Object Text.UTF8Encoding($false)))

# ZIP escrito diretamente com System.IO.Compression: nomes com barra normal, sem o cmdlet de arquivo
# (que no Windows PowerShell 5.1 grava separadores barra invertida e falha com ficheiros grandes).
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::Open($archivePath, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in @(Get-ChildItem -LiteralPath $publishPath -File -Recurse | Sort-Object { Get-RelativePublishPath $_.FullName })) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $zip, $file.FullName, (Get-RelativePublishPath $file.FullName), [IO.Compression.CompressionLevel]::Optimal)
    }
}
finally { $zip.Dispose() }
$archiveHash = Get-FileSha256 $archivePath
[IO.File]::WriteAllText("$archivePath.sha256", "$archiveHash  $(Split-Path $archivePath -Leaf)`n", [Text.Encoding]::ASCII)

[pscustomobject]@{
    PublishDirectory = $publishPath
    ZipPath = $archivePath
    ZipLength = (Get-Item -LiteralPath $archivePath).Length
    Sha256 = $archiveHash
    SourceRevision = $revision
    SourceWorkingTreeDirty = $workingTreeDirty
} | Format-List
