function Assert-PocketVaultComposeResourcesOwned([string] $ProjectName) {
    if ($ProjectName -notmatch '^pvtest_[a-f0-9]{32}$') { throw 'Compose project name is invalid.' }

    $containerIds = @(& docker ps --all --quiet --filter "label=com.docker.compose.project=$ProjectName" 2>$null)
    if ($LASTEXITCODE -ne 0 -or $containerIds.Count -gt 1) { throw 'Compose container inventory is unavailable or unexpected.' }
    foreach ($containerId in $containerIds) {
        if ($containerId -notmatch '^[a-f0-9]{12,64}$') { throw 'Compose container identity is invalid.' }
        $labelsJson = & docker inspect --format '{{json .Config.Labels}}' $containerId 2>$null
        if ($LASTEXITCODE -ne 0) { throw 'Compose container ownership inspection failed.' }
        $labels = $labelsJson | ConvertFrom-Json
        if ($labels.'com.docker.compose.project' -cne $ProjectName -or
            $labels.'com.docker.compose.service' -cne 'sqlserver' -or
            $labels.'com.docker.compose.oneoff' -cne 'False') {
            throw 'Compose container labels do not match the expected test service.'
        }
    }

    $expectedVolumeName = "${ProjectName}_sql-data"
    $volumeNames = @(& docker volume ls --quiet --filter "label=com.docker.compose.project=$ProjectName" 2>$null)
    if ($LASTEXITCODE -ne 0 -or $volumeNames.Count -gt 1 -or ($volumeNames.Count -eq 1 -and $volumeNames[0] -cne $expectedVolumeName)) {
        throw 'Compose volume inventory is unavailable or unexpected.'
    }
    $volumeJson = & docker volume inspect --format '{{json .Labels}}' $expectedVolumeName 2>$null
    $volumeExists = $LASTEXITCODE -eq 0
    if ($volumeExists) {
        $volumeLabels = $volumeJson | ConvertFrom-Json
        if ($volumeLabels.'com.docker.compose.project' -cne $ProjectName -or $volumeLabels.'com.docker.compose.volume' -cne 'sql-data') {
            throw 'Compose volume ownership labels do not match the expected test volume.'
        }
    } elseif ($volumeNames.Count -ne 0) {
        throw 'Compose volume inspection failed.'
    }

    $expectedNetworkName = "${ProjectName}_test-isolated"
    $networkNames = @(& docker network ls --format '{{.Name}}' --filter "label=com.docker.compose.project=$ProjectName" 2>$null)
    if ($LASTEXITCODE -ne 0 -or $networkNames.Count -gt 1 -or ($networkNames.Count -eq 1 -and $networkNames[0] -cne $expectedNetworkName)) {
        throw 'Compose network inventory is unavailable or unexpected.'
    }
    $networkJson = & docker network inspect --format '{{json .Labels}}' $expectedNetworkName 2>$null
    $networkExists = $LASTEXITCODE -eq 0
    if ($networkExists) {
        $networkLabels = $networkJson | ConvertFrom-Json
        if ($networkLabels.'com.docker.compose.project' -cne $ProjectName -or $networkLabels.'com.docker.compose.network' -cne 'test-isolated') {
            throw 'Compose network ownership labels do not match the expected test network.'
        }
    } elseif ($networkNames.Count -ne 0) {
        throw 'Compose network inspection failed.'
    }
}

function Assert-NoReparsePointTree([string] $Path) {
    $root = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    if ($root.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Refusing recursive cleanup of a reparse point.' }
    foreach ($item in Get-ChildItem -LiteralPath $Path -Force -Recurse -ErrorAction Stop) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Refusing recursive cleanup of a tree containing a reparse point.' }
    }
}
