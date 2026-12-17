$ErrorActionPreference = 'Stop'
$scriptPath = Join-Path $PSScriptRoot '..\web-backup-run.ps1'
$temp = Join-Path ([IO.Path]::GetTempPath()) ('pv-wrapper-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
try {
    $fake = Join-Path $temp 'fake-tool.ps1'
    @'
param([string] $Command, [string] $ConfigFlag, [string] $ConfigPath, [string] $ApplyFlag)
if ($env:PV_WRAPPER_OUTPUT) { [IO.File]::WriteAllText($env:PV_WRAPPER_OUTPUT, ($Command + '|' + $ConfigFlag + '|' + $ConfigPath + '|' + $ApplyFlag)) }
exit 7
'@ | Set-Content -LiteralPath $fake -Encoding utf8
    $outputFile = Join-Path $temp 'arguments.txt'
    $env:PV_WRAPPER_OUTPUT = $outputFile
    & $scriptPath retention -ConfigPath (Join-Path $temp 'external config.json') -Apply -ToolPath $fake
    if ($LASTEXITCODE -ne 7) { throw "Expected exit code 7, got $LASTEXITCODE." }
    if (-not (Test-Path -LiteralPath $outputFile)) { throw 'The wrapper did not invoke the CLI stub.' }
    $recorded = [IO.File]::ReadAllText($outputFile)
    if ($recorded -notlike 'retention|--config|*external config.json|--apply') { throw "Unexpected forwarded arguments: $recorded" }

    & $scriptPath status -ConfigPath (Join-Path $temp 'config.json') -Apply -ToolPath $fake 2>$null
    if ($LASTEXITCODE -ne 2) { throw "Expected invalid --apply exit code 2, got $LASTEXITCODE." }
    'Passed: wrapper argument validation and CLI exit-code propagation.'
}
finally {
    Remove-Item Env:PV_WRAPPER_OUTPUT -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force }
}
