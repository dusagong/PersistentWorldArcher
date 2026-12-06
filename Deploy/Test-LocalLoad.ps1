param(
    [Parameter(Mandatory)][string]$Client,
    [ValidateRange(1,100)][int]$Players = 4,
    [ValidateSet('Idle','Combat')][string]$Mode = 'Idle',
    [ValidateRange(30,300)][int]$Seconds = 30,
    [ValidateRange(128,4096)][int]$ClientBudgetMB = 384
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$binary = (Resolve-Path -LiteralPath $Client).Path
$logs = Join-Path $repo ('Library/Validation/Load-' + $Mode + '-' + $Players + '-' + (Get-Date -Format yyyyMMdd-HHmmss))
New-Item -ItemType Directory -Path $logs -Force | Out-Null
$freeMB = (Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1024
if ($freeMB -lt ($Players * $ClientBudgetMB + 3072)) {
    $failure = "Not enough load-generator RAM for $Players real Unity clients. Available MB: $([int]$freeMB). No clients launched."
    [ordered]@{passed=$false;mode=$Mode;requestedPlayers=$Players;phase='generator-preflight';failure=$failure;clientBudgetMB=$ClientBudgetMB;availableMB=$freeMB;serverCapacityResult='not measured'} |
        ConvertTo-Json | Set-Content (Join-Path $logs 'result.json') -Encoding utf8
    throw $failure
}
function FreePort {
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
    $listener.Start(); $port = $listener.LocalEndpoint.Port; $listener.Stop(); return $port
}
$gamePort = FreePort; $healthPort = FreePort
$previous = @{}; $children = [Collections.Generic.List[Diagnostics.Process]]::new(); $samples = [Collections.Generic.List[object]]::new()
foreach($name in @('PWA_JOIN_CODE','PWA_GAME_PORT','PWA_HEALTH_PORT','PWA_DATA_DIR','PWA_MAX_PLAYERS','PWA_TOWN_CAPACITY','PWA_FIELD_CAPACITY')) { $previous[$name] = [Environment]::GetEnvironmentVariable($name) }
$server = $null; $passed = $false; $failure = ''
try {
    $env:PWA_JOIN_CODE = [Guid]::NewGuid().ToString('N'); $env:PWA_GAME_PORT = "$gamePort"; $env:PWA_HEALTH_PORT = "$healthPort"
    $env:PWA_DATA_DIR = Join-Path $logs 'data'; $env:PWA_MAX_PLAYERS = "$Players"; $env:PWA_TOWN_CAPACITY = "$Players"; $env:PWA_FIELD_CAPACITY = "$Players"
    $flags = @('-batchmode','-nographics','-pwa-server','-pwa-server-profile','-logFile',('"'+(Join-Path $logs 'server.log')+'"'))
    if($Mode -eq 'Combat') { $flags += '-pwa-field-soak-validation' }
    $server = Start-Process $binary -ArgumentList $flags -WindowStyle Hidden -PassThru
    $until = [DateTime]::UtcNow.AddSeconds(35); $ready = $false
    while([DateTime]::UtcNow -lt $until -and !$server.HasExited) {
        try { $ready = (Invoke-RestMethod "http://127.0.0.1:$healthPort/health" -TimeoutSec 1).ready } catch {}
        if($ready){break}; Start-Sleep -Milliseconds 250
    }
    if(!$ready){throw 'Local load server did not start'}
    for($i=0;$i -lt $Players;$i++) {
        if((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1024 -lt 2048) { throw 'Stopped client launch: less than 2 GB free RAM' }
        $flags = @('-batchmode','-nographics','-pwa-load-client','-logFile',('"'+(Join-Path $logs "client-$i.log")+'"'),'-pwa-connect',"ws://127.0.0.1:$gamePort",'-pwa-code',$env:PWA_JOIN_CODE,'-pwa-account-mode','demo','-pwa-name',"Load$i",'-pwa-character-key',[Guid]::NewGuid().ToString('N'),'-pwa-class',"$($i % 3)")
        if($Mode -eq 'Combat'){ $flags += @('-pwa-soak-seconds',"$Seconds") }
        $children.Add((Start-Process $binary -ArgumentList $flags -WindowStyle Hidden -PassThru)); Start-Sleep -Milliseconds 750
    }
    $until = [DateTime]::UtcNow.AddSeconds(35)
    do {
        $health = Invoke-RestMethod "http://127.0.0.1:$healthPort/health" -TimeoutSec 2
        if($health.players -eq $Players){break}; Start-Sleep -Milliseconds 300
    } while([DateTime]::UtcNow -lt $until)
    if($health.players -ne $Players){throw 'Not all requested clients joined'}
    $overflowLog = Join-Path $logs 'overflow.log'
    $overflow = Start-Process $binary -WindowStyle Hidden -PassThru -ArgumentList @('-batchmode','-nographics','-logFile',('"'+$overflowLog+'"'),'-pwa-connect',"ws://127.0.0.1:$gamePort",'-pwa-code',$env:PWA_JOIN_CODE,'-pwa-probe','-pwa-expect-reject','-pwa-account-mode','demo')
    $children.Add($overflow)
    if(!$overflow.WaitForExit(25000) -or $overflow.ExitCode -ne 0 -or !(Select-String $overflowLog -Pattern PWA_REJECTION_PROBE_OK -Quiet)){throw 'Capacity overflow was not rejected'}
    $started = [DateTime]::UtcNow; $until = $started.AddSeconds($Seconds + $(if($Mode -eq 'Combat'){20}else{0}))
    while([DateTime]::UtcNow -lt $until) {
        if($server.HasExited){throw 'Server exited during load'}
        $server.Refresh(); $health = Invoke-RestMethod "http://127.0.0.1:$healthPort/health" -TimeoutSec 3
        $samples.Add([pscustomobject]@{utc=[DateTime]::UtcNow.ToString('o');players=$health.players;cpuSeconds=$server.TotalProcessorTime.TotalSeconds;memoryMB=$server.WorkingSet64/1MB;ready=$health.ready})
        if($Mode -eq 'Idle' -and $health.players -ne $Players){throw 'Idle player disconnected'}
        if($Mode -eq 'Combat' -and !($children | Select-Object -First $Players | Where-Object {!$_.HasExited})){break}
        Start-Sleep -Seconds 1
    }
    if($Mode -eq 'Combat') {
        $ok = @(Get-ChildItem $logs -Filter 'client-*.log' | Select-String -Pattern PWA_SOAK_OK)
        if($ok.Count -ne $Players){throw "Combat probes passed $($ok.Count)/$Players"}
    }
    $passed = $true
} catch { $failure = $_.Exception.Message }
finally {
    $steady = @($samples | Where-Object players -eq $Players); $cores = $null
    if($steady.Count -gt 1) { $duration = ([DateTime]$steady[-1].utc - [DateTime]$steady[0].utc).TotalSeconds; if($duration -gt 0){$cores=($steady[-1].cpuSeconds-$steady[0].cpuSeconds)/$duration} }
    [ordered]@{passed=$passed;failure=$failure;mode=$Mode;requestedPlayers=$Players;seconds=$Seconds;localOnly=$true;serverAverageCores=$cores;serverPeakMemoryMB=($samples|Measure-Object memoryMB -Maximum).Maximum;fullPopulationSamples=$steady.Count;samples=$samples} | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $logs 'result.json') -Encoding utf8
    foreach($child in $children){if(!$child.HasExited){Stop-Process -Id $child.Id}}
    if($server -and !$server.HasExited){Stop-Process -Id $server.Id}
    foreach($name in $previous.Keys){[Environment]::SetEnvironmentVariable($name,$previous[$name])}
}
Write-Output "PWA_LOCAL_LOAD_RESULT passed=$passed mode=$Mode players=$Players logs=$logs"
if(!$passed){throw $failure}
