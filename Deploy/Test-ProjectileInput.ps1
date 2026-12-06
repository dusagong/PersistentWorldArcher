param([Parameter(Mandatory)][string]$Client, [string]$Label = 'projectile-input')
$ErrorActionPreference = 'Stop'
$binary = (Resolve-Path -LiteralPath $Client).Path
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$logs = Join-Path $repo ('Library/Validation/' + $Label + '-' + (Get-Date -Format yyyyMMdd-HHmmss))
New-Item -ItemType Directory -Path $logs -Force | Out-Null
$previous = @{}
foreach ($name in @('PWA_JOIN_CODE','PWA_GAME_PORT','PWA_HEALTH_PORT','PWA_DATA_DIR')) { $previous[$name] = [Environment]::GetEnvironmentVariable($name) }
$server = $null; $peer = $null
try {
    $env:PWA_JOIN_CODE = [Guid]::NewGuid().ToString('N')
    $env:PWA_GAME_PORT = '17979'; $env:PWA_HEALTH_PORT = '18094'; $env:PWA_DATA_DIR = Join-Path $logs 'accounts'
    $serverLog = Join-Path $logs 'server.log'; $peerLog = Join-Path $logs 'peer.log'
    $server = Start-Process -FilePath $binary -ArgumentList @('-batchmode','-nographics','-logFile',('"'+$serverLog+'"'),'-pwa-server','-pwa-projectile-input-validation') -WindowStyle Hidden -PassThru
    $until = (Get-Date).AddSeconds(30); $ready = $false
    while ((Get-Date) -lt $until -and -not $server.HasExited) {
        try { $ready = (Invoke-RestMethod http://127.0.0.1:18094/health -TimeoutSec 1).ready } catch { }
        if ($ready) { break }; Start-Sleep -Milliseconds 250
    }
    if (-not $ready) { throw 'Test server not ready' }
    $peer = Start-Process -FilePath $binary -ArgumentList @('-batchmode','-nographics','-logFile',('"'+$peerLog+'"'),'-pwa-connect','ws://127.0.0.1:17979','-pwa-code',$env:PWA_JOIN_CODE,'-pwa-name','ProjectileCheck','-pwa-account-mode','demo','-pwa-class','0','-pwa-party-probe') -WindowStyle Hidden -PassThru
    if (-not $server.WaitForExit(60000)) { throw 'Projectile test timed out' }
    Select-String -LiteralPath $serverLog -Pattern 'PWA_PROJECTILE_CHECK|PWA_PROJECTILE_INPUT_'
    if ($server.ExitCode -ne 0 -or -not (Select-String -LiteralPath $serverLog -Pattern 'PWA_PROJECTILE_INPUT_OK' -Quiet)) { throw "Projectile input regression failed. Logs: $logs" }
    "PWA_PROJECTILE_INPUT_VALIDATED $logs"
} finally {
    foreach ($process in @($peer,$server)) { if ($null -ne $process -and -not $process.HasExited) { Stop-Process -Id $process.Id -ErrorAction SilentlyContinue } }
    foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name,$previous[$name]) }
}
