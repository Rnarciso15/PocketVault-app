#Requires -Version 5.1
<#
.SYNOPSIS
    Preflight read-only antes de uma intervenção controlada em Vault:WritesEnabled.
.DESCRIPTION
    Executar manualmente como Administrador no HOMECLOUD/G4. Só lê identidade IIS,
    variáveis de configuração especificamente relevantes, metadados e hashes de ficheiros.
    Não imprime configuração integral, argumentos integrais, command line, environment
    completo, segredos ou conteúdo do Vault. Não altera serviços, IIS ou ficheiros.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$script:lines = [System.Collections.Generic.List[string]]::new()
$script:reasons = [System.Collections.Generic.List[string]]::new()
$script:checks = [System.Collections.Generic.List[object]]::new()

$expectedMachine = 'HOMECLOUD'
$expectedSite = 'PocketVault'
$expectedPool = 'PocketVaultRecovery'
$expectedRoot = 'C:\PocketVaultWeb'
$expectedProductVersion = '1.0.0+cbe72df068444b85ed9caf5b87e810a1e40192d5'
$expectedExeHash = 'DEB2AFB82E38C9AD0542A75E050CCFCBEF74432AAA3B07AE2E7D2642425EA427'
$expectedDllHash = 'A0BD638DC7C35B7E7FDF433D6AA3F8ED0278125950C3B7386A7DB588A29124F5'
$targetEnvNames = @('Vault__WritesEnabled', 'Vault:WritesEnabled')

function Add-Reason([string]$Code) {
    if (-not $script:reasons.Contains($Code)) { $script:reasons.Add($Code) }
}

function Emit([string]$Name, [object]$Value) {
    $safe = if ($null -eq $Value -or [string]::IsNullOrWhiteSpace([string]$Value)) { 'NOT FOUND' } else { [string]$Value }
    $script:lines.Add("$Name=$safe")
}

function Add-Check([string]$Name, [bool]$Passed, [string]$FailureCode) {
    $script:checks.Add([pscustomobject]@{ Name = $Name; Passed = $Passed })
    if (-not $Passed) { Add-Reason $FailureCode }
}

function Convert-ToSafeBoolean([string]$Value) {
    $parsed = $false
    if ([bool]::TryParse($Value, [ref]$parsed)) { return $parsed.ToString().ToLowerInvariant() }
    return 'INVALID'
}

function Get-ExactVaultOverride([string]$Source, [string]$Name, [string]$Value) {
    if ($Name -notin $script:targetEnvNames) { return }
    $safeValue = Convert-ToSafeBoolean $Value
    Emit "$Source.$Name" "PRESENT (value=$safeValue)"
    Add-Reason "$Source`_OVERRIDE_PRESENT"
}

function Read-IisEnvironmentVariables([string]$Location, [string]$Label) {
    try {
        $result = Get-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' `
            -Location $Location -Filter 'system.webServer/aspNetCore/environmentVariables' `
            -Name '.' -ErrorAction Stop
        foreach ($entry in @($result.Collection)) {
            $name = [string]$entry.name
            if ($name -in $script:targetEnvNames) {
                Get-ExactVaultOverride $Label $name ([string]$entry.value)
            }
            elseif ($name -ieq 'ASPNETCORE_ENVIRONMENT' -or $name -ieq 'DOTNET_ENVIRONMENT') {
                $value = [string]$entry.value
                Emit "$Label.$name" $value
                if ($value -ne 'Production') { Add-Reason 'NON_PRODUCTION_ENVIRONMENT_OVERRIDE' }
            }
        }
        return $true
    }
    catch {
        Emit "$Label.Query" 'UNAVAILABLE'
        Add-Reason "$Label`_QUERY_FAILED"
        return $false
    }
}

function Read-AppPoolEnvironmentVariables([string]$Pool) {
    try {
        $filter = "system.applicationHost/applicationPools/add[@name='$Pool']/environmentVariables"
        $result = Get-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' `
            -Filter $filter -Name '.' -ErrorAction Stop
        foreach ($entry in @($result.Collection)) {
            $name = [string]$entry.name
            if ($name -in $script:targetEnvNames) {
                Get-ExactVaultOverride 'IIS.AppPool' $name ([string]$entry.value)
            }
            elseif ($name -ieq 'ASPNETCORE_ENVIRONMENT' -or $name -ieq 'DOTNET_ENVIRONMENT') {
                $value = [string]$entry.value
                Emit "IIS.AppPool.$name" $value
                if ($value -ne 'Production') { Add-Reason 'NON_PRODUCTION_ENVIRONMENT_OVERRIDE' }
            }
        }
        return $true
    }
    catch {
        Emit 'IIS.AppPool.EnvironmentVariables.Query' 'UNAVAILABLE'
        Add-Reason 'IIS_APPPOOL_QUERY_FAILED'
        return $false
    }
}

function Read-WebConfig([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        Emit 'web.config' 'NOT FOUND'
        Add-Reason 'WEBCONFIG_NOT_FOUND'
        return $null
    }
    try {
        [xml]$xml = [IO.File]::ReadAllText($Path)
        $aspNetCore = $xml.SelectSingleNode("//*[local-name()='aspNetCore']")
        if ($null -eq $aspNetCore) {
            Emit 'web.config.aspNetCore' 'NOT FOUND'
            Add-Reason 'ASPNETCORE_SECTION_NOT_FOUND'
            return $null
        }

        $hostingModel = [string]$aspNetCore.GetAttribute('hostingModel')
        Emit 'web.config.hostingModel' $hostingModel
        Add-Check 'HostingModelInProcess' ($hostingModel -ieq 'inprocess') 'HOSTING_MODEL_MISMATCH'

        foreach ($node in @($xml.SelectNodes("//*[local-name()='environmentVariable']"))) {
            $name = [string]$node.GetAttribute('name')
            $value = [string]$node.GetAttribute('value')
            if ($name -in $script:targetEnvNames) {
                Get-ExactVaultOverride 'web.config.Environment' $name $value
            }
            elseif ($name -ieq 'ASPNETCORE_ENVIRONMENT' -or $name -ieq 'DOTNET_ENVIRONMENT') {
                Emit "web.config.$name" $value
                if ($value -ne 'Production') { Add-Reason 'NON_PRODUCTION_ENVIRONMENT_OVERRIDE' }
            }
        }

        # Only inspect arguments for the exact target key. Never emit/store the full arguments string.
        $arguments = [string]$aspNetCore.GetAttribute('arguments')
        $argumentPattern = '(?i)(?:^|\s)(?:--|-|/)(Vault:WritesEnabled|Vault__WritesEnabled)(?:(?:\s*=\s*|\s+)(?:"([^"]*)"|''([^'']*)''|([^\s]+)))?'
        $matches = [regex]::Matches($arguments, $argumentPattern)
        if ($matches.Count -gt 0) {
            foreach ($match in $matches) {
                $value = $null
                foreach ($index in 2..4) {
                    if ($match.Groups[$index].Success) { $value = $match.Groups[$index].Value; break }
                }
                if ($null -eq $value) {
                    Emit 'web.config.arguments.Vault:WritesEnabled' 'PRESENT (value=UNPARSEABLE)'
                }
                else {
                    Emit 'web.config.arguments.Vault:WritesEnabled' "PRESENT (value=$(Convert-ToSafeBoolean $value))"
                }
                Add-Reason 'WEBCONFIG_COMMANDLINE_OVERRIDE_PRESENT'
            }
        }
        else { Emit 'web.config.arguments.Vault:WritesEnabled' 'ABSENT' }

        return $xml
    }
    catch {
        Emit 'web.config.Parse' 'FAILED'
        Add-Reason 'WEBCONFIG_UNREADABLE_OR_INVALID'
        return $null
    }
}

try {
    Emit 'ObservationUtc' ([DateTime]::UtcNow.ToString('o'))

    $isAdministrator = ([Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())).IsInRole(
        [Security.Principal.WindowsBuiltInRole]::Administrator)
    Emit 'RunAsAdministrator' $isAdministrator
    if (-not $isAdministrator) { Add-Reason 'NOT_RUNNING_AS_ADMINISTRATOR' }

    $machine = [Environment]::MachineName
    Emit 'MachineName' $machine
    Add-Check 'ExpectedMachine' ($machine -ieq $expectedMachine) 'MACHINE_MISMATCH'

    Import-Module WebAdministration -ErrorAction Stop
    $site = Get-Website -Name $expectedSite -ErrorAction Stop
    $siteRoot = [Environment]::ExpandEnvironmentVariables([string]$site.PhysicalPath)
    $siteRoot = [IO.Path]::GetFullPath($siteRoot).TrimEnd('\')
    $expectedRootNormalized = [IO.Path]::GetFullPath($expectedRoot).TrimEnd('\')
    $poolName = [string]$site.ApplicationPool

    Emit 'IIS.Site' $site.Name
    Emit 'IIS.SiteState' $site.State
    Emit 'IIS.SiteRoot' $siteRoot
    Emit 'IIS.AppPool' $poolName

    Add-Check 'ExpectedSite' ([string]$site.Name -ceq $expectedSite) 'SITE_MISMATCH'
    Add-Check 'ExpectedSiteRoot' ($siteRoot -ieq $expectedRootNormalized) 'SITE_ROOT_MISMATCH'
    Add-Check 'ExpectedAppPool' ($poolName -ceq $expectedPool) 'APPPOOL_MISMATCH'

    $poolState = (Get-WebAppPoolState -Name $expectedPool -ErrorAction Stop).Value
    Emit 'IIS.AppPoolState' $poolState

    if ([string]$site.State -ne 'Started') { Add-Reason 'SITE_NOT_STARTED' }
    if ([string]$poolState -ne 'Started') { Add-Reason 'APPPOOL_NOT_STARTED' }

    $siteConfigOk = Read-IisEnvironmentVariables $expectedSite 'IIS.SiteEnvironment'
    $poolConfigOk = Read-AppPoolEnvironmentVariables $expectedPool

    # Machine environment is the only machine-wide environment scope read. The diagnostic
    # PowerShell process environment is deliberately not treated as the w3wp environment.
    $machineEnvironment = [Environment]::GetEnvironmentVariable('ASPNETCORE_ENVIRONMENT', 'Machine')
    $machineDotNetEnvironment = [Environment]::GetEnvironmentVariable('DOTNET_ENVIRONMENT', 'Machine')
    Emit 'Environment.Machine.ASPNETCORE_ENVIRONMENT' $(if ($machineEnvironment) { $machineEnvironment } else { 'NOT SET' })
    Emit 'Environment.Machine.DOTNET_ENVIRONMENT' $(if ($machineDotNetEnvironment) { $machineDotNetEnvironment } else { 'NOT SET' })
    if ($machineEnvironment -ne 'Production') { Add-Reason 'MACHINE_ASPNETCORE_ENVIRONMENT_NOT_PRODUCTION' }
    if ($machineDotNetEnvironment -and $machineDotNetEnvironment -ne 'Production') { Add-Reason 'MACHINE_DOTNET_ENVIRONMENT_NOT_PRODUCTION' }

    foreach ($name in $targetEnvNames) {
        $value = [Environment]::GetEnvironmentVariable($name, 'Machine')
        if ($null -ne $value) { Get-ExactVaultOverride 'Environment.Machine' $name $value }
        else { Emit "Environment.Machine.$name" 'ABSENT' }
    }

    $webConfig = Read-WebConfig (Join-Path $siteRoot 'web.config')
    if ($null -eq $webConfig) { Add-Reason 'WEBCONFIG_NOT_VERIFIED' }

    $webConfigEnvironment = $null
    if ($null -ne $webConfig) {
        foreach ($node in @($webConfig.SelectNodes("//*[local-name()='environmentVariable']"))) {
            $name = [string]$node.GetAttribute('name')
            if ($name -ieq 'ASPNETCORE_ENVIRONMENT' -or $name -ieq 'DOTNET_ENVIRONMENT') {
                $webConfigEnvironment = [string]$node.GetAttribute('value')
            }
        }
    }
    if ($webConfigEnvironment -and $webConfigEnvironment -ne 'Production') { Add-Reason 'WEBCONFIG_ENVIRONMENT_NOT_PRODUCTION' }
    if (-not $siteConfigOk -or -not $poolConfigOk) { Add-Reason 'IIS_OVERRIDE_SOURCES_NOT_VERIFIED' }

    $overrideReasons = @($script:reasons | Where-Object { $_ -match 'OVERRIDE_PRESENT' })
    if ($overrideReasons.Count -eq 0 -and $siteConfigOk -and $poolConfigOk -and $null -ne $webConfig) {
        Emit 'HigherPrecedenceOverrides' 'NONE FOUND in inspected Machine/IIS/web.config providers'
    }
    elseif ($overrideReasons.Count -gt 0) {
        Emit 'HigherPrecedenceOverrides' 'PRESENT (target key only; see source-specific reason)'
    }
    else {
        Emit 'HigherPrecedenceOverrides' 'NOT FULLY VERIFIED'
    }

    $appSettingsPath = Join-Path $siteRoot 'appsettings.Production.json'
    $exePath = Join-Path $siteRoot 'PocketVault.Web.exe'
    $dllPath = Join-Path $siteRoot 'PocketVault.Web.dll'
    foreach ($file in @(@{ Name='appsettings.Production.json'; Path=$appSettingsPath },
                         @{ Name='PocketVault.Web.exe'; Path=$exePath },
                         @{ Name='PocketVault.Web.dll'; Path=$dllPath })) {
        if (-not (Test-Path -LiteralPath $file.Path -PathType Leaf)) {
            Emit "File.$($file.Name)" 'NOT FOUND'
            Add-Reason "FILE_NOT_FOUND_$($file.Name.Replace('.','_').ToUpperInvariant())"
        }
    }

    if (Test-Path -LiteralPath $appSettingsPath -PathType Leaf) {
        try {
            $configHash = (Get-FileHash -LiteralPath $appSettingsPath -Algorithm SHA256 -ErrorAction Stop).Hash
            Emit 'appsettings.Production.json.SHA256' $configHash

            $jsonText = [IO.File]::ReadAllText($appSettingsPath)
            $json = $jsonText | ConvertFrom-Json -ErrorAction Stop
            $writesPropertyCount = [regex]::Matches($jsonText, '(?i)"WritesEnabled"\s*:').Count
            if ($writesPropertyCount -ne 1) {
                Emit 'Vault.WritesEnabled' 'AMBIGUOUS'
                Add-Reason 'WRITES_ENABLED_JSON_PROPERTY_NOT_UNIQUE'
            }
            else {
                $vaultProperty = $json.PSObject.Properties | Where-Object { $_.Name -ieq 'Vault' } | Select-Object -First 1
                $writesProperty = if ($vaultProperty -and $null -ne $vaultProperty.Value) {
                    $vaultProperty.Value.PSObject.Properties | Where-Object { $_.Name -ieq 'WritesEnabled' } | Select-Object -First 1
                } else { $null }
                if ($null -eq $writesProperty -or $writesProperty.Value -isnot [bool]) {
                    Emit 'Vault.WritesEnabled' 'MISSING_OR_NOT_BOOLEAN'
                    Add-Reason 'WRITES_ENABLED_NOT_BOOLEAN'
                }
                else {
                    Emit 'Vault.WritesEnabled' ([string]$writesProperty.Value).ToLowerInvariant()
                    Add-Check 'FileWritesEnabledIsTrue' ([bool]$writesProperty.Value) 'FILE_WRITES_ENABLED_NOT_TRUE'
                }
            }
        }
        catch {
            Emit 'appsettings.Production.json.Parse' 'FAILED'
            Add-Reason 'APPSETTINGS_UNREADABLE_OR_INVALID'
        }
    }

    foreach ($binary in @(@{ Name='PocketVault.Web.exe'; Path=$exePath; ExpectedHash=$expectedExeHash },
                           @{ Name='PocketVault.Web.dll'; Path=$dllPath; ExpectedHash=$expectedDllHash })) {
        if (Test-Path -LiteralPath $binary.Path -PathType Leaf) {
            try {
                $hash = (Get-FileHash -LiteralPath $binary.Path -Algorithm SHA256 -ErrorAction Stop).Hash.ToUpperInvariant()
                $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($binary.Path)
                Emit "$($binary.Name).SHA256" $hash
                Emit "$($binary.Name).ProductVersion" $version.ProductVersion
                Add-Check "$($binary.Name).ExpectedHash" ($hash -eq $binary.ExpectedHash) "$($binary.Name.Replace('.','_').ToUpperInvariant())_HASH_MISMATCH"
                Add-Check "$($binary.Name).ExpectedProductVersion" ($version.ProductVersion -eq $expectedProductVersion) "$($binary.Name.Replace('.','_').ToUpperInvariant())_VERSION_MISMATCH"
            }
            catch {
                Emit "$($binary.Name).Metadata" 'UNAVAILABLE'
                Add-Reason "$($binary.Name.Replace('.','_').ToUpperInvariant())_METADATA_UNAVAILABLE"
            }
        }
    }

    # appcmd's output is captured, parsed in memory, and only the matching AppPool's PID is emitted.
    # No command line or process environment is requested or printed.
    try {
        $appcmd = Join-Path $env:windir 'System32\inetsrv\appcmd.exe'
        $workerLines = @(& $appcmd list wp 2>$null)
        $workerPattern = '^WP\s+"(?<Pid>\d+)"\s+\(applicationPool:' + [regex]::Escape($expectedPool) + '\)$'
        $matchingWorkers = @($workerLines | ForEach-Object {
            $match = [regex]::Match([string]$_, $workerPattern, [Text.RegularExpressions.RegexOptions]::IgnoreCase)
            if ($match.Success) { [int]$match.Groups['Pid'].Value }
        } | Where-Object { $null -ne $_ })
        if ($matchingWorkers.Count -eq 1) {
            $workerId = [int]$matchingWorkers[0]
            $workerProcess = Get-Process -Id $workerId -ErrorAction Stop
            Emit 'IIS.Worker.PID' $workerId
            Emit 'IIS.Worker.StartTimeUtc' $workerProcess.StartTime.ToUniversalTime().ToString('o')
        }
        elseif ($matchingWorkers.Count -eq 0) {
            Emit 'IIS.Worker' 'NOT FOUND for PocketVaultRecovery'
            Add-Reason 'APPPOOL_WORKER_NOT_FOUND'
        }
        else {
            Emit 'IIS.Worker' 'AMBIGUOUS (multiple workers for PocketVaultRecovery)'
            Add-Reason 'APPPOOL_WORKER_AMBIGUOUS'
        }
    }
    catch {
        Emit 'IIS.Worker' 'UNAVAILABLE'
        Add-Reason 'APPPOOL_WORKER_QUERY_FAILED'
    }

    if ($script:reasons.Count -eq 0) {
        Emit 'Assessment' 'GO'
        Emit 'AssessmentReason' 'Deployment identity matches; Production config has Vault.WritesEnabled=true; no higher-precedence Vault:WritesEnabled override was found.'
    }
    else {
        $hardNoGo = @('MACHINE_MISMATCH','SITE_MISMATCH','SITE_ROOT_MISMATCH','APPPOOL_MISMATCH',
            'MACHINE_ASPNETCORE_ENVIRONMENT_NOT_PRODUCTION','NON_PRODUCTION_ENVIRONMENT_OVERRIDE',
            'WEBCONFIG_ENVIRONMENT_NOT_PRODUCTION','MACHINE_DOTNET_ENVIRONMENT_NOT_PRODUCTION',
            'HOSTING_MODEL_MISMATCH','FILE_WRITES_ENABLED_NOT_TRUE') +
            @($script:reasons | Where-Object { $_ -match 'OVERRIDE_PRESENT|HASH_MISMATCH|VERSION_MISMATCH|SITE_NOT_STARTED|APPPOOL_NOT_STARTED|NOT_FOUND_' })
        $assessment = if (@($script:reasons | Where-Object { $_ -in $hardNoGo }).Count -gt 0) { 'NO-GO' } else { 'INCONCLUSIVE' }
        Emit 'Assessment' $assessment
        foreach ($reason in $script:reasons) { Emit 'AssessmentReason' $reason }
    }

    Emit 'ReadOnlyReview' 'No file writes/copies/renames, ACL changes, database connections, HTTP requests, backup/restore, service control, IIS/AppPool mutation, or configuration changes.'
}
catch {
    # Deliberately omit exception text: providers can include configuration values in diagnostics.
    Add-Reason 'UNEXPECTED_READ_FAILURE'
    Emit 'Assessment' 'INCONCLUSIVE'
    foreach ($reason in $script:reasons) { Emit 'AssessmentReason' $reason }
}

Write-Output 'PocketVault Preflight'
Write-Output ($script:lines -join [Environment]::NewLine)
