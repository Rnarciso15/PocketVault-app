# Retenção dos backups do Web (ADR-0035). Sem efeitos: só decide o que ficava e o que saía, para se poder testar.
#
# Uma pasta de backup chama-se yyyyMMdd-HHmmss-<motivo>. Ficam, na união:
#   - os $Recent mais recentes;
#   - o mais recente de cada um dos $Daily dias mais recentes;
#   - o mais recente de cada uma das $Weekly semanas ISO mais recentes;
#   - os $PreUpdate mais recentes feitos antes de uma atualização (o que se guarda para poder voltar atrás).
# Nomes que não seguem o padrão nunca são candidatos: não são nossos, e apagá-los não é connosco.

Set-StrictMode -Version Latest

$script:BackupNamePattern = '^(?<day>\d{8})-(?<time>\d{6})-(?<reason>scheduled|pre-update)$'

# [Globalization.ISOWeek] só existe no .NET Core; o G4 corre o Windows PowerShell 5.1. A quinta-feira da semana decide o ano ISO.
function Get-IsoWeekKey {
    param([Parameter(Mandatory)][datetime]$Moment)
    $dayOfWeek = [int]$Moment.DayOfWeek
    if ($dayOfWeek -eq 0) { $dayOfWeek = 7 }
    $thursday = $Moment.Date.AddDays(4 - $dayOfWeek)
    $week = [math]::Floor(($thursday.DayOfYear - 1) / 7) + 1
    '{0}-W{1:00}' -f $thursday.Year, $week
}

function Get-BackupRetentionPlan {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]]$Names,
        [int]$Recent = 10,
        [int]$Daily = 5,
        [int]$Weekly = 4,
        [int]$PreUpdate = 3
    )

    $parsed = foreach ($name in $Names) {
        $match = [regex]::Match($name, $script:BackupNamePattern)
        if (-not $match.Success) { continue }
        $moment = [datetime]::ParseExact($match.Groups['day'].Value + $match.Groups['time'].Value, 'yyyyMMddHHmmss', [Globalization.CultureInfo]::InvariantCulture)
        [pscustomobject]@{
            Name   = $name
            Moment = $moment
            Day    = $moment.Date
            Week   = Get-IsoWeekKey $moment
            Reason = $match.Groups['reason'].Value
        }
    }

    $ordered = @($parsed | Sort-Object Moment -Descending)
    $reasons = @{}
    foreach ($item in $ordered) { $reasons[$item.Name] = New-Object System.Collections.Generic.List[string] }

    $ordered | Select-Object -First $Recent | ForEach-Object { $reasons[$_.Name].Add('recent') }

    $ordered | Group-Object Day | Sort-Object { $_.Group[0].Moment } -Descending | Select-Object -First $Daily |
        ForEach-Object { $reasons[$_.Group[0].Name].Add('daily') }

    $ordered | Group-Object Week | Sort-Object { $_.Group[0].Moment } -Descending | Select-Object -First $Weekly |
        ForEach-Object { $reasons[$_.Group[0].Name].Add('weekly') }

    $ordered | Where-Object Reason -eq 'pre-update' | Select-Object -First $PreUpdate | ForEach-Object { $reasons[$_.Name].Add('pre-update') }

    foreach ($item in $ordered) {
        [pscustomobject]@{
            Name = $item.Name
            Keep = $reasons[$item.Name].Count -gt 0
            Why  = ($reasons[$item.Name] -join ',')
        }
    }
}
