<#
.SYNOPSIS
    Instala uma distribuição PocketVault publicada numa pasta local escolhida.

.DESCRIPTION
    Ferramenta histórica de cópia, sem MSI ou Registo. O setup atual é build-desktop-setup.ps1;
    a aplicação guarda dados em AppData através de AppDataVaultPaths. Esta ferramenta conserva
    as restrições do instalador antigo e aceita apenas uma distribuição criada
    por publish-portable.ps1, confere o manifesto antes e depois da cópia e promove a pasta só no fim.
    O manifesto não é uma assinatura: deteta corrupção, não autentica um publicador que o possa alterar.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SourcePath,
    [Parameter(Mandatory)][string]$InstallPath,
    [switch]$CreateDesktopShortcut
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Assert-SafeRelativePath([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path) -or [IO.Path]::IsPathRooted($Path) -or $Path.Contains(':')) {
        throw 'O manifesto contém um caminho inválido.'
    }
    $parts = $Path -split '[\\/]'
    if ($parts | Where-Object { $_ -eq '' -or $_ -eq '.' -or $_ -eq '..' }) {
        throw 'O manifesto contém um caminho que sai da distribuição.'
    }
}

function Test-Under([string]$Path, [string]$Root) {
    $trimCharacters = [char[]]@([char]'\', [char]'/')
    $normalPath = [IO.Path]::GetFullPath($Path).TrimEnd($trimCharacters)
    $normalRoot = [IO.Path]::GetFullPath($Root).TrimEnd($trimCharacters)
    return $normalPath.Equals($normalRoot, [StringComparison]::OrdinalIgnoreCase) -or
        $normalPath.StartsWith($normalRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)
}

function Assert-ManifestFiles([object]$Manifest, [string]$Root) {
    if ($Manifest.product -ne 'PocketVault' -or $Manifest.runtime -ne 'win-x64' -or $Manifest.selfContained -ne $true) {
        throw 'A distribuição não é um PocketVault win-x64 self-contained válido.'
    }
    $files = @($Manifest.files)
    if ($files.Count -eq 0) { throw 'O manifesto não contém ficheiros.' }
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $files) {
        Assert-SafeRelativePath ([string]$entry.path)
        if (-not $seen.Add([string]$entry.path)) { throw 'O manifesto contém caminhos repetidos.' }
        if ($entry.bytes -lt 0 -or [string]::IsNullOrWhiteSpace([string]$entry.sha256)) {
            throw 'O manifesto contém metadata de ficheiro inválida.'
        }
        $file = Join-Path $Root $entry.path
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Falta $($entry.path)." }
        $item = Get-Item -LiteralPath $file
        if ($item.Length -ne [long]$entry.bytes) { throw "O tamanho de $($entry.path) não confere." }
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne ([string]$entry.sha256)) {
            throw "O hash de $($entry.path) não confere."
        }
    }
    if (-not ($files.path -contains 'PocketVault.App.exe')) { throw 'A distribuição não contém PocketVault.App.exe.' }
    return $files
}

$source = (Resolve-Path -LiteralPath $SourcePath -ErrorAction Stop).Path
$target = [IO.Path]::GetFullPath($InstallPath)
if (Test-Under $target $source -or (Test-Under $source $target)) {
    throw 'A origem e o destino da instalação têm de ser pastas distintas sem relação de contenção.'
}
foreach ($programFiles in @($env:ProgramFiles, ${env:ProgramFiles(x86)}) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }) {
    if (Test-Under $target $programFiles) { throw 'Esta ferramenta histórica não suporta Program Files. Utilizar o setup MSI atual.' }
}
if (Test-Path -LiteralPath $target) { throw 'O destino da instalação já existe; este instalador não substitui dados existentes.' }

$shortcut = $null
if ($CreateDesktopShortcut) {
    $shortcut = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::DesktopDirectory)) 'PocketVault.lnk'
    if (Test-Path -LiteralPath $shortcut) { throw 'Já existe um atalho PocketVault no Ambiente de Trabalho; não será substituído.' }
}

$manifestPath = Join-Path $source 'PocketVault.manifest.json'
if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) { throw 'A origem não tem PocketVault.manifest.json.' }
try { $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json }
catch { throw 'O manifesto da distribuição não é JSON válido.' }
$files = Assert-ManifestFiles $manifest $source

$parent = Split-Path -Parent $target
if (-not (Test-Path -LiteralPath $parent -PathType Container)) { throw 'A pasta pai do destino não existe.' }
$staging = "$target.installing-$([Guid]::NewGuid().ToString('N'))"
try {
    New-Item -ItemType Directory -Path $staging | Out-Null
    foreach ($entry in $files) {
        $relative = [string]$entry.path
        $destination = Join-Path $staging $relative
        $directory = Split-Path -Parent $destination
        if (-not (Test-Path -LiteralPath $directory)) { New-Item -ItemType Directory -Path $directory -Force | Out-Null }
        Copy-Item -LiteralPath (Join-Path $source $relative) -Destination $destination
    }
    Copy-Item -LiteralPath $manifestPath -Destination (Join-Path $staging 'PocketVault.manifest.json')
    Assert-ManifestFiles $manifest $staging | Out-Null
    if (Test-Path -LiteralPath $target) { throw 'O destino apareceu durante a instalação; a cópia temporária não será promovida.' }
    Move-Item -LiteralPath $staging -Destination $target
    if ($shortcut) {
        $shell = New-Object -ComObject WScript.Shell
        $link = $shell.CreateShortcut($shortcut)
        $link.TargetPath = Join-Path $target 'PocketVault.App.exe'
        $link.WorkingDirectory = $target
        $link.IconLocation = "$($link.TargetPath),0"
        $link.Save()
    }
    Write-Host "PocketVault instalado em $target"
}
catch {
    if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force }
    throw
}
