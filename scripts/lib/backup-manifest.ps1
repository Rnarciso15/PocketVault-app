function Test-PocketVaultBackupManifest([string]$Folder) {
    $root = [IO.Path]::GetFullPath($Folder).TrimEnd('\')
    $manifestPath = Join-Path $root 'manifest.json'
    if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) { throw 'Falta manifest.json.' }
    $rootItem = Get-Item -LiteralPath $root -Force
    if (($rootItem.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'A pasta do backup é um caminho indireto.' }

    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    if ($manifest.format -ne 1 -or $null -eq $manifest.files) { throw 'Formato do manifest inválido.' }

    $listed = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in @($manifest.files)) {
        $relative = [string]$entry.path
        if ([string]::IsNullOrWhiteSpace($relative) -or $relative.Contains('\') -or $relative.Contains(':') -or $relative.StartsWith('/') -or
            $relative -match '^[A-Za-z]:' -or $relative -match '[\x00-\x1f]') {
            throw 'O manifest contém um caminho inválido.'
        }
        $segments = $relative.Split('/')
        if (@($segments | Where-Object { $_ -eq '' -or $_ -eq '.' -or $_ -eq '..' }).Count -ne 0 -or
            $relative -in @('manifest.json', 'backup.log')) {
            throw 'O manifest contém um caminho inválido ou reservado.'
        }
        if ($entry.bytes -is [bool] -or $entry.bytes -isnot [ValueType] -or [long]$entry.bytes -lt 0 -or
            [string]$entry.sha256 -notmatch '^[0-9a-fA-F]{64}$') {
            throw 'O manifest contém tamanho ou SHA-256 inválido.'
        }
        if (-not $listed.Add($relative)) { throw 'O manifest contém caminhos repetidos.' }

        $target = Join-Path $root ($segments -join [IO.Path]::DirectorySeparatorChar)
        $fullTarget = [IO.Path]::GetFullPath($target)
        if (-not $fullTarget.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            throw 'O manifest contém um caminho fora do backup.'
        }
        if (-not (Test-Path -LiteralPath $fullTarget -PathType Leaf)) { throw 'Falta um ficheiro declarado no manifest.' }
        $item = Get-Item -LiteralPath $fullTarget -Force
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'O backup contém um ficheiro indireto.' }
        if ([long]$item.Length -ne [long]$entry.bytes) { throw 'O tamanho de um ficheiro do backup não confere.' }
        $hash = (Get-FileHash -LiteralPath $fullTarget -Algorithm SHA256).Hash
        if (-not [StringComparer]::OrdinalIgnoreCase.Equals($hash, [string]$entry.sha256)) {
            throw 'O SHA-256 de um ficheiro do backup não confere.'
        }
    }

    # O tar inclui a pasta inteira. Recusa conteúdo não autenticado e reparse points, em vez de os enviar sem manifesto.
    $pending = New-Object 'System.Collections.Generic.Stack[string]'
    $pending.Push($root)
    while ($pending.Count -gt 0) {
        $directory = $pending.Pop()
        foreach ($item in Get-ChildItem -LiteralPath $directory -Force) {
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'O backup contém um caminho indireto.' }
            if ($item.PSIsContainer) {
                $pending.Push($item.FullName)
                continue
            }
            $relative = $item.FullName.Substring($root.Length + 1).Replace('\', '/')
            if ($relative -in @('manifest.json', 'backup.log')) { continue }
            if (-not $listed.Contains($relative)) { throw 'O backup contém um ficheiro fora do manifest.' }
        }
    }

    if ($listed.Count -eq 0) { throw 'O manifest não declara ficheiros.' }
    return $manifest
}
