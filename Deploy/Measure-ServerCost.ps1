param(
    [string]$Image = 'pwa-cooperative-test:local',
    [Parameter(Mandatory)][string]$Label,
    [string]$Client = 'Builds/CooperativeWindows/PwaCoop.exe',
    [int]$IdleSeconds = 30,
    [int]$CombatSeconds = 60
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$logs = Join-Path $repo ('Library/Validation/Cost-' + $Label + '-' + (Get-Date -Format yyyyMMdd-HHmmss))
New-Item -ItemType Directory -Path $logs -Force | Out-Null
$binary = if ([IO.Path]::IsPathRooted($Client)) { $Client } else { Join-Path $repo $Client }
$container = 'pwa-cost-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
$children = [Collections.Generic.List[Diagnostics.Process]]::new()
$samples = [Collections.Generic.List[object]]::new()
$prior = $env:PWA_JOIN_CODE
function Sample([string]$phase) {
    $raw = docker exec $container sh -c 'cat /sys/fs/cgroup/cpu.stat; echo MEMORY; cat /sys/fs/cgroup/memory.current; echo STATS; cat /sys/fs/cgroup/memory.stat; echo NETWORK; cat /proc/net/dev'
    if ($LASTEXITCODE -ne 0) { throw 'Cannot sample server cgroup.' }
    $text = $raw -join "`n"
    $cpu = [regex]::Match($text, '(?m)^usage_usec (\d+)').Groups[1].Value
    $memory = [regex]::Match($text, 'MEMORY\s+(\d+)').Groups[1].Value
    $anon = [regex]::Match($text, '(?m)^anon (\d+)').Groups[1].Value
    $inactive = [regex]::Match($text, '(?m)^inactive_file (\d+)').Groups[1].Value
    $network = [regex]::Match($text, '(?m)^\s*eth0:\s*(\d+)\s+(?:\d+\s+){7}(\d+)')
    if (-not $network.Success) { throw 'Cannot sample container network counters.' }
    $samples.Add([pscustomobject]@{phase=$phase; time=[DateTime]::UtcNow.ToString('o'); cpuUsec=[long]$cpu; memoryBytes=[long]$memory; anonBytes=[long]$anon; workingBytes=([long]$memory-[long]$inactive);rxBytes=[long]$network.Groups[1].Value;txBytes=[long]$network.Groups[2].Value})
}
try {
    $imageId = docker image inspect --format '{{.Id}}' $Image
    if ($LASTEXITCODE -ne 0) { throw 'Measurement image does not exist.' }
    $env:PWA_JOIN_CODE = [Guid]::NewGuid().ToString('N')
    docker run -d --name $container --user 10001:10001 -p 127.0.0.1:18091:8080 -e PWA_JOIN_CODE --entrypoint /bin/sh $Image -c 'caddy run --config /app/Caddyfile --adapter caddyfile & exec /app/Server/PwaServer -batchmode -nographics -logFile - -pwa-server -pwa-field-soak-validation -pwa-server-profile' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Cost measurement container failed to start.' }
    $ready=$false
    for($i=0;$i -lt 80;$i++) { try {$ready=(Invoke-RestMethod http://127.0.0.1:18091/health -TimeoutSec 1).ready} catch {}; if($ready){break}; Start-Sleep -Milliseconds 300 }
    if(-not $ready){throw 'Cost measurement server did not become ready.'}
    Start-Sleep -Seconds 5
    $until=[DateTime]::UtcNow.AddSeconds($IdleSeconds)
    while([DateTime]::UtcNow -lt $until){Sample 'idle';Start-Sleep -Seconds 2}
    foreach($role in @('Leader','Member','Outsider','Healer')) {
        $class=if($role -eq 'Healer'){2}elseif($role -eq 'Leader'){1}else{0}
        $log=Join-Path $logs ($role+'.log')
        $child=Start-Process -FilePath $binary -WindowStyle Hidden -PassThru -ArgumentList @('-batchmode','-nographics','-logFile',('"'+$log+'"'),'-pwa-connect','ws://127.0.0.1:18091','-pwa-code',$env:PWA_JOIN_CODE,'-pwa-name',$role,'-pwa-account-mode','demo','-pwa-character-key',[Guid]::NewGuid().ToString('N'),'-pwa-class',$class,'-pwa-soak-seconds',$CombatSeconds)
        $children.Add($child)
        # Avoid measuring four simultaneous Unity startup/import spikes as server latency.
        Start-Sleep -Seconds 4
    }
    $until=[DateTime]::UtcNow.AddSeconds($CombatSeconds+35)
    while(($children | Where-Object {-not $_.HasExited}) -and [DateTime]::UtcNow -lt $until) {Sample 'combat'; Start-Sleep -Seconds 2}
    $passed=@(Get-ChildItem $logs -Filter '*.log' | Select-String -Pattern PWA_SOAK_OK).Count
    $result=[ordered]@{label=$Label;image=$Image;imageId=$imageId;idleSeconds=$IdleSeconds;combatSeconds=$CombatSeconds;clientsPassed=$passed;samples=$samples;logs=$logs}
    $result | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $logs measurement.json) -Encoding utf8
    "PWA_COST_MEASURED label=$Label clientsPassed=$passed logs=$logs"
    if ($passed -ne 4) { throw 'Four-client combat validation failed. Keep measurements as failed-run evidence only.' }
} finally {
    docker logs $container 2>&1 | Set-Content (Join-Path $logs server.log) -Encoding utf8
    docker rm -f $container | Out-Null
    foreach($child in $children){if(-not $child.HasExited){Stop-Process -Id $child.Id}}
    $env:PWA_JOIN_CODE=$prior
}
