# Compativel com Windows PowerShell 5.1 e PowerShell 7+ (ficheiro em ASCII de proposito).
#   -PackagePath <zip>   valida um ZIP ja gerado (hash, manifesto, conteudo proibido).
#   -RunPackaging        executa o script real em Windows PowerShell 5.1 numa pasta temporaria
#                        descartavel, valida o ZIP e apaga a pasta (nada e publicado).
param([string]$PackagePath, [switch]$RunPackaging)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path

function Assert-True([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
}

$scriptPath = Join-Path $root 'scripts/publish-monsterasp-free.ps1'
Assert-True (Test-Path -LiteralPath $scriptPath) 'Falta o script de preparacao ZIP para IIS.'
$scriptText = Get-Content -LiteralPath $scriptPath -Raw
Assert-True ($scriptText -match 'dotnet restore PocketVault[.]slnx --runtime win-x64 -m:1') 'O script tem de restaurar sequencialmente a solucao para o IIS Windows x64.'
Assert-True ($scriptText -match '(?s)dotnet publish.+--configuration Release --runtime win-x64 --self-contained false.+-m:1') 'O script tem de gerar um publish Release framework-dependent win-x64 sequencial.'
Assert-True ($scriptText -match "(?s)Get-ChildItem.+-Filter '[*][.]pdb'.+Remove-Item") 'Os simbolos nativos nao usados nao podem aumentar o pacote de distribuicao.'
Assert-True ($scriptText -match 'SHA256') 'O ZIP e os ficheiros tem de ter hashes SHA-256.'
Assert-True ($scriptText -match 'appsettings[.]Development[.]json') 'A configuracao local nao pode ser publicada.'
Assert-True ($scriptText -match 'PublishProfiles|[.]pubxml') 'Perfis MSDeploy locais tem de ser recusados/excluidos.'
Assert-True ($scriptText -match 'UserSecrets' -and $scriptText -match '\^secrets') 'User-secrets e ficheiros de segredos tem de ser recusados.'
Assert-True ($scriptText -notmatch 'AsHashtable|utf8NoBOM|Compress-Archive|HashData|ToHexString|#requires\s+-Version\s+[67]') `
    'O script tem de correr no Windows PowerShell 5.1 (sem APIs exclusivas do PowerShell 7/.NET moderno).'
Assert-True ($scriptText -notmatch '(?i)msdeploy|WebDeploy|ftp://|Invoke-WebRequest.+-Method\s+Put|gh release') `
    'O script e local e nao pode publicar no host nem em releases.'

$measurementPath = Join-Path $root 'scripts/measure-web-memory.ps1'
Assert-True (Test-Path -LiteralPath $measurementPath) 'Falta o smoke test local com medicao de memoria.'
$measurementText = Get-Content -LiteralPath $measurementPath -Raw
Assert-True ($measurementText -match "127[.]0[.]0[.]1") 'O smoke test so pode abrir o servidor em loopback.'
Assert-True ($measurementText -match 'LOCALAPPDATA') 'As chaves locais de teste tem de ficar isoladas em diretorio temporario.'
Assert-True ($measurementText -match 'PrivateMemorySize64') 'O relatorio tem de medir private bytes do processo.'
Assert-True ($measurementText -match '(?s)/health/live.+/health/ready') 'O smoke test deve validar os health checks.'
Assert-True ($measurementText -notmatch '(?i)ConnectionStrings:|dotnet user-secrets|msdeploy|WebDeploy|ftp://|github') `
    'O smoke test nao pode ler segredos nem publicar remotamente.'


function Get-StreamSha256([IO.Stream]$Stream) {
    $algorithm = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($algorithm.ComputeHash($Stream)).Replace('-', '')).ToLowerInvariant() }
    finally { $algorithm.Dispose() }
}

$cleanup = $null
try {
    if ($RunPackaging) {
        $powershell51 = Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe'
        Assert-True (Test-Path -LiteralPath $powershell51) 'Nao foi encontrado o Windows PowerShell 5.1.'
        $work = Join-Path ([IO.Path]::GetTempPath()) ('pv-monsterasp-package-' + [Guid]::NewGuid().ToString('N'))
        $cleanup = $work
        $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $scriptPath, '-OutputDirectory', $work)
        $output = & $powershell51 @arguments 2>&1 | Out-String
        Assert-True ($LASTEXITCODE -eq 0) "A geracao do pacote no Windows PowerShell 5.1 falhou:`n$output"
        $PackagePath = Join-Path $work 'PocketVault-MonsterASP-Free-preproduction.zip'
        Write-Host "Pacote gerado no Windows PowerShell 5.1: $PackagePath"
    }

    if ($PackagePath) {
        $zipPath = (Resolve-Path -LiteralPath $PackagePath).Path
        $hashPath = "$zipPath.sha256"
        Assert-True (Test-Path -LiteralPath $hashPath) 'Falta o sidecar SHA-256 do ZIP.'
        $expectedHash = (Get-Content -LiteralPath $hashPath -Raw).Trim().Split(' ')[0]
        $zipStream = [IO.File]::OpenRead($zipPath)
        try { $actualHash = Get-StreamSha256 $zipStream } finally { $zipStream.Dispose() }
        Assert-True ($actualHash -eq $expectedHash.ToLowerInvariant()) 'O sidecar SHA-256 do ZIP nao corresponde.'
        Write-Host "SHA-256 do ZIP: $actualHash"

        Add-Type -AssemblyName System.IO.Compression
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $archive = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
        try {
            $entries = @($archive.Entries)
            $paths = @($entries | ForEach-Object { $_.FullName })
            Assert-True (-not ($paths | Where-Object { $_.Contains('\') })) 'Os nomes das entradas do ZIP tem de usar apenas barras normais.'
            Assert-True ($paths -contains 'web.config') 'O pacote tem de incluir web.config na raiz.'
            Assert-True ($paths -contains 'PocketVault.Web.dll') 'O pacote tem de incluir a aplicacao publicada.'
            Assert-True ($paths -contains 'wwwroot/marketing/index.html') 'O pacote tem de incluir a landing PT.'
            Assert-True ($paths -contains 'wwwroot/marketing/en/index.html') 'O pacote tem de incluir a landing EN.'
            Assert-True ($paths -contains 'manifest.json') 'O pacote tem de incluir o manifesto de ficheiros.'
            Assert-True (-not ($paths | Where-Object { $_ -match '[.]pdb$' })) 'O pacote nao deve incluir simbolos de depuracao.'
            Assert-True (@($paths | Where-Object { $_ -match '(^|/)libSkiaSharp[.]dll$' }).Count -gt 0) 'O pacote deve incluir o codec nativo necessario a fotografia.'
            $forbiddenPattern = '(?i)[.]Development[.]|Properties/PublishProfiles|[.]pubxml$|[.]publishsettings$|(^|/)[^/]*[.]vault$|(^|/)[^/]*[.](db|sqlite|sqlite3)$|(^|/)secrets[^/]*[.]json$|(^|/)UserSecrets/|(^|/)[.]env[^/]*$|[.]env$|(^|/)[.]git'
            Assert-True (-not ($paths | Where-Object { $_ -match $forbiddenPattern })) `
                'O pacote contem configuracao local, segredos, user-secrets, Development, perfil de publicacao ou dados de utilizador.'

            foreach ($entry in @($entries | Where-Object { $_.FullName -match '(?i)(^|/)appsettings[^/]*[.]json$' })) {
                $settingsReader = New-Object IO.StreamReader($entry.Open())
                try { $settings = $settingsReader.ReadToEnd() | ConvertFrom-Json } finally { $settingsReader.Dispose() }
                $connections = $settings.PSObject.Properties['ConnectionStrings']
                if ($null -ne $connections -and $null -ne $connections.Value) {
                    foreach ($connection in $connections.Value.PSObject.Properties) {
                        Assert-True ([string]::IsNullOrWhiteSpace([string]$connection.Value)) "O pacote tem uma ligacao de base de dados configurada em $($entry.FullName)."
                    }
                }
            }

            $manifestEntry = $archive.GetEntry('manifest.json')
            $reader = New-Object IO.StreamReader($manifestEntry.Open())
            try { $manifest = $reader.ReadToEnd() | ConvertFrom-Json }
            finally { $reader.Dispose() }
            Assert-True (@($manifest.Files).Count -eq ($entries.Count - 1)) 'O manifesto tem de cobrir todos os ficheiros do ZIP exceto o proprio manifest.json.'
            foreach ($file in $manifest.Files) {
                $entry = $archive.GetEntry($file.Path)
                Assert-True ($null -ne $entry) "Ficheiro do manifesto ausente no ZIP: $($file.Path)"
                $stream = $entry.Open()
                try { $observed = Get-StreamSha256 $stream } finally { $stream.Dispose() }
                Assert-True ($observed -eq $file.Sha256) "Hash do manifesto divergente para: $($file.Path)"
            }
            Write-Host ("Manifesto: {0} ficheiros, commit {1}, arvore suja: {2}" -f @($manifest.Files).Count, $manifest.SourceRevision, $manifest.SourceWorkingTreeDirty)
        }
        finally { $archive.Dispose() }
    }
}
finally {
    if ($cleanup -and (Test-Path -LiteralPath $cleanup)) { Remove-Item -LiteralPath $cleanup -Recurse -Force }
}

Write-Host 'Politica do pacote MonsterASP: verificacoes passaram.'
