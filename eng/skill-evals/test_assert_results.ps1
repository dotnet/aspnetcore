#requires -Version 7.0

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3

$assertResults = Join-Path $PSScriptRoot 'assert_results.ps1'
$testRoot = Join-Path ([IO.Path]::GetTempPath()) (
    'aspnetcore-skill-eval-results-test-' + [guid]::NewGuid().ToString('N')
)
$output = Join-Path $testRoot 'output'
$run = Join-Path $output 'run'

function Write-Results {
    param(
        [ValidateSet('baseline', 'skilled')]
        [string]$Variant,

        [double]$Score,

        [string]$Status = 'success',

        [switch]$OmitScore,

        [object[]]$Details
    )

    $variantDirectory = Join-Path $run $Variant
    New-Item -ItemType Directory -Path $variantDirectory -Force | Out-Null
    $result = [ordered]@{
        type = 'trial-result'
        variant = $Variant
        stimulus = 'case-01'
        status = $Status
    }
    if (-not $OmitScore) {
        $result.gradeResult = @{ score = $Score }
        if ($PSBoundParameters.ContainsKey('Details')) {
            $result.gradeResult.details = $Details
        }
    }
    $result |
        ConvertTo-Json -Depth 10 -Compress |
        Set-Content (Join-Path $variantDirectory 'results.jsonl')
}

function Reset-Results {
    Remove-Item (Join-Path $run 'baseline') -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item (Join-Path $run 'skilled') -Recurse -Force -ErrorAction SilentlyContinue
}

function Assert-Throws {
    param(
        [scriptblock]$Action,
        [string]$ExpectedMessage,
        [string]$FailureMessage
    )

    $threw = $false
    try {
        & $Action
    } catch {
        $threw = $true
        if ($_.Exception.Message -notlike "*$ExpectedMessage*") {
            throw "Expected failure containing '$ExpectedMessage'; got '$($_.Exception.Message)'."
        }
    }
    if (-not $threw) {
        throw $FailureMessage
    }
}

New-Item -ItemType Directory -Path $run -Force | Out-Null
try {
    @{
        type = 'experiment-plan-snapshot'
        evals = @(
            @{
                variant = 'baseline'
                plannedStimulusCount = 1
                plannedStimulusNames = @('case-01')
                runs = 1
                threshold = 0.6
            },
            @{
                variant = 'skilled'
                plannedStimulusCount = 1
                plannedStimulusNames = @('case-01')
                runs = 1
                threshold = 0.6
            }
        )
    } | ConvertTo-Json -Depth 10 | Set-Content (Join-Path $run 'plan-snapshot.json')

    Write-Results -Variant baseline -Score 0.1
    Write-Results -Variant skilled -Score 0.8
    $genericMessages = (& $assertResults -OutputDirectory $output 6>&1 | Out-String)
    if ($genericMessages -notmatch '(?i)threshold') {
        throw 'A passing generic LLM suite no longer reports its aggregate threshold gate.'
    }

    $regressions = [Collections.Generic.List[string]]::new()
    $baselineMessages = (& $assertResults -RunDirectory $run -Variant baseline 6>&1 | Out-String)
    if ($baselineMessages -like '*Configured score thresholds passed*' -or
        $baselineMessages -notlike '*No score thresholds were applied*') {
        $regressions.Add('BaselineOnlyReportsNoThresholds')
        Write-Host 'BaselineOnlyReportsNoThresholds failed.'
    } else {
        Write-Host 'BaselineOnlyReportsNoThresholds passed.'
    }
    foreach ($location in @('Aggregate', 'Detail', 'NestedDetail')) {
        $grade = @{
            name = 'trajectory-grade'
            passed = $false
            score = 0.7
            details = @(
                @{ name = 'output-matches'; passed = $false; score = 0 },
                @{ name = 'prompt'; passed = $true; score = 1 }
            )
        }
        switch ($location) {
            'Aggregate' { $grade.status = 'error' }
            'Detail' { $grade.details[0].status = 'error' }
            'NestedDetail' { $grade.details[0].details = @(@{ status = 'error'; passed = $false; score = 0 }) }
        }
        foreach ($variant in @('baseline', 'skilled')) {
            Write-Results -Variant baseline -Score 0.1
            Write-Results -Variant skilled -Score 0.8
            $resultPath = Join-Path $run "$variant/results.jsonl"
            $result = Get-Content $resultPath -Raw | ConvertFrom-Json
            $result.gradeResult = $grade
            $result | ConvertTo-Json -Depth 10 -Compress | Set-Content $resultPath
            $caseName = "WeightedGraderError-$location-$variant"
            try {
                Assert-Throws {
                    & $assertResults -RunDirectory $run
                } "'$variant' variant has a grader error" 'A weighted grader error was accepted.'
                Write-Host "$caseName passed."
            } catch {
                $regressions.Add("$caseName`: $_")
                Write-Host "$caseName failed."
            }
        }
    }
    if ($regressions.Count -gt 0) {
        throw ($regressions -join "`n")
    }
    Write-Results -Variant baseline -Score 0.1
    Write-Results -Variant skilled -Score 0.8

    $literalRun = Join-Path $output 'run-[1]'
    Move-Item -LiteralPath $run -Destination $literalRun
    try {
        & $assertResults -RunDirectory $literalRun
        Write-Host 'LiteralRunDirectoryWithBrackets passed.'
    } finally {
        Move-Item -LiteralPath $literalRun -Destination $run
    }

    $snapshotPath = Join-Path $run 'plan-snapshot.json'
    $fullSnapshot = Get-Content -LiteralPath $snapshotPath -Raw
    try {
        $snapshot = $fullSnapshot | ConvertFrom-Json
        $snapshot.evals = @($snapshot.evals | Where-Object variant -eq 'skilled')
        $snapshot | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $snapshotPath
        Assert-Throws {
            & $assertResults -RunDirectory $run
        } "Expected exactly one 'baseline' plan; found 0" 'A single variant was accepted without explicit selection.'
        Write-Host 'SingleVariantRequiresSelection passed.'
        & $assertResults -RunDirectory $run -Variant skilled
        & $assertResults -OutputDirectory $output -Variant skilled
        Write-Host 'SelectedSkilledVariant passed.'
        Assert-Throws {
            & $assertResults -RunDirectory $run -Variant baseline
        } "Expected exactly one 'baseline' plan; found 0" 'A mismatched selected variant was accepted.'
        Write-Host 'SelectedVariantMustMatchPlan passed.'
    } finally {
        Set-Content -LiteralPath $snapshotPath $fullSnapshot
    }

    Reset-Results
    Write-Results -Variant skilled -Score 0.8
    Assert-Throws {
        & $assertResults -OutputDirectory $output
    } 'Missing Vally results' 'Missing baseline results were accepted.'

    Reset-Results
    Write-Results -Variant baseline -Score 0.1 -Status error
    Write-Results -Variant skilled -Score 0.8
    Assert-Throws {
        & $assertResults -OutputDirectory $output
    } "'baseline' variant has 1 incomplete" 'An incomplete baseline result was accepted.'

    Reset-Results
    Write-Results -Variant baseline -Score 0.1 -OmitScore
    Write-Results -Variant skilled -Score 0.8
    Assert-Throws {
        & $assertResults -OutputDirectory $output
    } "'baseline' variant has trial results without grader scores" (
        'A baseline result without a grader score was accepted.'
    )

    Reset-Results
    Write-Results -Variant baseline -Score 0.1
    Write-Results -Variant skilled -Score 0.5
    Assert-Throws {
        & $assertResults -OutputDirectory $output
    } "'skilled' score 0.5 is below" 'A below-threshold skilled result was accepted.'

    @{
        type = 'experiment-plan-snapshot'
        evals = @(
            @{
                evalName = 'port-components-platform-api'
                variant = 'baseline'
                plannedStimulusCount = 2
                plannedStimulusNames = @('case-01', 'case-02')
                runs = 1
                threshold = 0.6
            },
            @{
                evalName = 'port-components-platform-api'
                variant = 'skilled'
                plannedStimulusCount = 2
                plannedStimulusNames = @('case-01', 'case-02')
                runs = 1
                threshold = 0.6
            }
        )
    } | ConvertTo-Json -Depth 10 | Set-Content (Join-Path $run 'plan-snapshot.json')

    Reset-Results
    foreach ($variant in 'baseline', 'skilled') {
        $variantDirectory = Join-Path $run $variant
        New-Item -ItemType Directory -Path $variantDirectory -Force | Out-Null
        @(
            @{
                type = 'trial-result'
                variant = $variant
                stimulus = 'case-01'
                status = 'success'
                gradeResult = @{ score = $(if ($variant -eq 'skilled') { 0.4 } else { 0.1 }) }
            },
            @{
                type = 'trial-result'
                variant = $variant
                stimulus = 'case-02'
                status = 'success'
                gradeResult = @{ score = $(if ($variant -eq 'skilled') { 1.0 } else { 0.1 }) }
            }
        ) | ForEach-Object { $_ | ConvertTo-Json -Depth 10 -Compress } |
            Set-Content (Join-Path $variantDirectory 'results.jsonl')
    }
    & $assertResults -OutputDirectory $output

    @(
        @{
            type = 'trial-result'
            variant = 'skilled'
            stimulus = 'case-01'
            status = 'success'
            gradeResult = @{ score = 0.2 }
        },
        @{
            type = 'trial-result'
            variant = 'skilled'
            stimulus = 'case-02'
            status = 'success'
            gradeResult = @{ score = 0.8 }
        }
    ) | ForEach-Object { $_ | ConvertTo-Json -Depth 10 -Compress } |
        Set-Content (Join-Path $run 'skilled/results.jsonl')
    Assert-Throws {
        & $assertResults -OutputDirectory $output
    } "'skilled' score 0.5 is below threshold 0.6" (
        'A multi-stimulus generic suite below its aggregate threshold was accepted.'
    )

    $snapshotPath = Join-Path $run 'plan-snapshot.json'
    $snapshot = Get-Content $snapshotPath -Raw | ConvertFrom-Json -AsHashtable
    foreach ($plan in $snapshot.evals) {
        $plan.Remove('threshold')
        $resultsPath = Join-Path $run "$($plan.variant)/results.jsonl"
        @(Get-Content $resultsPath) | ForEach-Object {
            $trial = $_ | ConvertFrom-Json
            $trial.gradeResult.score = [int]($trial.gradeResult.score -ge 0.5)
            $trial | ConvertTo-Json -Depth 10 -Compress
        } | Set-Content $resultsPath
    }
    $snapshot | ConvertTo-Json -Depth 10 | Set-Content $snapshotPath
    & $assertResults -OutputDirectory $output -MinimumPassRate 0.5
    Assert-Throws {
        & $assertResults -OutputDirectory $output -MinimumPassRate 0.6
    } "'skilled' score 0.5 is below threshold 0.6" (
        'A Vally 0.22 plan without a threshold did not enforce the configured pass rate.'
    )

    @{
        type = 'experiment-plan-snapshot'
        evals = @(
            @{
                variant = 'baseline'
                plannedStimulusCount = 1
                plannedStimulusNames = @('case-01')
                runs = 1
                threshold = 0.6
            },
            @{
                variant = 'skilled'
                plannedStimulusCount = 1
                plannedStimulusNames = @('case-01')
                runs = 1
                threshold = 0.6
            }
        )
    } | ConvertTo-Json -Depth 10 | Set-Content (Join-Path $run 'plan-snapshot.json')

    Reset-Results
    Write-Results -Variant baseline -Score 0.1
    Write-Results -Variant skilled -Score 0.8 -Status error
    Assert-Throws {
        & $assertResults -OutputDirectory $output
    } "'skilled' variant has 1 incomplete" 'An incomplete skilled result was accepted.'

    Reset-Results
    Write-Results -Variant baseline -Score 0.1
    Assert-Throws {
        & $assertResults -OutputDirectory $output
    } 'Missing Vally results' 'Missing skilled results were accepted.'

    Reset-Results
    Write-Results -Variant baseline -Score 0.1
    Write-Results -Variant skilled -Score 0.8
    $skilledResults = Join-Path $run 'skilled/results.jsonl'
    $validTrial = Get-Content $skilledResults -Raw
    foreach ($nonObject in @('null', '[]', '"not a trial"')) {
        Set-Content $skilledResults $nonObject
        Assert-Throws {
            & $assertResults -OutputDirectory $output
        } 'Each JSONL line must be an object' "Non-object trial '$nonObject' was accepted."
    }
    Set-Content $skilledResults $validTrial -NoNewline

    $combinedOutput = Join-Path $testRoot 'combined'
    New-Item -ItemType Directory -Path $combinedOutput | Out-Null
    Copy-Item $output (Join-Path $combinedOutput 'first-skill') -Recurse
    Copy-Item $output (Join-Path $combinedOutput 'second-skill') -Recurse
    & $assertResults -OutputDirectory $combinedOutput

    Write-Host 'Skill-eval result assertion self-test passed.'
} finally {
    Remove-Item -Recurse -Force $testRoot
}
