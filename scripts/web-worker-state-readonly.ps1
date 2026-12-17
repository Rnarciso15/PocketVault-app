#Requires -Version 5.1
<#
.SYNOPSIS
    Enumera read-only os worker processes IIS do AppPool PocketVaultRecovery.
.DESCRIPTION
    Executar como Administrador no HOMECLOUD/G4, em PowerShell de 64 bits. Usa
    Microsoft.Web.Administration.ApplicationPool.WorkerProcesses para obter a associação
    estruturada IIS -> AppPool -> PID. Não usa appcmd nem lê command lines ou environments.
    Lê apenas estado do site/AppPool e parâmetros não sensíveis relacionados com ativação,
    idle timeout, recycling e proteção contra falhas rápidas. Não faz HTTP nem altera estado.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$script:output = [System.Collections.Generic.List[string]]::new()
$script:reasons = [System.Collections.Generic.List[string]]::new()
$siteName = 'PocketVault'
$poolName = 'PocketVaultRecovery'

function Emit([string]$Key, [object]$Value) {
    $text = if ($null -eq $Value -or [string]::IsNullOrWhiteSpace([string]$Value)) { 'NOT AVAILABLE' } else { [string]$Value }
    $script:output.Add("$Key=$text")
}

function Add-Reason([string]$Code) {
    if (-not $script:reasons.Contains($Code)) { $script:reasons.Add($Code) }
}

function Read-IisScalar([string]$Filter, [string]$Property, [string]$Label) {
    try {
        $result = Get-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' `
            -Filter $Filter -Name $Property -ErrorAction Stop
        $value = $result.Value
        if ($null -eq $value) { $value = $result }
        Emit $Label $value
    }
    catch {
        Emit $Label 'UNAVAILABLE'
        Add-Reason "CONFIG_READ_FAILED_$($Label -replace '[^A-Za-z0-9]','_')"
    }
}

function Get-SanitizedIisErrorCategory([Exception]$Exception) {
    $current = $Exception
    while ($null -ne $current) {
        $code = ([int64]$current.HResult -band 0xFFFF)
        if ($current -is [UnauthorizedAccessException] -or $code -eq 5) { return 'ACCESS_DENIED' }
        if ($current -is [IO.FileNotFoundException] -or $current -is [IO.FileLoadException]) { return 'ADMINISTRATION_API_ASSEMBLY_UNAVAILABLE' }
        if ($current -is [PlatformNotSupportedException] -or $current -is [TypeLoadException] -or $current -is [MissingMemberException]) { return 'ADMINISTRATION_API_UNAVAILABLE' }

        # Inspect exception text only in memory to classify common WAS/RPC failures; never emit it.
        if ([string]$current.Message -match '(?i)(WAS|World Wide Web Publishing|service.*not.*started|RPC server.*unavailable|cannot.*connect.*service)') {
            return 'IIS_WAS_UNAVAILABLE'
        }
        $current = $current.InnerException
    }
    return 'IIS_WORKER_ENUMERATION_FAILED'
}

try {
    Emit 'ObservationUtc' ([DateTime]::UtcNow.ToString('o'))
    Emit 'MachineName' ([Environment]::MachineName)
    if ([Environment]::MachineName -ine 'HOMECLOUD') { Add-Reason 'MACHINE_NAME_DIFFERS_FROM_EXPECTED_HOMECLOUD' }
    if ([IntPtr]::Size -ne 8) {
        Emit 'PowerShellArchitecture' '32-bit (use 64-bit PowerShell for IIS administration API)'
        Add-Reason 'REQUIRES_64_BIT_POWERSHELL'
    }
    else { Emit 'PowerShellArchitecture' '64-bit' }

    try {
        Import-Module WebAdministration -ErrorAction Stop
        $site = Get-Website -Name $siteName -ErrorAction Stop
        $poolState = (Get-WebAppPoolState -Name $poolName -ErrorAction Stop).Value
        Emit 'IIS.Site' $site.Name
        Emit 'IIS.SiteState' $site.State
        Emit 'IIS.SiteRoot' ([Environment]::ExpandEnvironmentVariables([string]$site.PhysicalPath))
        Emit 'IIS.Site.AppPool' $site.ApplicationPool
        Emit 'IIS.AppPool' $poolName
        Emit 'IIS.AppPoolState' $poolState
    }
    catch {
        Emit 'IIS.Identity' 'UNAVAILABLE'
        Add-Reason 'IIS_SITE_OR_APPPOOL_QUERY_FAILED'
        throw
    }

    # Query only individual non-secret settings. Never read/dump the full AppPool element,
    # since it can contain processModel credentials.
    $poolFilter = "system.applicationHost/applicationPools/add[@name='$poolName']"
    $processModelFilter = "$poolFilter/processModel"
    $recyclingFilter = "$poolFilter/recycling"
    $periodicRestartFilter = "$recyclingFilter/periodicRestart"
    $failureFilter = "$poolFilter/failure"
    Read-IisScalar $poolFilter 'startMode' 'AppPool.startMode'
    Read-IisScalar $poolFilter 'autoStart' 'AppPool.autoStart'
    Read-IisScalar $processModelFilter 'idleTimeout' 'AppPool.idleTimeout'
    Read-IisScalar $processModelFilter 'idleTimeoutAction' 'AppPool.idleTimeoutAction'
    Read-IisScalar $processModelFilter 'pingingEnabled' 'AppPool.pingingEnabled'
    Read-IisScalar $recyclingFilter 'disallowOverlappingRotation' 'AppPool.disallowOverlappingRotation'
    Read-IisScalar $recyclingFilter 'disallowRotationOnConfigChange' 'AppPool.disallowRotationOnConfigChange'
    Read-IisScalar $periodicRestartFilter 'time' 'AppPool.recycle.time'
    Read-IisScalar $periodicRestartFilter 'requests' 'AppPool.recycle.requests'
    Read-IisScalar $periodicRestartFilter 'memory' 'AppPool.recycle.memoryKb'
    Read-IisScalar $periodicRestartFilter 'privateMemory' 'AppPool.recycle.privateMemoryKb'
    Read-IisScalar $failureFilter 'rapidFailProtection' 'AppPool.rapidFailProtection'
    Read-IisScalar $failureFilter 'rapidFailProtectionInterval' 'AppPool.rapidFailProtectionInterval'
    Read-IisScalar $failureFilter 'rapidFailProtectionMaxCrashes' 'AppPool.rapidFailProtectionMaxCrashes'

    $siteAppFilter = "system.applicationHost/sites/site[@name='$siteName']/application[@path='/']"
    Read-IisScalar $siteAppFilter 'preloadEnabled' 'IIS.Site.preloadEnabled'
    try {
        $initialization = Get-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' `
            -Location $siteName -Filter 'system.webServer/applicationInitialization' `
            -Name 'doAppInitAfterRestart' -ErrorAction Stop
        Emit 'IIS.Site.doAppInitAfterRestart' $initialization.Value
    }
    catch {
        Emit 'IIS.Site.doAppInitAfterRestart' 'UNAVAILABLE'
        Add-Reason 'SITE_INITIALIZATION_CONFIG_READ_FAILED'
    }

    $wasServices = @()
    try {
        $wasServices = @(Get-Service -Name 'WAS','W3SVC' -ErrorAction Stop)
        foreach ($service in $wasServices) { Emit "Service.$($service.Name).State" $service.Status }
        if (@($wasServices | Where-Object { $_.Status -ne 'Running' }).Count -gt 0) {
            Add-Reason 'IIS_WAS_OR_W3SVC_NOT_RUNNING'
        }
    }
    catch {
        Emit 'Service.WAS_W3SVC.Query' 'UNAVAILABLE'
        Add-Reason 'IIS_WAS_SERVICE_STATE_UNAVAILABLE'
    }

    # Microsoft.Web.Administration reads the IIS worker list and preserves the AppPool association.
    # Only the worker collection is read; no configuration update method is invoked.
    $adminAssemblyPath = Join-Path $env:windir 'System32\inetsrv\Microsoft.Web.Administration.dll'
    if (-not (Test-Path -LiteralPath $adminAssemblyPath -PathType Leaf)) {
        Emit 'IIS.WorkerEnumeration.Api' 'ADMINISTRATION_ASSEMBLY_NOT_FOUND'
        Emit 'WorkerClassification' 'ENUMERATION_INCONCLUSIVE'
        Add-Reason 'ADMINISTRATION_API_ASSEMBLY_NOT_FOUND'
    }
    else {
        $manager = $null
        try {
            [void][Reflection.Assembly]::LoadFrom($adminAssemblyPath)
            $manager = New-Object Microsoft.Web.Administration.ServerManager
            $pool = $manager.ApplicationPools[$poolName]
            if ($null -eq $pool) {
                Emit 'IIS.WorkerEnumeration.Api' 'APPPOOL_NOT_FOUND_IN_SERVERMANAGER'
                Emit 'WorkerClassification' 'ENUMERATION_INCONCLUSIVE'
                Add-Reason 'APPPOOL_NOT_FOUND_IN_ADMINISTRATION_API'
            }
            else {
                $workers = @($pool.WorkerProcesses)
                Emit 'IIS.WorkerEnumeration.Api' 'Microsoft.Web.Administration.ApplicationPool.WorkerProcesses'
                Emit 'IIS.WorkerEnumeration.Count' $workers.Count

                if ($workers.Count -eq 0) {
                    Emit 'WorkerClassification' 'NO_ACTIVE_WORKER_CONFIRMED'
                }
                elseif ($workers.Count -eq 1) {
                    $worker = $workers[0]
                    $pidValue = [int]$worker.ProcessId
                    Emit 'IIS.Worker.PID' $pidValue
                    Emit 'IIS.Worker.State' $worker.State
                    try {
                        $process = Get-Process -Id $pidValue -ErrorAction Stop
                        Emit 'IIS.Worker.StartTimeUtc' $process.StartTime.ToUniversalTime().ToString('o')
                        Emit 'WorkerClassification' 'ONE_ACTIVE_WORKER_CONFIRMED'
                    }
                    catch {
                        Emit 'IIS.Worker.StartTimeUtc' 'UNAVAILABLE'
                        Emit 'WorkerClassification' 'ENUMERATION_INCONCLUSIVE'
                        Add-Reason 'WORKER_PID_CONFIRMED_BUT_STARTTIME_UNAVAILABLE'
                    }
                }
                else {
                    Emit 'WorkerClassification' 'MULTIPLE_WORKERS_CONFIRMED'
                    $index = 0
                    foreach ($worker in $workers) {
                        $index++
                        $pidValue = [int]$worker.ProcessId
                        Emit "IIS.Worker.$index.PID" $pidValue
                        Emit "IIS.Worker.$index.State" $worker.State
                        try {
                            $process = Get-Process -Id $pidValue -ErrorAction Stop
                            Emit "IIS.Worker.$index.StartTimeUtc" $process.StartTime.ToUniversalTime().ToString('o')
                        }
                        catch {
                            Emit "IIS.Worker.$index.StartTimeUtc" 'UNAVAILABLE'
                            Add-Reason 'ONE_OR_MORE_WORKER_STARTTIMES_UNAVAILABLE'
                        }
                    }
                }
            }
        }
        catch {
            $category = Get-SanitizedIisErrorCategory $_.Exception
            Emit 'IIS.WorkerEnumeration.Api' "ERROR ($category)"
            Emit 'WorkerClassification' 'ENUMERATION_INCONCLUSIVE'
            Add-Reason "WORKER_API_$category"
        }
        finally {
            if ($null -ne $manager) { $manager.Dispose() }
        }
    }

    if ($script:reasons.Count -eq 0) {
        Emit 'DiagnosticStatus' 'READ-ONLY-COMPLETE'
    }
    else {
        Emit 'DiagnosticStatus' 'INCONCLUSIVE'
        foreach ($reason in $script:reasons) { Emit 'DiagnosticReason' $reason }
    }
    Emit 'ReadOnlyReview' 'No appcmd, HTTP, database, file-write, backup/restore, service control, AppPool control, IIS mutation, command-line or process-environment inspection.'
}
catch {
    if (-not ($script:output -match '^WorkerClassification=')) {
        Emit 'WorkerClassification' 'ENUMERATION_INCONCLUSIVE'
    }
    if ($script:reasons.Count -eq 0) { Add-Reason 'UNEXPECTED_READ_FAILURE' }
    if (-not ($script:output -match '^DiagnosticStatus=')) {
        Emit 'DiagnosticStatus' 'INCONCLUSIVE'
        foreach ($reason in $script:reasons) { Emit 'DiagnosticReason' $reason }
    }
}

Write-Output 'PocketVault Worker Diagnostic'
Write-Output ($script:output -join [Environment]::NewLine)
