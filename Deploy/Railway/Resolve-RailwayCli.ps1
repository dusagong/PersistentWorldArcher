$ErrorActionPreference = 'Stop'
# The SDK checks process.env._ via execFileSync; Windows .cmd shims cannot satisfy that check.
$installed = Get-Command railway.exe -ErrorAction SilentlyContinue
if ($installed) { return $installed.Source }
& npx.cmd --yes @railway/cli --version | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Railway CLI could not be installed.' }
$cache = (& npm.cmd config get cache).Trim()
$candidates = foreach ($directory in Get-ChildItem -LiteralPath (Join-Path $cache '_npx') -Directory) {
    $binary = Join-Path $directory.FullName 'node_modules/@railway/cli/bin/railway.exe'
    if (Test-Path -LiteralPath $binary) { Get-Item -LiteralPath $binary }
}
$selected = $candidates | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
if (-not $selected) { throw 'Railway native executable was not found.' }
return $selected.FullName
