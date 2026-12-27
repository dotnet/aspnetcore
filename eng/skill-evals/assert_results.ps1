#requires -Version 7.0
param(
    [Parameter(Mandatory = $true, ParameterSetName = 'Output')]
    [string]$OutputDirectory,

    [Parameter(Mandatory = $true, ParameterSetName = 'Run')]
    [string]$RunDirectory,

    [string]$Variant,

    [ValidateRange(0.0, 1.0)]
    [double]$MinimumPassRate = 1.0
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3

function Assert-NoGraderError {
    param($Grade, [string]$Variant)

    if ($Grade.PSObject.Properties['status'] -and $Grade.status -eq 'error') {
        throw "The '$Variant' variant has a grader error."
    }
    if ($Grade.PSObject.Properties['details']) {
        foreach ($detail in $Grade.details) {
            Assert-NoGraderError $detail $Variant
        }
    }
}

if ($RunDirectory) {
    $resolvedOutput = (Resolve-Path -LiteralPath $RunDirectory).Path
    if (-not (Test-Path -LiteralPath $resolvedOutput -PathType Container)) {
        throw "RunDirectory must be a directory: '$resolvedOutput'."
    }
    $runDirectories = @(Get-Item -LiteralPath $resolvedOutput)
} else {
    $resolvedOutput = (Resolve-Path -LiteralPath $OutputDirectory).Path
    $runDirectories = @(Get-ChildItem -LiteralPath $resolvedOutput -Directory)
}
if (-not $RunDirectory -and $runDirectories.Count -gt 0 -and
    @($runDirectories | Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'plan-snapshot.json') }).Count -eq 0) {
    foreach ($directory in $runDirectories) {
        & $PSCommandPath -OutputDirectory $directory.FullName -Variant $Variant -MinimumPassRate $MinimumPassRate
    }
    return
}
if ($runDirectories.Count -ne 1) {
    throw "Expected exactly one Vally run under '$resolvedOutput'; found $($runDirectories.Count)."
}

$runDirectory = $runDirectories[0].FullName
$snapshotPath = Join-Path $runDirectory 'plan-snapshot.json'
if (-not (Test-Path -LiteralPath $snapshotPath -PathType Leaf)) {
    throw "Missing Vally plan snapshot at '$snapshotPath'."
}

$snapshot = Get-Content -LiteralPath $snapshotPath -Raw | ConvertFrom-Json -Depth 100
$hasScoreThreshold = $false
$variants = if ($Variant) { @($Variant) } else { @('baseline', 'skilled') }
foreach ($variant in $variants) {
    $plans = @($snapshot.evals | Where-Object variant -eq $variant)
    if ($plans.Count -ne 1) {
        throw "Expected exactly one '$variant' plan; found $($plans.Count)."
    }

    $plan = $plans[0]
    $threshold = $MinimumPassRate
    if ($plan.PSObject.Properties['threshold']) {
        if (($plan.threshold -isnot [int] -and $plan.threshold -isnot [long] -and
                $plan.threshold -isnot [double] -and $plan.threshold -isnot [decimal]) -or
            -not [double]::IsFinite([double]$plan.threshold) -or
            $plan.threshold -lt 0 -or $plan.threshold -gt 1) {
            throw "The '$variant' plan has an invalid threshold."
        }
        $threshold = [double]$plan.threshold
    }
    $names = @($plan.plannedStimulusNames)
    if ($names.Count -lt 1 -or $names.Count -ne [int]$plan.plannedStimulusCount -or
        @($names | Sort-Object -Unique).Count -ne $names.Count -or
        [int]$plan.runs -lt 1) {
        throw "The '$variant' plan has invalid stimulus identities or trial counts."
    }
    $resultsPath = Join-Path $runDirectory "$variant/results.jsonl"
    if (-not (Test-Path -LiteralPath $resultsPath -PathType Leaf)) {
        throw "Missing Vally results at '$resultsPath'."
    }

    $results = @(
        Get-Content -LiteralPath $resultsPath |
            Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
            ForEach-Object {
                $record = ConvertFrom-Json -InputObject $_ -Depth 100 -NoEnumerate
                if ($null -eq $record -or $record.GetType() -ne [System.Management.Automation.PSCustomObject]) {
                    throw "Each JSONL line must be an object in '$resultsPath'."
                }
                $record
            }
    )
    $expectedCount = [int]$plan.plannedStimulusCount * [int]$plan.runs
    if ($results.Count -ne $expectedCount) {
        throw "Expected $expectedCount '$variant' trial results; found $($results.Count)."
    }

    $incomplete = @(
        $results |
            Where-Object {
                -not $_.PSObject.Properties['status'] -or
                $_.status -ne 'success'
            }
    )
    if ($incomplete.Count -gt 0) {
        throw "The '$variant' variant has $($incomplete.Count) incomplete or failed trial(s)."
    }

    $hasScoreThreshold = $hasScoreThreshold -or $variant -ne 'baseline'
    $scores = [Collections.Generic.List[double]]::new()
    $scoresByStimulus = @{}
    $identities = [Collections.Generic.HashSet[string]]::new()
    foreach ($result in $results) {
        if ($result.type -ne 'trial-result' -or
            -not $result.PSObject.Properties['variant'] -or $result.variant -ne $variant -or
            -not $result.PSObject.Properties['stimulus'] -or
            $result.stimulus -notin $names) {
            throw "The '$variant' variant has an unplanned or missing stimulus."
        }
        $trialIndex = if ($result.PSObject.Properties['trialIndex']) {
            $result.trialIndex
        } elseif ([int]$plan.runs -eq 1) {
            0
        } else {
            $null
        }
        if ($null -eq $trialIndex -or
            ($trialIndex -isnot [long] -and $trialIndex -isnot [int]) -or
            $trialIndex -lt 0 -or $trialIndex -ge [int]$plan.runs -or
            -not $identities.Add("$($result.stimulus):$trialIndex")) {
            throw "The '$variant' variant has an invalid or duplicate trial identity."
        }
        $gradeResultProperty = $result.PSObject.Properties['gradeResult']
        $scoreProperty = if ($gradeResultProperty -and $null -ne $gradeResultProperty.Value) {
            $gradeResultProperty.Value.PSObject.Properties['score']
        }
        if (-not $scoreProperty -or $null -eq $scoreProperty.Value) {
            throw "The '$variant' variant has trial results without grader scores."
        }
        if ($scoreProperty.Value -is [string] -or $scoreProperty.Value -is [bool] -or
            -not [double]::IsFinite([double]$scoreProperty.Value) -or
            [double]$scoreProperty.Value -lt 0 -or [double]$scoreProperty.Value -gt 1) {
            throw "The '$variant' variant has an invalid grader score."
        }
        $score = [double]$scoreProperty.Value
        $scores.Add($score)
        if (-not $scoresByStimulus.ContainsKey($result.stimulus)) {
            $scoresByStimulus[$result.stimulus] = [Collections.Generic.List[double]]::new()
        }
        $scoresByStimulus[$result.stimulus].Add($score)
        Assert-NoGraderError $gradeResultProperty.Value $variant
    }

    $averageScore = ($scores | Measure-Object -Average).Average
    foreach ($name in $names) {
        if (-not $scoresByStimulus.ContainsKey($name) -or
            $scoresByStimulus[$name].Count -ne [int]$plan.runs) {
            throw "The '$variant' stimulus '$name' has incomplete trial coverage."
        }
        $caseScore = ($scoresByStimulus[$name] | Measure-Object -Average).Average
        Write-Host "$variant/$name score: $caseScore ($($plan.runs) complete trials)."
    }
    if ($variant -ne 'baseline' -and $averageScore -lt $threshold) {
        throw "The '$variant' score $averageScore is below threshold $threshold."
    }
}

Write-Host 'All planned trials completed and applicable result-set checks passed.'
if ($hasScoreThreshold) {
    Write-Host 'Configured score thresholds passed.'
} else {
    Write-Host 'No score thresholds were applied to the selected variants.'
}
