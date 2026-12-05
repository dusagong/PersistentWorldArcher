param(
    [Parameter(Mandatory)][string]$Baseline,
    [Parameter(Mandatory)][string]$Optimized,
    [Parameter(Mandatory)][string]$Output
)
$ErrorActionPreference = 'Stop'
function Summarize([string]$path) {
    $data = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
    if ($data.clientsPassed -ne 4) { throw "A four-player combat run did not pass: $path" }
    $result = [ordered]@{label=$data.label;image=$data.image;clientsPassed=$data.clientsPassed;source=(Resolve-Path -LiteralPath $path).Path}
    foreach($phase in @('idle','combat')) {
        $all = @($data.samples | Where-Object phase -eq $phase)
        if($all.Count -lt 3){throw "Insufficient $phase samples: $path"}
        # All four clients are connected here; omit startup and staggered departures.
        $start=[datetime]$all[0].time; $end=[datetime]$all[-1].time
        $a = if($phase -eq 'combat') {@($all | Where-Object {([datetime]$_.time) -ge $start.AddSeconds(5) -and ([datetime]$_.time) -le $end.AddSeconds(-15)})} else {$all}
        if($a.Count -lt 3){throw "Insufficient steady $phase samples: $path"}
        $seconds=(([datetime]$a[-1].time)-([datetime]$a[0].time)).TotalSeconds
        $cpu=($a[-1].cpuUsec-$a[0].cpuUsec)/1e6/$seconds
        $working=($a|Measure-Object workingBytes -Average).Average
        $anon=($a|Measure-Object anonBytes -Average).Average
        $result[$phase]=[ordered]@{seconds=$seconds;cpuVcpu=$cpu;workingMiB=$working/1MB;anonMiB=$anon/1MB;
            # Resource-only scenario: constant phase for a full month. Excludes network, storage and plan minimum.
            monthlyCpuRamUsd=$cpu*20+$working/1GB*10}
        if ($null -ne $a[0].PSObject.Properties['txBytes']) {
            $tx=($a[-1].txBytes-$a[0].txBytes)/$seconds
            $result[$phase].egressKiBPerSecond=$tx/1KB
            $result[$phase].monthlyEgressUsd=$tx*(30*24*60*60)/1e9*.05
            $result[$phase].monthlyResourceScenarioUsd=$result[$phase].monthlyCpuRamUsd+$result[$phase].monthlyEgressUsd
        }
    }
    return $result
}
$before=Summarize $Baseline; $after=Summarize $Optimized
$change=[ordered]@{}
foreach($phase in @('idle','combat')) {
    $change[$phase]=[ordered]@{cpuReductionPercent=(1-$after[$phase].cpuVcpu/$before[$phase].cpuVcpu)*100;
        workingMemoryReductionPercent=(1-$after[$phase].workingMiB/$before[$phase].workingMiB)*100;
        resourceScenarioReductionPercent=(1-$after[$phase].monthlyCpuRamUsd/$before[$phase].monthlyCpuRamUsd)*100}
    if ($before[$phase].egressKiBPerSecond -gt 0) {
        $change[$phase].egressReductionPercent=(1-$after[$phase].egressKiBPerSecond/$before[$phase].egressKiBPerSecond)*100
        $change[$phase].includingEgressScenarioReductionPercent=(1-$after[$phase].monthlyResourceScenarioUsd/$before[$phase].monthlyResourceScenarioUsd)*100
    }
}
$report=[ordered]@{baseline=$before;optimized=$after;change=$change;
    caveats=@('Local Docker cgroup samples, not production invoices.','Linux file cache excluded from working memory.','Sampling docker exec adds a small equal overhead.','Combat uses the same clients and scenario, with randomized combat, not an identical replay.','Monthly amounts are 24/7 CPU/RAM scenarios, not a billing forecast.')}
$report|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $Output -Encoding utf8
$report|ConvertTo-Json -Depth 8
