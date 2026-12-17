<#
.SYNOPSIS
  Cria e valida uma instância LocalDB privada e descartável para a fixture SQL (SqlServerDisposableFixture).

.DESCRIPTION
  Nunca toca em MSSQLLocalDB nem em bases existentes. Cria «PocketVaultEmailProof_<guid>», inicia-a, consulta a
  identidade real do motor através de SQL (nome, versão, PID, login, bases iniciais), confirma que o processo
  sqlservr.exe pertence ao utilizador atual e só então escreve o manifesto «IsolationValidatedBeforeFixtureDdl» que a
  fixture exige. Imprime as duas variáveis de ambiente a definir. Dados exclusivamente sintéticos.

  Remoção: `sqllocaldb stop <instância>; sqllocaldb delete <instância>` e apagar o diretório do RunId.
#>
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'

$instanceId = [guid]::NewGuid().ToString('N')
$runId = [guid]::NewGuid().ToString('N')
$name = "PocketVaultEmailProof_$instanceId"

& sqllocaldb create $name | Out-Null
& sqllocaldb start $name | Out-Null

$info = (& sqllocaldb info $name) -join "`n"
if ($info -notmatch 'State:\s+Running') { throw "A instância $name não está em execução." }
if ($info -notmatch 'Instance pipe name:\s+(\S+)') { throw 'Não foi possível ler o pipe da instância.' }
$pipe = $Matches[1]

$identity = [System.Security.Principal.WindowsIdentity]::GetCurrent()
$dataSource = "(localdb)\$name"
$connection = New-Object System.Data.SqlClient.SqlConnection "Server=$dataSource;Integrated Security=true;Initial Catalog=master;Encrypt=false;Pooling=false"
$connection.Open()
try {
    $command = $connection.CreateCommand()
    $command.CommandText = "SELECT DB_NAME(), CONVERT(nvarchar(128),SERVERPROPERTY('ServerName')), CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')), CONVERT(nvarchar(128),SERVERPROPERTY('ProductVersion')), CONVERT(int,SERVERPROPERTY('ProcessID')), SUSER_SNAME();"
    $reader = $command.ExecuteReader()
    [void]$reader.Read()
    $currentDb = $reader.GetString(0); $serverName = $reader.GetString(1); $sqlInstance = $reader.GetString(2)
    $version = $reader.GetString(3); $processId = $reader.GetInt32(4); $login = $reader.GetString(5)
    $reader.Close()

    $databases = @()
    $list = $connection.CreateCommand(); $list.CommandText = 'SELECT name FROM sys.databases ORDER BY name;'
    $r2 = $list.ExecuteReader(); while ($r2.Read()) { $databases += $r2.GetString(0) }; $r2.Close()
}
finally { $connection.Dispose() }

if ($login -ne $identity.Name) { throw "Login SQL ($login) difere do utilizador atual ($($identity.Name))." }
if (-not $sqlInstance.StartsWith('LOCALDB#', [StringComparison]::OrdinalIgnoreCase)) { throw 'O motor não é uma instância LocalDB privada.' }
$expected = @('master', 'model', 'msdb', 'tempdb')
if (($databases | Sort-Object) -join ',' -ne ($expected -join ',')) { throw "A instância não está vazia: $($databases -join ', ')" }

$process = Get-Process -Id $processId
if ($process.ProcessName -ne 'sqlservr') { throw "PID $processId não é sqlservr.exe." }
$owner = Invoke-CimMethod -InputObject (Get-CimInstance Win32_Process -Filter "ProcessId=$processId") -MethodName GetOwnerSid
if ($owner.Sid -ne $identity.User.Value) { throw 'O processo SQL não pertence ao utilizador atual.' }

$manifest = [ordered]@{
    SchemaVersion = 1; RunId = $runId; InstanceName = $name; RequestedVersion = $version
    Owner = $identity.Name; OwnerSid = $identity.User.Value; State = 'IsolationValidatedBeforeFixtureDdl'
    SqlIdentityValidated = $true; UserDatabaseCountBeforeFixture = 0; DataSource = $dataSource
    SqlCurrentDatabase = $currentDb; SqlServerName = $serverName; SqlInstanceName = $sqlInstance
    SqlProductVersion = $version; SqlProcessId = $processId; SqlProcessOwnerSid = $owner.Sid
    SqlProcessName = 'sqlservr.exe'; InstancePipe = $pipe; InitialDatabases = $databases
}
$directory = Join-Path ([System.IO.Path]::GetTempPath()) "PocketVaultEmailProofRuns\$runId"
New-Item -ItemType Directory -Path $directory | Out-Null
$manifest | ConvertTo-Json | Set-Content -Path (Join-Path $directory 'manifest.json') -Encoding UTF8

Write-Output "POCKETVAULT_TEST_SQL_LOCALDB_INSTANCE=$name"
Write-Output "POCKETVAULT_TEST_SQL_RUN_ID=$runId"
Write-Output "SQL_PID=$processId VERSION=$version OWNER=$($identity.Name)"
