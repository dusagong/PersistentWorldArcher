param([Parameter(Mandatory)][string]$Client, [string]$Label = 'projectile-input', [switch]$Skills, [switch]$Capture)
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
    $testFlag = if($Skills){'-pwa-skill-visibility-validation'}else{'-pwa-projectile-input-validation'}
    $server = Start-Process -FilePath $binary -ArgumentList @('-batchmode','-nographics','-logFile',('"'+$serverLog+'"'),'-pwa-server',$testFlag) -WindowStyle Hidden -PassThru
    $until = (Get-Date).AddSeconds(30); $ready = $false
    while ((Get-Date) -lt $until -and -not $server.HasExited) {
        try { $ready = (Invoke-RestMethod http://127.0.0.1:18094/health -TimeoutSec 1).ready } catch { }
        if ($ready) { break }; Start-Sleep -Milliseconds 250
    }
    if (-not $ready) { throw 'Test server not ready' }
    $peerFlags = if($Capture){@('-screen-width','1280','-screen-height','720','-screen-fullscreen','0','-pwa-quest-capture',('"'+$logs+'"'))}else{@('-batchmode','-nographics')}
    $windowStyle=if($Capture){'Normal'}else{'Hidden'}
    $peer = Start-Process -FilePath $binary -ArgumentList ($peerFlags + @('-logFile',('"'+$peerLog+'"'),'-pwa-connect','ws://127.0.0.1:17979','-pwa-code',$env:PWA_JOIN_CODE,'-pwa-name','ProjectileCheck','-pwa-account-mode','demo','-pwa-class','0','-pwa-party-probe')) -WindowStyle $windowStyle -PassThru
    if (-not $server.WaitForExit(60000)) { throw 'Projectile test timed out' }
    Select-String -LiteralPath $serverLog -Pattern 'PWA_PROJECTILE_INPUT_|PWA_SKILL_VISIBILITY_'
    $passed=if($Skills){Select-String -LiteralPath $serverLog -Pattern 'PWA_SKILL_VISIBILITY_RESULT checks=\d+ failures=0' -Quiet}else{Select-String -LiteralPath $serverLog -Pattern 'PWA_PROJECTILE_INPUT_OK' -Quiet}
    if ($server.ExitCode -ne 0 -or -not $passed) { throw "Projectile/skill regression failed. Logs: $logs" }
    "PWA_PROJECTILE_INPUT_VALIDATED $logs"
} finally {
    foreach ($process in @($peer,$server)) { if ($null -ne $process -and -not $process.HasExited) { Stop-Process -Id $process.Id -ErrorAction SilentlyContinue } }
    foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name,$previous[$name]) }
}
