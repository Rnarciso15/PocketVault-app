# SPDX-License-Identifier: AGPL-3.0-only
# Copyright (c) 2026 Rodrigo Narciso
<#
.SYNOPSIS
  Fase E: axe-core sobre o site público (marketing/dist, servido por um servidor estático descartável) com a imagem oficial
  do Playwright. Resultados em artifacts\security\a11y\<Label>. Nada é instalado no repositório.
#>
[CmdletBinding()]
param([string] $Label = "a11y-$(Get-Date -Format 'yyyyMMdd-HHmmss')", [string] $PlaywrightImage = 'mcr.microsoft.com/playwright:v1.55.0-noble')
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$repo = (Resolve-Path (Join-Path $here '..\..')).Path
$root = Join-Path $repo "artifacts\security\a11y\$Label"
New-Item -ItemType Directory -Force $root | Out-Null
$paths = (Get-ChildItem (Join-Path $repo 'marketing\dist') -Recurse -Filter *.html | ForEach-Object {
    $rel = '/' + ($_.FullName.Substring((Join-Path $repo 'marketing\dist').Length + 1) -replace '\\', '/' -replace 'index\.html$', '')
    $rel }) -join ' '
$script = @'
set -e
mkdir -p /work && cd /work && npm init -y >/dev/null 2>&1 && npm i --silent playwright@1.55.0 @axe-core/playwright http-server >/dev/null 2>&1
npx --no-install http-server /site -p 8123 -s >/dev/null 2>&1 &
sleep 2
cp /scripts/axe-scan.mjs /work/ && node /work/axe-scan.mjs http://127.0.0.1:8123 /out/axe-site.json __PATHS__
'@.Replace('__PATHS__', $paths)
& docker run --rm -v "$(Join-Path $repo 'marketing\dist'):/site:ro" -v "$(Join-Path $repo 'scripts\a11y'):/scripts:ro" -v "${root}:/out" -e NPM_CONFIG_UPDATE_NOTIFIER=false $PlaywrightImage bash -lc $script | Out-Host
