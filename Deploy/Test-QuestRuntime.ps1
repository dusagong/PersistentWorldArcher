param([Parameter(Mandatory)][string]$Client)
$ErrorActionPreference = 'Stop'
$binary = (Resolve-Path -LiteralPath $Client).Path
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$logs = Join-Path $repo ('Library/Validation/Quest-Runtime-' + (Get-Date -Format yyyyMMdd-HHmmss))
New-Item -ItemType Directory $logs -Force | Out-Null
function FreePort {
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
    $listener.Start(); $port=$listener.LocalEndpoint.Port; $listener.Stop(); return $port
}
$gamePort=FreePort; $healthPort=FreePort; $prior=@{}; $server=$null; $peer=$null
foreach($name in @('PWA_GAME_PORT','PWA_HEALTH_PORT','PWA_JOIN_CODE','PWA_DATA_DIR')){$prior[$name]=[Environment]::GetEnvironmentVariable($name)}
try {
    $env:PWA_GAME_PORT="$gamePort"; $env:PWA_HEALTH_PORT="$healthPort"; $env:PWA_JOIN_CODE=[Guid]::NewGuid().ToString('N'); $env:PWA_DATA_DIR=Join-Path $logs 'data'
    $server=Start-Process $binary -WindowStyle Hidden -PassThru -ArgumentList @('-batchmode','-nographics','-pwa-server','-pwa-quest-validation','-logFile',('"'+$logs+'/server.log"'))
    $until=[DateTime]::UtcNow.AddSeconds(35); $ready=$false
    while([DateTime]::UtcNow -lt $until -and !$server.HasExited){
        try{$ready=(Invoke-RestMethod "http://127.0.0.1:$healthPort/health" -TimeoutSec 1).ready}catch{}
        if($ready){break}; Start-Sleep -Milliseconds 250
    }
    if(!$ready){throw 'Quest server not ready'}
    $peer=Start-Process $binary -WindowStyle Hidden -PassThru -ArgumentList @('-batchmode','-nographics','-pwa-load-client','-pwa-connect',"ws://127.0.0.1:$gamePort",'-pwa-code',$env:PWA_JOIN_CODE,'-pwa-character-key',[Guid]::NewGuid().ToString('N'),'-pwa-account-mode','create','-pwa-name','QuestRuntimeCheck','-pwa-party-probe','-logFile',('"'+$logs+'/peer.log"'))
    if(!$server.WaitForExit(210000)){throw 'Quest runtime timed out'}
    Select-String ($logs+'/server.log') -Pattern 'quest target|question mark|PWA_QUEST_RUNTIME_(OK|FAILED)'
    if($server.ExitCode -ne 0 -or !(Select-String ($logs+'/server.log') -Pattern PWA_QUEST_RUNTIME_OK -Quiet)){throw "Quest runtime failed. Logs: $logs"}
    Write-Output "PWA_QUEST_RUNTIME_VALIDATED logs=$logs"
} finally {
    foreach($taskProcess in @($peer,$server)){if($taskProcess -and !$taskProcess.HasExited){Stop-Process -Id $taskProcess.Id}}
    foreach($name in $prior.Keys){[Environment]::SetEnvironmentVariable($name,$prior[$name])}
}
