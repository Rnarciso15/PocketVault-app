<# Gera componentes por utilizador, com keypaths HKCU e remoção apenas de pastas vazias. #>
[CmdletBinding()]
param([Parameter(Mandatory)][string]$PayloadPath, [Parameter(Mandatory)][string]$OutputFile)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$payload = (Resolve-Path -LiteralPath $PayloadPath).Path.TrimEnd('\', '/')
$output = [IO.Path]::GetFullPath($OutputFile)
if (Test-Path -LiteralPath $output) { throw 'A lista MSI de destino já existe.' }
$manifestFile = Join-Path $payload 'PocketVault.manifest.json'
$manifest = Get-Content -LiteralPath $manifestFile -Raw | ConvertFrom-Json
if ($manifest.product -ne 'PocketVault' -or $manifest.runtime -ne 'win-x64' -or $manifest.selfContained -ne $true) {
    throw 'Manifesto Desktop inválido.'
}
$paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($file in @($manifest.files)) {
    $relative = [string]$file.path
    if ([IO.Path]::IsPathRooted($relative) -or $relative.Contains(':') -or ($relative -split '[\\/]' | Where-Object { $_ -eq '' -or $_ -eq '.' -or $_ -eq '..' })) {
        throw 'O manifesto tem um caminho inválido.'
    }
    if (-not $paths.Add($relative)) { throw 'O manifesto repete um caminho.' }
    $source = Join-Path $payload $relative
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw 'Falta um ficheiro publicado.' }
    if ((Get-Item -LiteralPath $source).Length -ne [long]$file.bytes -or (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne [string]$file.sha256) {
        throw 'O conteúdo publicado não corresponde ao manifesto.'
    }
}
if (-not $paths.Contains('PocketVault.App.exe')) { throw 'Falta o executável Desktop.' }
$paths.Add('PocketVault.manifest.json') | Out-Null
$namespace = 'http://wixtoolset.org/schemas/v4/wxs'
$xml = [Xml.XmlDocument]::new()
function Add-WixElement($Parent, [string]$Name, [hashtable]$Attributes) {
    $element = $xml.CreateElement($Name, $namespace)
    foreach ($key in $Attributes.Keys) { $element.SetAttribute($key, [string]$Attributes[$key]) }
    $Parent.AppendChild($element) | Out-Null
    return $element
}
function Get-StableId([string]$Prefix, [string]$Relative) {
    $algorithm = [Security.Cryptography.SHA256]::Create()
    try { $digest = $algorithm.ComputeHash([Text.Encoding]::UTF8.GetBytes($Relative.ToLowerInvariant().Replace('/', '\'))) }
    finally { $algorithm.Dispose() }
    return $Prefix + ([BitConverter]::ToString($digest).Replace('-', '').Substring(0, 32))
}
$root = Add-WixElement $xml 'Wix' @{}
$fragment = Add-WixElement $root 'Fragment' @{}
$directoryRoot = Add-WixElement $fragment 'DirectoryRef' @{ Id = 'INSTALLFOLDER' }
$directories = @{ '' = $directoryRoot }
$directoryIds = @{ '' = 'INSTALLFOLDER' }
$group = Add-WixElement $fragment 'ComponentGroup' @{ Id = 'PublishedDesktopFiles' }
foreach ($relative in @($paths | Sort-Object)) {
    $parts = $relative -split '[\\/]'
    $parentPath = ''
    for ($index = 0; $index -lt $parts.Length - 1; $index++) {
        $directoryPath = if ($parentPath) { "$parentPath\$($parts[$index])" } else { $parts[$index] }
        if (-not $directories.ContainsKey($directoryPath)) {
            $id = Get-StableId 'dir' $directoryPath
            $directories[$directoryPath] = Add-WixElement $directories[$parentPath] 'Directory' @{ Id = $id; Name = $parts[$index] }
            $directoryIds[$directoryPath] = $id
        }
        $parentPath = $directoryPath
    }
    $id = Get-StableId 'file' $relative
    $guid = [Guid]::ParseExact((Get-StableId '' ("PocketVault.MSI.File:" + $relative)), 'N').ToString('D')
    $component = Add-WixElement $group 'Component' @{ Id = "cmp$id"; Guid = $guid; Directory = $directoryIds[$parentPath] }
    Add-WixElement $component 'File' @{ Id = $id; Source = (Join-Path $payload $relative); KeyPath = 'no' } | Out-Null
    Add-WixElement $component 'RegistryValue' @{ Root = 'HKCU'; Key = 'Software\PocketVault\Installer\Files'; Name = $id; Type = 'integer'; Value = '1'; KeyPath = 'yes' } | Out-Null
}
# RemoveFolder apaga apenas pastas vazias, nunca os dados da aplicação.
foreach ($directoryId in @(@($directoryIds.Values) + 'ProgramsFolder' | Sort-Object -Unique)) {
    $component = Add-WixElement $group 'Component' @{ Id = "cleanup$directoryId"; Guid = '*'; Directory = $directoryId }
    Add-WixElement $component 'RemoveFolder' @{ Id = "remove$directoryId"; Directory = $directoryId; On = 'uninstall' } | Out-Null
    Add-WixElement $component 'RegistryValue' @{ Root = 'HKCU'; Key = 'Software\PocketVault\Installer\Folders'; Name = $directoryId; Type = 'integer'; Value = '1'; KeyPath = 'yes' } | Out-Null
}
$settings = [Xml.XmlWriterSettings]::new()
$settings.Indent = $true
$settings.Encoding = [Text.UTF8Encoding]::new($false)
$writer = [Xml.XmlWriter]::Create($output, $settings)
try { $xml.Save($writer) } finally { $writer.Dispose() }
Write-Host "Lista MSI: $($paths.Count) ficheiros verificados."
