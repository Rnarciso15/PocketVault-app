$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path

function Assert-True([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
}

$settingsPath = Join-Path $root 'src/PocketVault.Web/appsettings.json'
$settings = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json
$connectionStrings = $settings.ConnectionStrings
Assert-True (-not $connectionStrings -or -not $connectionStrings.PocketVaultAuth) `
    'appsettings.json versionado não pode incluir uma ligação SQL Server configurada.'

$project = Get-Content -LiteralPath (Join-Path $root 'src/PocketVault.Web/PocketVault.Web.csproj') -Raw
Assert-True ($project -match '<UserSecretsId>[^<]+</UserSecretsId>') `
    'A aplicação deve conservar o mecanismo User Secrets para configuração local de desenvolvimento.'

$ignore = Get-Content -LiteralPath (Join-Path $root '.gitignore') -Raw
Assert-True ($ignore -match '(?im)^/src/PocketVault[.]Web/Properties/PublishProfiles/?\r?$') `
    'Perfis locais de publicação IIS/MSDeploy têm de ficar fora do repositório.'

$trackedProfiles = git -C $root ls-files -- 'src/PocketVault.Web/Properties/PublishProfiles/*'
Assert-True (-not $trackedProfiles) 'Nenhum perfil local de publicação pode ser versionado.'

Write-Host 'Política de configuração e perfis locais: verificações passaram.'
