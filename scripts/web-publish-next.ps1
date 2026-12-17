#Requires -Version 5.1
<#
.SYNOPSIS
    Publishes PocketVault Web into a NEW, empty folder, ready to be swapped in on the G4.

.DESCRIPTION
    It never writes to a running deployment. It refuses any output folder that already has
    content, publishes the Web host (and, with -WithTools, the replica importer), and checks what a swap
    depends on:

      - the client build is there: without wwwroot\dist\.vite\manifest.json a Production host
        refuses to start;
      - nothing that belongs to the running site came along: replica\ and
        appsettings.Production.json are the site's own and are copied from it, never from here.

    The steps that touch the G4 (copying site data, switching the IIS physical path, rollback)
    were in the G4 runbook (removed 2026-12-17; see git history) and are run by hand.

.PARAMETER Output
    A folder that does not exist yet, or is empty. Not the deployment folder in use.

.PARAMETER WithTools
    Also publish PocketVault.WebReplicaImport into it.
#>
param(
    [Parameter(Mandatory)] [string] $Output,
    [switch] $WithTools
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
Set-Location $root

$target = [System.IO.Path]::GetFullPath($Output)
if ((Test-Path $target) -and (Get-ChildItem -LiteralPath $target -Force | Select-Object -First 1)) {
    Write-Host "Refusing '$target': it is not empty. Publish into a new folder, never over a site in use." -ForegroundColor Red
    exit 1
}

if (-not (Get-Command node -ErrorAction SilentlyContinue)) {
    Write-Host 'Node is required: the Web client is compiled with Vite during the build.' -ForegroundColor Red
    exit 1
}

dotnet publish src/PocketVault.Web/PocketVault.Web.csproj -c Release -r win-x64 --self-contained true -o $target --nologo -m:1
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if ($WithTools) {
    foreach ($tool in 'tools/PocketVault.WebReplicaImport/PocketVault.WebReplicaImport.csproj') {
        dotnet publish $tool -c Release -r win-x64 --self-contained true -o $target --nologo -m:1
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
}

$problems = @()
if (-not (Test-Path (Join-Path $target 'wwwroot\dist\.vite\manifest.json'))) {
    $problems += 'wwwroot\dist\.vite\manifest.json is missing: a Production host would refuse to start.'
}
foreach ($own in 'replica', 'appsettings.Production.json') {
    if (Test-Path (Join-Path $target $own)) {
        $problems += "'$own' is in the output. It belongs to the running site and must be copied from it."
    }
}
if ($problems.Count -gt 0) {
    $problems | ForEach-Object { Write-Host $_ -ForegroundColor Red }
    exit 1
}

Write-Host "Published to $target" -ForegroundColor Green
Write-Host 'Next: copy replica\ and appsettings.Production.json from the running site with'
Write-Host 'robocopy /COPYALL, then switch the IIS physical path. The G4 runbook was removed (see git history).'
