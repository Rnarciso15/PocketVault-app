#Requires -Version 5.1
<#
.SYNOPSIS
    Stores the two PocketVault Web development secrets outside the repository.

.DESCRIPTION
    Run once after local SQL Server has been configured. Writes to the .NET user-secrets store, which
    lives in your Windows profile, is never committed, and is only loaded when the host runs in
    Development.

    - ConnectionStrings:PocketVaultAuth - accepts a complete local SQL Server connection string
      without echoing it.
    - PocketVault:Auth:OwnerBootstrapCode - 32 bytes from the operating system's CSPRNG. It is
      shown once and authorizes the first Owner registration.
    - PocketVault:Auth:OwnerBootstrapCodeExpiresUtc - the matching UTC expiry, 30 minutes later.

    Both values go to user-secrets through stdin, never as command-line arguments, so they do not
    land in the console history or in the process list.
#>
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '..\src\PocketVault.Web'

$secure = Read-Host 'SQL Server connection string for the local test database' -AsSecureString
$pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
try {
    $password = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)
}
finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
}
if ([string]::IsNullOrEmpty($password)) { throw 'An empty password was entered.' }

$connection = $password

$bytes = New-Object byte[] 32
$random = [Security.Cryptography.RandomNumberGenerator]::Create()
try { $random.GetBytes($bytes) } finally { $random.Dispose() }
$bootstrap = [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
[Array]::Clear($bytes, 0, $bytes.Length)
$bootstrapExpiresUtc = [DateTimeOffset]::UtcNow.AddMinutes(30).ToString('O', [Globalization.CultureInfo]::InvariantCulture)

$json = @{
    ConnectionStrings = @{ PocketVaultAuth = $connection }
    PocketVault = @{ Auth = @{ OwnerBootstrapCode = $bootstrap; OwnerBootstrapCodeExpiresUtc = $bootstrapExpiresUtc } }
} | ConvertTo-Json -Depth 5 -Compress

# Windows PowerShell pipes to native programs as ASCII by default, which would mangle a
# password with any accented character. UTF-8 without a byte-order mark for this pipe only.
$previousEncoding = $OutputEncoding
try {
    $OutputEncoding = New-Object System.Text.UTF8Encoding $false
    $json | dotnet user-secrets set --project $project | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'dotnet user-secrets could not store the secrets.' }
}
finally {
    $OutputEncoding = $previousEncoding
}

Write-Host ''
Write-Host 'Stored. The Owner setup code expires at (UTC):'
Write-Host "    $bootstrapExpiresUtc" -ForegroundColor Yellow
Write-Host 'Use the code before expiry for the first Owner registration:'
Write-Host ''
Write-Host "    $bootstrap" -ForegroundColor Yellow
Write-Host ''
Write-Host 'Next: powershell -File scripts/web-dev.ps1'

Remove-Variable password, connection, bootstrap, bootstrapExpiresUtc, json -ErrorAction SilentlyContinue
