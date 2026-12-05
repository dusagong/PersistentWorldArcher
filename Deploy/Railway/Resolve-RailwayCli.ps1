$ErrorActionPreference = 'Stop'
# The SDK checks process.env._ via execFileSync; Windows .cmd shims cannot satisfy that check.
$cache = (& npm.cmd config get cache).Trim()
if ($LASTEXITCODE -ne 0 -or -not $cache) { throw 'npm cache location could not be resolved.' }
function Find-NativeRailway {
    $installed = Get-Command railway.exe -ErrorAction SilentlyContinue
    $candidates = @()
    if ($installed) { $candidates += Get-Item -LiteralPath $installed.Source }
    $cacheRoot = Join-Path $cache '_npx'
    if (Test-Path -LiteralPath $cacheRoot) {
        $candidates += foreach ($directory in Get-ChildItem -LiteralPath $cacheRoot -Directory) {
            $binary = Join-Path $directory.FullName 'node_modules/@railway/cli/bin/railway.exe'
            if (Test-Path -LiteralPath $binary) { Get-Item -LiteralPath $binary }
        }
    }
    foreach ($candidate in $candidates | Sort-Object LastWriteTimeUtc -Descending) {
        $version = (& $candidate.FullName --version 2>$null | Out-String).Trim()
        if ($LASTEXITCODE -eq 0 -and $version -match 'railway\s+(\d+\.\d+\.\d+)' -and [version]$Matches[1] -ge [version]'5.42.1') {
            return $candidate.FullName
        }
    }
}
# Reuse a compatible official installation before resolving a registry dist-tag.
$selected = Find-NativeRailway
if ($selected) { return $selected }
& npx.cmd --yes '@railway/cli@5.77.1' --version | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Railway CLI could not be installed.' }
$selected = Find-NativeRailway
if (-not $selected) { throw 'Railway native executable was not found.' }
return $selected
