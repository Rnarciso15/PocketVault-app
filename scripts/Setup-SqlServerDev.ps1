param(
	[string]$ServerInstance = 'localhost',
	# R8-M2: o nome entra num CREATE DATABASE; só letras, dígitos e _ (sem espaços, ] nem aspas).
	[ValidatePattern('^[A-Za-z0-9_]{1,64}$')]
	[string]$DatabaseName = 'PocketVaultDev',
	[string]$SqlUser = '',
	# Ferramenta de desenvolvimento: a palavra-passe viaja por SQLCMDPASSWORD (variável do processo), nunca na linha de comandos do sqlcmd.
	[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingPlainTextForPassword', '')]
	[string]$SqlPassword = '',
	[switch]$UseIntegratedSecurity
)

Write-Host "Setup PocketVault SQL Server DB: $ServerInstance\$DatabaseName"

# Resolve project path early (used for reading user-secrets and running migrations)
$project = Join-Path -Path $PSScriptRoot -ChildPath "..\src\PocketVault.Web\PocketVault.Web.csproj"
$project = Resolve-Path $project

# Try to read connection string from dotnet user-secrets for the Web project if present
$secretConn = $null
try {
	$secretLines = & dotnet user-secrets list --project $project 2>$null | Out-String
	if ($secretLines) {
		# Look for common keys that may store the connection string
		foreach ($line in $secretLines -split "`n") {
			if ($line -match "PocketVaultAuth[:\\/]ConnectionStrings[:\\/]PocketVaultAuth|ConnectionStrings[:\\/]PocketVaultAuth|PocketVaultAuth:ConnectionStrings:PocketVaultAuth") {
				$parts = $line -split "=", 2
				if ($parts.Length -eq 2) {
					$val = $parts[1].Trim()
					$val = $val.Trim('"')
					if ($val) { $secretConn = $val; break }
				}
			}
		}
	}
} catch {
	Write-Verbose "Could not read user-secrets: $_"
}

# Determine connection string to use for creating the database (master)
$connectionStringForMaster = $null
if ($UseIntegratedSecurity.IsPresent -or ($SqlUser -and $SqlPassword)) {
	# explicit parameters take precedence
	if ($UseIntegratedSecurity.IsPresent) {
		$connectionStringForMaster = "Server=$ServerInstance;Database=master;Integrated Security=True;TrustServerCertificate=True"
	} else {
		$connectionStringForMaster = "Server=$ServerInstance;Database=master;User Id=$SqlUser;Password=$SqlPassword;TrustServerCertificate=True"
	}
} elseif ($secretConn) {
	# use user-secret connection string but target master for DB creation
	try {
		$sb = New-Object System.Data.SqlClient.SqlConnectionStringBuilder $secretConn
		$sb.InitialCatalog = 'master'
		$connectionStringForMaster = $sb.ConnectionString
	} catch {
		Write-Warning "Could not parse secret connection string, falling back to server/Integrated Security. Error: $_"
		$connectionStringForMaster = "Server=$ServerInstance;Database=master;Integrated Security=True;TrustServerCertificate=True"
	}
} else {
	Write-Error "Either provide SQL credentials, use -UseIntegratedSecurity or store the connection string in user-secrets."; exit 1
}

# Create database if not exists
$createSql = "IF DB_ID(N'$DatabaseName') IS NULL CREATE DATABASE [$DatabaseName];"

# Use sqlcmd if available, otherwise run via System.Data.SqlClient
if (Get-Command sqlcmd -ErrorAction SilentlyContinue) {
	# If we parsed secret and it contains server instance, use it; otherwise fall back to provided ServerInstance
	$sqlServer = $ServerInstance
	try {
		$sbProbe = New-Object System.Data.SqlClient.SqlConnectionStringBuilder $connectionStringForMaster
		if ($sbProbe.DataSource) { $sqlServer = $sbProbe.DataSource }
	} catch { }
	$sqlcmdArgs = @("-S", $sqlServer, "-Q", $createSql)
	if (-not $UseIntegratedSecurity.IsPresent) {
		# If using secret with user/password, try to extract; else use provided SqlUser/SqlPassword
		if ($secretConn) {
			try {
				$sbb = New-Object System.Data.SqlClient.SqlConnectionStringBuilder $secretConn
				if ($sbb.UserID) { $sqlcmdArgs += @("-U", $sbb.UserID); $env:SQLCMDPASSWORD = $sbb.Password }
			} catch { }
		} elseif ($SqlUser -and $SqlPassword) { $sqlcmdArgs += @("-U", $SqlUser); $env:SQLCMDPASSWORD = $SqlPassword }
	}
	Write-Host "Running sqlcmd to create database..."
	try { & sqlcmd @sqlcmdArgs } finally { Remove-Item Env:SQLCMDPASSWORD -ErrorAction SilentlyContinue }
} else {
	Write-Host "sqlcmd not found, using System.Data.SqlClient to create database."
	$conn = New-Object System.Data.SqlClient.SqlConnection $connectionStringForMaster
	$conn.Open()
	$cmd = $conn.CreateCommand()
	$cmd.CommandText = $createSql
	$cmd.ExecuteNonQuery()
	$conn.Close()
}

# Run the application's schema migrator. Prefer using user-secrets at runtime when available. If explicit credentials were passed, we set env var to override.
Write-Host "Running --migrate-schema to apply migrations"
if ($UseIntegratedSecurity.IsPresent -or ($SqlUser -and $SqlPassword)) {
	# Com autenticação SQL a ligação de migração leva também o utilizador e a palavra-passe (antes ficava «Integrated Security=False» sem credenciais e falhava).
	$migrationBuilder = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
	$migrationBuilder["Data Source"] = $ServerInstance
	$migrationBuilder["Initial Catalog"] = $DatabaseName
	$migrationBuilder["TrustServerCertificate"] = $true
	if ($UseIntegratedSecurity.IsPresent) { $migrationBuilder["Integrated Security"] = $true }
	else { $migrationBuilder["User ID"] = $SqlUser; $migrationBuilder["Password"] = $SqlPassword }
	$env:PocketVaultAuth_ConnectionStrings__PocketVaultAuth = $migrationBuilder.ConnectionString
	Write-Host "Using explicit connection string from parameters for migration."
} elseif ($secretConn) {
	Write-Host "Using connection string from user-secrets for migration."
	# Do not override environment; application will read user-secrets automatically when run from the same user/profile.
} else {
	# Shouldn't reach here because earlier validation exits, but keep fallback
	$env:PocketVaultAuth_ConnectionStrings__PocketVaultAuth = "Server=$ServerInstance;Database=$DatabaseName;Integrated Security=True;TrustServerCertificate=True"
}

# Run dotnet migrate command
Write-Host "Executing: dotnet run --project $project -- --migrate-schema"
$process = Start-Process -FilePath dotnet -ArgumentList @("run","--project", $project, "--", "--migrate-schema") -NoNewWindow -Wait -PassThru
if ($process.ExitCode -ne 0) { Write-Error "Migration command failed with exit code $($process.ExitCode)"; exit $process.ExitCode }

Write-Host "Database setup and migration complete."
