<#
.SYNOPSIS
    Runs the generated test matrix locally, like CI does.

.DESCRIPTION
    Runs each configuration of the matrix that the build generates in <test output>/e2e-matrix, in its own test process,
    with the configuration's environment variables and test filter, and prints a summary of the results. Build the test
    project first. See the README's "Test matrix" section.

.PARAMETER TestDir
    The test project's output directory. Defaults to the Debug output.

.PARAMETER Configuration
    The build configuration of the default test output directory.

.PARAMETER Name
    Runs only these configurations of the matrix.

.PARAMETER Shard
    Runs only the configurations of this shard.

.PARAMETER Filter
    A test filter that each configuration combines with its own, for example "FullyQualifiedName~RoutingTest".

.PARAMETER ResultsDir
    Where the test results go. Defaults to TestResults/matrix in the test output directory.

.EXAMPLE
    ./run-matrix.ps1 -Filter "FullyQualifiedName~RoutingTest"

.EXAMPLE
    ./run-matrix.ps1 -Name Server-Global-Prerender, WebAssembly-Global-Prerender
#>
[CmdletBinding()]
param(
    [string]$TestDir,
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [string[]]$Name,
    [int]$Shard,
    [string]$Filter,
    [string]$ResultsDir
)

$ErrorActionPreference = 'Stop'

$repoRoot = Resolve-Path "$PSScriptRoot/../../../../.."
if (-not $TestDir) {
    $TestDir = Join-Path $repoRoot "artifacts/bin/Microsoft.AspNetCore.Components.E2E.Next.Tests/$Configuration/net12.0"
}

$matrixDir = Join-Path $TestDir 'e2e-matrix'
$matrixFile = Join-Path $matrixDir 'matrix.json'
if (-not (Test-Path $matrixFile)) {
    throw "'$matrixFile' doesn't exist. Build the test project first."
}

if (-not $ResultsDir) {
    $ResultsDir = Join-Path $TestDir 'TestResults/matrix'
}

$configurations = (Get-Content $matrixFile -Raw | ConvertFrom-Json).configurations

# A configuration sets only the variables that differ from the defaults, so the others must be unset.
$matrixVariables = $configurations | ForEach-Object { $_.environment.PSObject.Properties.Name } | Sort-Object -Unique
$savedVariables = @{}
$matrixVariables | ForEach-Object { $savedVariables[$_] = [Environment]::GetEnvironmentVariable($_) }

if ($Name) {
    $unknown = $Name | Where-Object { $_ -notin $configurations.name }
    if ($unknown) {
        throw "The matrix doesn't run $($unknown -join ', '). It runs $($configurations.name -join ', ')."
    }

    $configurations = $configurations | Where-Object { $_.name -in $Name }
}

if ($Shard) {
    $configurations = $configurations | Where-Object { $_.shard -eq $Shard }
}

$dotnet = Join-Path $repoRoot '.dotnet/dotnet'
if (-not (Test-Path $dotnet) -and -not (Test-Path "$dotnet.exe")) {
    $dotnet = 'dotnet'
}

$testAssembly = Join-Path $TestDir 'Microsoft.AspNetCore.Components.E2E.Next.Tests.dll'
$summary = @()
foreach ($entry in $configurations) {
    $configurationFilter = @($entry.filter, $Filter) | Where-Object { $_ }
    $combinedFilter = if ($configurationFilter.Count -gt 1) { ($configurationFilter | ForEach-Object { "($_)" }) -join '&' } else { "$configurationFilter" }
    $configurationResults = Join-Path $ResultsDir $entry.name
    $trx = Join-Path $configurationResults "$($entry.name).trx"
    Remove-Item $trx -ErrorAction SilentlyContinue

    $arguments = @('exec', $testAssembly, '--results-directory', $configurationResults, '--report-trx', '--report-trx-filename', "$($entry.name).trx")
    if ($combinedFilter) {
        $arguments += @('--filter', $combinedFilter)
    }

    Write-Host "=== $($entry.name) $(if ($combinedFilter) { "($combinedFilter)" })" -ForegroundColor Cyan
    $matrixVariables | ForEach-Object { [Environment]::SetEnvironmentVariable($_, $null) }
    $entry.environment.PSObject.Properties | ForEach-Object { [Environment]::SetEnvironmentVariable($_.Name, $_.Value) }
    $env:E2E_ARTIFACTS_DIR = Join-Path $configurationResults 'test-artifacts'
    $stopwatch = [Diagnostics.Stopwatch]::StartNew()
    try {
        & $dotnet @arguments
        $exitCode = $LASTEXITCODE
    }
    finally {
        $matrixVariables | ForEach-Object { [Environment]::SetEnvironmentVariable($_, $savedVariables[$_]) }
        $env:E2E_ARTIFACTS_DIR = $null
    }

    # MSTest keeps a copy of each result file of its own, besides the TRX's and test-artifacts.
    Get-ChildItem $configurationResults -Directory -Filter 'MSTest-*' -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force

    $counters = if (Test-Path $trx) { ([xml](Get-Content $trx -Raw)).TestRun.ResultSummary.Counters }
    $summary += [pscustomobject]@{
        Configuration = $entry.name
        ExitCode = $exitCode
        Minutes = [math]::Round($stopwatch.Elapsed.TotalMinutes, 1)
        Total = $counters.total
        Passed = $counters.passed
        Failed = $counters.failed
        Skipped = if ($counters) { [int]$counters.total - [int]$counters.executed }
    }
}

$summary | Format-Table -AutoSize
if ($summary | Where-Object ExitCode -ne 0) {
    exit 1
}
