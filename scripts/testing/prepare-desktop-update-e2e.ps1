[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$PublicKeyPath,
    [Parameter(Mandatory = $false)][ValidateRange(1024, 65535)][int]$Port = 44443,
    [Parameter(Mandatory = $false)][string]$OutputPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'A variante E2E só pode ser preparada numa VM Windows descartável.' }
$sourceRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar)
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $temporaryRoot ('PocketVault-update-e2e-' + [Guid]::NewGuid().ToString('N'))
}
$targetRoot = [IO.Path]::GetFullPath($OutputPath)
if (-not [string]::Equals([IO.Path]::GetDirectoryName($targetRoot), $temporaryRoot, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'A cópia E2E tem de ser uma pasta filha direta da pasta temporária da VM.'
}
if ([string]::Equals($targetRoot, $sourceRoot, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'A cópia E2E não pode sobrepor-se ao checkout de origem.'
}
if (Test-Path -LiteralPath $targetRoot) { throw 'A pasta de destino já existe; não será substituída.' }

# Não seguir junctions/symlinks em nenhum ancestral existente do destino. O destino é filho
# direto da raiz TEMP, pelo que qualquer redirecionamento teria de estar nesta cadeia.
$ancestor = $temporaryRoot
while (-not [string]::IsNullOrWhiteSpace($ancestor)) {
    $ancestorItem = Get-Item -LiteralPath $ancestor -Force -ErrorAction Stop
    if (($ancestorItem.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw 'A cadeia da pasta temporária contém um reparse point; a cópia E2E foi recusada.'
    }
    $parent = [IO.Directory]::GetParent($ancestor)
    if ($null -eq $parent) { break }
    $ancestor = $parent.FullName
}

$publicKeyFullPath = [IO.Path]::GetFullPath($PublicKeyPath)
if (-not (Test-Path -LiteralPath $publicKeyFullPath -PathType Leaf)) { throw 'O ficheiro de chave pública efémera não existe.' }
$publicKey = [Convert]::FromBase64String((Get-Content -LiteralPath $publicKeyFullPath -Raw).Trim())
$keyId = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($publicKey)[0..15]).ToLowerInvariant()
$publicKeyBase64 = [Convert]::ToBase64String($publicKey)

$excludedDirectories = @('.git', '.vs', 'bin', 'obj', 'node_modules', 'artifacts', 'data', 'backups', 'config', 'logs', 'tmp')
$excludedFiles = @('.git', '*.user', '*.suo', '*.pfx', '*.p12', '*.pem', '*.key', '*.p8', '*.env*',
    'secrets.json', 'secrets.*', '*.secrets.json', 'credentials.json', '*.db', '*.db-*', '*.sqlite', '*.sqlite-*',
    '*.vault', '*.vault-*', 'appsettings*.json')

function Assert-NoReparsePoints([string]$Root, [string[]]$ExcludedDirectoryNames) {
    $pending = [Collections.Generic.Stack[string]]::new()
    $pending.Push($Root)
    while ($pending.Count -gt 0) {
        $directory = $pending.Pop()
        foreach ($entry in Get-ChildItem -LiteralPath $directory -Force -ErrorAction Stop) {
            if ($entry.PSIsContainer -and $ExcludedDirectoryNames -contains $entry.Name) { continue }
            if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw 'A árvore de código contém um reparse point na área que seria copiada.'
            }
            if ($entry.PSIsContainer) { $pending.Push($entry.FullName) }
        }
    }
}

Assert-NoReparsePoints $sourceRoot $excludedDirectories
$robocopyArgs = @($sourceRoot, $targetRoot, '/E', '/COPY:DAT', '/DCOPY:DAT', '/R:1', '/W:1', '/NFL', '/NDL', '/NJH', '/NJS', '/NP', '/XD') + $excludedDirectories + @('/XF') + $excludedFiles
$robocopyArgs += '/XJ'
New-Item -ItemType Directory -Path $targetRoot | Out-Null
& robocopy @robocopyArgs | Out-Null
if ($LASTEXITCODE -gt 7) { throw "A cópia isolada do código falhou (robocopy $LASTEXITCODE)." }

function Replace-Exact([string]$Path, [string]$Before, [string]$After, [string]$Description) {
    $content = [IO.File]::ReadAllText($Path)
    if (-not $content.Contains($Before, [StringComparison]::Ordinal)) { throw "Não foi possível aplicar a alteração isolada: $Description." }
    $updated = $content.Replace($Before, $After)
    if ($updated.Contains($Before, [StringComparison]::Ordinal)) { throw "A alteração isolada não foi aplicada integralmente: $Description." }
    [IO.File]::WriteAllText($Path, $updated, [Text.UTF8Encoding]::new($false))
}

$feedPath = Join-Path $targetRoot 'src/PocketVault.Infrastructure/Updates/HttpUpdateFeed.cs'
Replace-Exact $feedPath 'public const string ManifestUrl = "https://github.com/Rnarciso15/PocketVault-Downloads/releases/latest/download/PocketVaultUpdate.json";' "public const string ManifestUrl = `"https://localhost:$Port/PocketVaultUpdate.json`";" 'endpoint de feed loopback'

$transportPath = Join-Path $targetRoot 'src/PocketVault.Infrastructure/Updates/UpdateHttpTransport.cs'
$transportBefore = @'
    public static bool IsApprovedUri(Uri uri) => uri.IsAbsoluteUri
        && uri.Scheme == Uri.UriSchemeHttps && uri.Port == 443
        && string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Fragment)
        && (string.Equals(uri.IdnHost, "github.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.IdnHost, "release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase));
'@
$transportAfter = @'
    public static bool IsApprovedUri(Uri uri) => uri.IsAbsoluteUri
        && uri.Scheme == Uri.UriSchemeHttps
        && string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Fragment)
        && (uri.IsLoopback || (uri.Port == 443
            && (string.Equals(uri.IdnHost, "github.com", StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.IdnHost, "release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase))));
'@
Replace-Exact $transportPath $transportBefore $transportAfter 'allowlist exclusiva de loopback no servidor isolado'

$readerPath = Join-Path $targetRoot 'src/PocketVault.Infrastructure/Updates/SignedUpdateManifestReader.cs'
Replace-Exact $readerPath '|| packageUri.Port != 443' '|| (!packageUri.IsLoopback && packageUri.Port != 443)' 'porta HTTPS loopback no leitor isolado'
Replace-Exact $readerPath '|| !IsApprovedHost(packageUri.IdnHost))' '|| (!packageUri.IsLoopback && !IsApprovedHost(packageUri.IdnHost)))' 'host loopback no leitor isolado'

$keysPath = Join-Path $targetRoot 'src/PocketVault.Infrastructure/Updates/UpdateSigningKeyConfiguration.cs'
Replace-Exact $keysPath 'public const string PinnedPublicKeyBase64 = "";' "public const string PinnedPublicKeyBase64 = `"$publicKeyBase64`";" 'pin da chave pública efémera'
Replace-Exact $keysPath 'public const string PinnedKeyId = "";' "public const string PinnedKeyId = `"$keyId`";" 'key id efémero'

@"
BUILD DE TESTE E2E — NÃO DISTRIBUÍVEL
Criado em: $([DateTime]::UtcNow.ToString('O'))
Origem: $sourceRoot
Endpoint: https://localhost:$Port (loopback HTTPS)
KeyId público efémero: $keyId

Esta cópia contém alterações de endpoint, allowlist e chave exclusivamente para ensaio numa VM descartável.
Não copiar binários para uma distribuição. Não reutilizar nem transportar a chave privada de teste.
"@ | Set-Content -LiteralPath (Join-Path $targetRoot 'E2E-TEST-ONLY.txt') -Encoding utf8

Write-Output "Variante E2E isolada preparada: $targetRoot"
Write-Output "Endpoint HTTPS loopback: https://localhost:$Port"
Write-Output "KeyId (público): $keyId"
