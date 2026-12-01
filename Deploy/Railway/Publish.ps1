param(
    [string]$ProjectId = '47a1c1c3-6eb7-44d1-a4dd-ba1d478437a4',
    [string]$Service = 'pwa-game-server',
    [string]$DeploymentEnvironment = 'production',
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Prepare-Deployment.ps1') -SkipBuild:$SkipBuild
$bundleRoot = Join-Path (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path 'Builds/Railway'
$railwayExe = & (Join-Path $PSScriptRoot 'Resolve-RailwayCli.ps1')
& $railwayExe whoami
if ($LASTEXITCODE -ne 0) { throw 'Run npx @railway/cli login first.' }
# Explicit project/service and upload root prevent deploying unrelated coursework or credentials.
Push-Location -LiteralPath $bundleRoot
$previousExecutableHint = $env:_
try {
    $env:_ = $railwayExe
    $linked = & $railwayExe status --json | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or $linked.id -ne $ProjectId -or
        -not ($linked.environments.edges.node | Where-Object { $_.name -eq $DeploymentEnvironment -or $_.id -eq $DeploymentEnvironment })) {
        throw 'Link the deployment bundle to the requested project/environment before applying IaC.'
    }
    if ($Service -notin @('pwa-game-server', 'e777e04e-8bde-4329-a652-1f5b0ba76c44')) {
        throw 'This IaC file owns pwa-game-server only. Update the authoring file before targeting another service.'
    }
    if (-not (Test-Path -LiteralPath (Join-Path $bundleRoot '../../node_modules/railway/package.json'))) {
        & npm.cmd ci --ignore-scripts --prefix (Resolve-Path (Join-Path $bundleRoot '../..')).Path
        if ($LASTEXITCODE -ne 0) { throw 'Install the Railway IaC SDK before publishing.' }
    }
    & $railwayExe config apply --environment $DeploymentEnvironment --yes
    if ($LASTEXITCODE -ne 0) { throw 'Infrastructure configuration was not applied; no upload was attempted.' }
    # Keep the upload contents and the CLI deployment context rooted in the same bundle.
    & $railwayExe up . --path-as-root --no-gitignore --project $ProjectId --environment $DeploymentEnvironment --service $Service --detach
    if ($LASTEXITCODE -ne 0) { throw 'Railway upload failed.' }
} finally { $env:_ = $previousExecutableHint; Pop-Location }
Write-Output 'Upload accepted. Check Railway deployment status and /health before distributing the server address.'
