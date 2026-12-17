[CmdletBinding()]
param([Parameter(Mandatory)][string]$Path)
$ErrorActionPreference = 'Stop'

function Find-LowerBound([double[]]$Values, [double]$Target) {
    $low = 0; $high = $Values.Length
    while ($low -lt $high) {
        $middle = [int][Math]::Floor(($low + $high) / 2)
        if ($Values[$middle] -lt $Target) { $low = $middle + 1 } else { $high = $middle }
    }
    return $low
}

function Find-UpperBound([double[]]$Values, [double]$Target) {
    $low = 0; $high = $Values.Length
    while ($low -lt $high) {
        $middle = [int][Math]::Floor(($low + $high) / 2)
        if ($Values[$middle] -le $Target) { $low = $middle + 1 } else { $high = $middle }
    }
    return $low
}

function Get-LinearPercentile([double[]]$Values, [double]$Percentile) {
    $position = ($Values.Length - 1) * $Percentile
    $lower = [int][Math]::Floor($position)
    $upper = [int][Math]::Ceiling($position)
    if ($lower -eq $upper) { return $Values[$lower] }
    return $Values[$lower] + (($Values[$upper] - $Values[$lower]) * ($position - $lower))
}

$resolved = (Resolve-Path -LiteralPath $Path).Path
$rows = Import-Csv -LiteralPath $resolved
$groups = @{}
foreach ($branch in @('eligible', 'no-current-proof', 'missing')) {
    $values = @($rows | Where-Object branch -EQ $branch | ForEach-Object { [double]$_.microseconds } | Sort-Object)
    if ($values.Count -lt 100) { throw "A distribuição '$branch' tem apenas $($values.Count) amostras; são necessárias pelo menos 100." }
    $groups[$branch] = [double[]]$values
    [pscustomobject]@{
        Branch = $branch; N = $values.Count
        MedianUs = [Math]::Round((Get-LinearPercentile $groups[$branch] .50), 2)
        P95Us = [Math]::Round((Get-LinearPercentile $groups[$branch] .95), 2)
        IQRUs = [Math]::Round((Get-LinearPercentile $groups[$branch] .75) - (Get-LinearPercentile $groups[$branch] .25), 2)
    }
}

foreach ($pair in @(@('eligible', 'no-current-proof'), @('eligible', 'missing'), @('no-current-proof', 'missing'))) {
    $left = $groups[$pair[0]]; $right = $groups[$pair[1]]
    [long]$greater = 0; [long]$less = 0
    foreach ($value in $left) {
        $greater += Find-LowerBound $right $value
        $less += $right.Length - (Find-UpperBound $right $value)
    }
    $delta = ($greater - $less) / ([double]$left.Length * $right.Length)
    [pscustomobject]@{ Comparison = "$($pair[0]) > $($pair[1])"; CliffsDelta = [Math]::Round($delta, 4) }
}
