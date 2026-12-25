#requires -Version 7.0

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3

$runner = Join-Path $PSScriptRoot 'run.ps1'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$testRoot = Join-Path ([IO.Path]::GetTempPath()) (
    'aspnetcore-skill-eval-runner-test-' + [guid]::NewGuid().ToString('N')
)
$fakeVally = Join-Path $testRoot 'fake-vally.ps1'
$record = Join-Path $testRoot 'invocation.txt'
$specialized = Join-Path $testRoot 'specialized.vally.yaml'
$customExperiment = Join-Path $testRoot 'custom.experiment.yaml'
$output = Join-Path $testRoot 'results'
$relativeOutput = 'artifacts/skill-eval-runner-selftest'
$previousVally = [Environment]::GetEnvironmentVariable('SKILL_EVAL_VALLY')
$hadPreviousVally = Test-Path Env:SKILL_EVAL_VALLY

function Assert-True {
    param([bool]$Condition, [string]$Message)

    if (-not $Condition) {
        throw $Message
    }
}

function Read-Invocation {
    $invocations = @(Read-Invocations)
    return @($invocations[-1].Arguments)
}

function Read-Invocations {
    $invocations = @(
        Get-Content $record |
            ForEach-Object { $_ | ConvertFrom-Json }
    )
    Assert-True ($invocations.Count -gt 0) 'Fake Vally did not capture an invocation.'
    foreach ($invocation in $invocations) {
        if ($invocation.Arguments[0] -notin @('experiment', 'eval')) {
            continue
        }
        Assert-True ($invocation.WorkingDirectory -ne $repoRoot) (
            'Run used the repository as its working directory.'
        )
        Assert-True (-not (Test-Path $invocation.WorkingDirectory)) (
            'The isolated working directory was not removed.'
        )
    }
    return $invocations
}

function Get-ExpectedSuiteCount {
    param([string]$Root)

    return @(Get-ChildItem (Join-Path $Root 'eng/skill-evals') -Directory |
        Where-Object {
            $null -eq $_.LinkType -and
                ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -eq 0 -and
                (Test-Path (Join-Path $_.FullName 'eval.vally.yaml'))
        }).Count
}

New-Item -ItemType Directory -Path $testRoot | Out-Null
try {
    @'
if ($args -contains '--version') {
    Write-Output 'fake-vally 1.0'
    return
}
if ($env:SKILL_EVAL_FAKE_FAILURE) {
    throw 'fake Vally failure'
}
[ordered]@{
    WorkingDirectory = (Get-Location).Path
    Arguments = [string[]]$args
    CopilotCliPath = $env:COPILOT_CLI_PATH
    CopilotSdkConnection = $env:COPILOT_SDK_DEFAULT_CONNECTION
} |
    ConvertTo-Json -Compress |
    Add-Content $env:SKILL_EVAL_RUNNER_RECORD
if ($env:SKILL_EVAL_FAKE_EXIT_MODE -eq 'before-output') {
    [Console]::Error.WriteLine('Vally could not start the requested run.')
    exit 1
}
if ($args[0] -eq 'eval' -and $args -contains '--dry-run') {
    [Console]::Error.WriteLine("error: unknown option '--dry-run'")
    exit 1
}
if ($args[0] -eq 'experiment' -and $args -notcontains '--dry-run') {
    $output = $args[([array]::IndexOf($args, '--output-dir') + 1)]
    $run = Join-Path $output ('experiment-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $run -Force | Out-Null
    $variants = @('baseline', 'skilled')
    for ($index = 0; $index -lt $args.Count; $index++) {
        if ($args[$index] -eq '--variant') {
            $variants = @($args[++$index])
        } elseif ($args[$index] -like '--variant=*') {
            $variants = @($args[$index].Substring('--variant='.Length))
        }
    }
    $skilledScores = if ($env:SKILL_EVAL_FAKE_SKILLED_SCORES) { $env:SKILL_EVAL_FAKE_SKILLED_SCORES } else { '1' }
    @{
        evals = @($variants | ForEach-Object {
            $plan = @{ variant = $_; plannedStimulusNames = @('s'); plannedStimulusCount = 1; runs = $skilledScores.Length }
            if ($env:SKILL_EVAL_FAKE_EXPERIMENT_INVALID) {
                $plan.threshold = 'invalid'
            }
            $plan
        })
    } | ConvertTo-Json -Depth 10 | Set-Content (Join-Path $run 'plan-snapshot.json')
    foreach ($variant in $variants) {
        New-Item -ItemType Directory -Path (Join-Path $run $variant) | Out-Null
        @(for ($trialIndex = 0; $trialIndex -lt $skilledScores.Length; $trialIndex++) {
            $score = if ($variant -eq 'baseline') { 0 } else { [int]::Parse($skilledScores[$trialIndex]) }
            @{ type = 'trial-result'; variant = $variant; stimulus = 's'; trialIndex = $trialIndex; status = 'success'; gradeResult = @{ score = $score } } |
                ConvertTo-Json -Depth 10 -Compress
        }) |
            Set-Content (Join-Path $run "$variant/results.jsonl")
    }
}
if ($env:SKILL_EVAL_FAKE_EXIT_CODE) {
    exit [int]$env:SKILL_EVAL_FAKE_EXIT_CODE
}
'@ | Set-Content $fakeVally
    Set-Content $specialized "name: specialized`n"
    Set-Content $customExperiment "name: custom`n"
    $env:SKILL_EVAL_RUNNER_RECORD = $record
    $env:SKILL_EVAL_VALLY = $fakeVally

    Push-Location $testRoot
    try {
        & $runner
    } finally {
        Pop-Location
    }
    $validateInvocations = @(
        Read-Invocations |
            Where-Object { $_.Arguments[0] -eq 'experiment' }
    )
    Assert-True ($validateInvocations.Count -eq 2) (
        'Default validation did not resolve generic experiments.'
    )
    foreach ($invocation in $validateInvocations) {
        Assert-True ($invocation.Arguments[1] -eq 'run') (
            'Default validation did not use Vally experiment run.'
        )
        Assert-True ($invocation.Arguments -contains '--dry-run') (
            'Default validation could invoke models.'
        )
        Assert-True ($invocation.Arguments -contains '--compare') (
            'Default validation did not resolve comparison mode.'
        )
    }
    Assert-True ($validateInvocations.Arguments -contains (
        Join-Path $repoRoot 'eng/skill-evals/skills-vs-baseline.experiment.yaml'
    )) 'Default validation did not resolve the standard experiment.'
    Assert-True ($validateInvocations.Arguments -contains (
        Join-Path $repoRoot 'eng/skill-evals/skills-smoke.experiment.yaml'
    )) 'Default validation did not resolve the smoke experiment.'

    Remove-Item $record
    & $runner Validate `
        -Experiment $customExperiment `
        -Vally $fakeVally `
        -VallyPrefix @()
    $customValidateInvocations = @(
        Read-Invocations |
            Where-Object { $_.Arguments[0] -eq 'experiment' }
    )
    Assert-True ($customValidateInvocations.Count -eq 1) (
        'Custom validation unexpectedly changed the selected experiment.'
    )
    Assert-True ($customValidateInvocations[0].Arguments -contains $customExperiment) (
        'Custom validation did not use the selected experiment.'
    )
    Assert-True ($customValidateInvocations[0].Arguments -contains '--dry-run') (
        'Custom validation could invoke models.'
    )

    foreach ($syntax in @('Separate', 'Equals')) {
        $variantArguments = if ($syntax -eq 'Separate') { @('--variant', 'skilled') } else { @('--variant=skilled') }
        & $runner Run -Suite review-public-api -Vally $fakeVally -VallyPrefix @() `
            -OutputDirectory (Join-Path $testRoot "selected-variant-$syntax") -Arguments $variantArguments
        $invocation = Read-Invocation
        foreach ($argument in $variantArguments) {
            Assert-True ($invocation -contains $argument) 'Selected variant was not forwarded to Vally.'
        }
        Write-Host "SelectedVariant${syntax}Syntax passed."
    }

    $failureDiagnostics = [Collections.Generic.List[string]]::new()
    foreach ($suite in @('review-public-api')) {
        $env:SKILL_EVAL_FAKE_EXIT_MODE = 'before-output'
        $message = ''
        try {
            & $runner Run -Suite $suite -Vally $fakeVally -VallyPrefix @() `
                -OutputDirectory (Join-Path $testRoot "before-output-$suite")
        } catch {
            $message = $_.Exception.Message
        } finally {
            Remove-Item Env:SKILL_EVAL_FAKE_EXIT_MODE
        }
        $caseName = "PreExecutionFailure-$suite"
        $passed = $message -like '*Vally exited with code 1*' -and
            $message -like "*$suite*" -and $message -notlike '*found 0*'
        if (-not $passed) {
            $failureDiagnostics.Add("$caseName failed: $message")
        }
        Write-Host "$caseName $(if ($passed) { 'passed' } else { 'failed' })."
    }
    $env:SKILL_EVAL_FAKE_EXIT_CODE = '1'
    try {
        $command = "& '$runner' Run -Suite review-public-api -Vally '$fakeVally' -VallyPrefix @() " +
            "-OutputDirectory '$(Join-Path $testRoot 'baseline-require-pass')' " +
            "-Arguments @('--variant', 'baseline', '--require-pass'); exit `$LASTEXITCODE"
        $messages = (& pwsh -NoProfile -Command $command 2>&1 | Out-String)
        if ($LASTEXITCODE -ne 1 -or $messages -like '*Configured score thresholds passed*') {
            $failureDiagnostics.Add("BaselineRequirePass failed: $messages")
            Write-Host 'BaselineRequirePass failed.'
        } else {
            Write-Host 'BaselineRequirePass passed.'
        }
    } finally {
        Remove-Item Env:SKILL_EVAL_FAKE_EXIT_CODE
    }
    Assert-True ($failureDiagnostics.Count -eq 0) ($failureDiagnostics -join "`n")

    foreach ($case in @(
        @{ Suite = 'review-public-api'; Pass = '11100'; Fail = '11000'; Minimum = 0.6 },
        @{ Suite = 'validate-blazor-feature'; Pass = '11100'; Fail = '11000'; Minimum = 0.6 },
        @{ Suite = 'port-components-platform-api'; Pass = '11110'; Fail = '11100'; Minimum = 0.8 },
        @{ Suite = 'pr-attention-queue'; Pass = '11110'; Fail = '11100'; Minimum = 0.8 },
        @{ Suite = 'code-review'; Pass = '11111'; Fail = '11110'; Minimum = 1.0 }
    )) {
        foreach ($outcome in 'Pass', 'Fail') {
            $env:SKILL_EVAL_FAKE_SKILLED_SCORES = $case[$outcome]
            $message = ''
            try {
                & $runner Run -Suite $case.Suite -Vally $fakeVally -VallyPrefix @() `
                    -OutputDirectory (Join-Path $testRoot "pass-rate-$($case.Suite)-$outcome")
            } catch {
                $message = $_.Exception.Message
            } finally {
                Remove-Item Env:SKILL_EVAL_FAKE_SKILLED_SCORES
            }
            $caseName = "PassRate-$($case.Suite)-$outcome"
            if ($outcome -eq 'Pass') {
                Assert-True ($message -eq '' -and $LASTEXITCODE -eq 0) "$caseName unexpectedly failed: $message"
            } else {
                Assert-True ($message -like "*'skilled' score * is below threshold $($case.Minimum).") (
                    "$caseName did not reject the result with the expected threshold: $message"
                )
            }
            Write-Host "$caseName passed."
        }
    }

    $allOptionsRoot = Join-Path $testRoot 'all-options-root'
    $allOptionsEvalRoot = Join-Path $allOptionsRoot 'eng/skill-evals'
    foreach ($suite in @('port-components-platform-api', 'review-public-api')) {
        New-Item -ItemType Directory -Path (Join-Path $allOptionsEvalRoot $suite) -Force | Out-Null
    }
    Set-Content (Join-Path $allOptionsEvalRoot 'port-components-platform-api/eval.vally.yaml') 'name: port-components-platform-api'
    Set-Content (Join-Path $allOptionsEvalRoot 'review-public-api/eval.vally.yaml') 'name: review-public-api'
    $allOptionsFailures = [Collections.Generic.List[string]]::new()
    foreach ($option in @(
        @{ Name = 'variant'; Value = 'skilled' },
        @{ Name = 'eval-filter'; Value = 'other/eval.vally.yaml' },
        @{ Name = 'shard'; Value = '1/2' },
        @{ Name = 'shard-strategy'; Value = 'by-stimulus' },
        @{ Name = 'compare'; Value = $null },
        @{ Name = 'dry-run'; Value = $null }
    )) {
        foreach ($syntax in @('Separate', 'Equals')) {
            $optionArguments = if ($syntax -eq 'Equals') {
                @("--$($option.Name)=$(if ($null -eq $option.Value) { 'true' } else { $option.Value })")
            } elseif ($null -eq $option.Value) {
                @("--$($option.Name)")
            } else {
                @("--$($option.Name)", $option.Value)
            }
            Remove-Item $record -ErrorAction SilentlyContinue
            $message = ''
            try {
                & $runner Run -Root $allOptionsRoot -Vally $fakeVally -VallyPrefix @() `
                    -OutputDirectory (Join-Path $testRoot "all-options-$($option.Name)-$syntax") `
                    -Arguments $optionArguments
            } catch {
                $message = $_.Exception.Message
            }
            $caseName = "AllSuiteRejects$($option.Name)${syntax}Syntax"
            if ($message -notlike "*--$($option.Name)*" -or
                $message -notlike '*-Suite*' -or $message -notlike '*-Experiment*' -or
                (Test-Path $record)) {
                $allOptionsFailures.Add("$caseName did not reject the option before invoking Vally. Error: $message")
                Write-Host "$caseName failed."
            } else {
                Write-Host "$caseName passed."
            }
        }
    }
    Assert-True ($allOptionsFailures.Count -eq 0) ($allOptionsFailures -join "`n")

    Remove-Item $record -ErrorAction SilentlyContinue
    & $runner Run -Root $allOptionsRoot -Vally $fakeVally -VallyPrefix @() `
        -OutputDirectory (Join-Path $testRoot 'all-options-allowed') `
        -Arguments @('--judge-model', 'test-model')
    $allOptionsInvocations = @(Read-Invocations)
    Assert-True ($allOptionsInvocations.Count -eq 2 -and
        @($allOptionsInvocations | Where-Object { $_.Arguments[0] -ne 'experiment' }).Count -eq 0) (
        'An allowed all-suite option did not reach both skill experiments.'
    )
    foreach ($invocation in $allOptionsInvocations) {
        Assert-True ($invocation.Arguments -contains '--judge-model' -and
            $invocation.Arguments -contains 'test-model') 'The allowed all-suite option was not forwarded.'
    }
    Write-Host 'AllSuiteAllowsJudgeModel passed.'

    $linkedTarget = Join-Path $testRoot 'linked-target'
    $linkedSuitePath = Join-Path $allOptionsEvalRoot 'linked-suite'
    $linkType = if ($IsWindows) { 'Junction' } else { 'SymbolicLink' }
    New-Item -ItemType Directory -Path "$linkedTarget/nested" -Force | Out-Null
    Set-Content "$linkedTarget/eval.vally.yaml" 'name: linked-suite'
    Set-Content "$linkedTarget/nested/specialized.vally.yaml" 'name: specialized'
    New-Item -ItemType $linkType -Path $linkedSuitePath -Target $linkedTarget | Out-Null
    $linkedSuiteFailures = [Collections.Generic.List[string]]::new()
    try {
        foreach ($actionName in @('Lint', 'Run')) {
            foreach ($case in @(
                @{ Name = 'RejectsLinkedSuiteByName'; Selection = @{ Suite = 'linked-suite' } },
                @{ Name = 'RejectsLinkedSuiteByEval'; Selection = @{ Eval = 'eng/skill-evals/linked-suite/eval.vally.yaml' } },
                @{ Name = 'RejectsNestedEvalUnderLinkedSuite'; Selection = @{ Eval = 'eng/skill-evals/linked-suite/nested/specialized.vally.yaml' } }
            )) {
                $caseName = "$actionName$($case.Name)"
                $selection = $case.Selection
                Remove-Item $record -ErrorAction SilentlyContinue
                $message = ''
                try {
                    & $runner $actionName -Root $allOptionsRoot @selection -Vally $fakeVally -VallyPrefix @() `
                        -OutputDirectory (Join-Path $testRoot $caseName)
                } catch {
                    $message = $_.Exception.Message
                }
                if ($message -notlike "*Suite directory '$linkedSuitePath' is a symlink or reparse point*" -or
                    (Test-Path $record)) {
                    $linkedSuiteFailures.Add("$caseName did not reject the selection before invoking Vally. Error: $message")
                } else {
                    Write-Host "$caseName passed."
                }
            }
        }

        Remove-Item $record -ErrorAction SilentlyContinue
        & $runner Run -Root $allOptionsRoot -Vally $fakeVally -VallyPrefix @() `
            -OutputDirectory (Join-Path $testRoot 'all-suite-links')
        $suiteFilters = @(Read-Invocations | ForEach-Object {
            $_.Arguments[([array]::IndexOf($_.Arguments, '--eval-filter') + 1)]
        })
        if ($suiteFilters.Count -ne 2 -or
            $suiteFilters -notcontains 'port-components-platform-api/eval.vally.yaml' -or
            $suiteFilters -notcontains 'review-public-api/eval.vally.yaml') {
            $linkedSuiteFailures.Add("AllSuiteRunSkipsLinkedSuite expected only real suites; got: $($suiteFilters -join ', ')")
        } else {
            Write-Host 'AllSuiteRunSkipsLinkedSuite passed.'
        }
        $expectedSuiteCount = Get-ExpectedSuiteCount $allOptionsRoot
        if ($expectedSuiteCount -ne 2) {
            $linkedSuiteFailures.Add("AllSuiteCountSkipsLinkedSuite expected 2 real suites; got: $expectedSuiteCount")
        } else {
            Write-Host 'AllSuiteCountSkipsLinkedSuite passed.'
        }
    } finally {
        Remove-Item -LiteralPath $linkedSuitePath -Force
    }
    Assert-True ($linkedSuiteFailures.Count -eq 0) ($linkedSuiteFailures -join "`n")

    $experimentCheckFailures = [Collections.Generic.List[string]]::new()
    foreach ($case in @(
        @{ Name = 'UnselectedExperiment'; Selection = ''; Arguments = '@()' },
        @{ Name = 'SeparateEvalFilter'; Selection = '-Suite review-public-api'; Arguments = "@('--eval-filter', 'other/eval.vally.yaml')" },
        @{ Name = 'EqualsEvalFilter'; Selection = '-Suite review-public-api'; Arguments = "@('--eval-filter=other/eval.vally.yaml')" },
        @{ Name = 'SeparateShard'; Selection = '-Suite review-public-api'; Arguments = "@('--shard', '1/2', '--run-id', 'test')" },
        @{ Name = 'EqualsShard'; Selection = '-Suite review-public-api'; Arguments = "@('--shard=1/2', '--run-id=test')" },
        @{ Name = 'DryRunExperiment'; Selection = '-Suite review-public-api'; Arguments = "@('--dry-run')" },
        @{ Name = 'SelectedExperimentChecked'; Selection = '-Suite review-public-api'; Arguments = '@()'; Checked = $true },
        @{ Name = 'SelectedEvalChecked'; Selection = "-Eval 'eng/skill-evals/review-public-api/eval.vally.yaml'"; Arguments = '@()'; Checked = $true }
    )) {
        foreach ($exitCode in @(0, 1)) {
            $env:SKILL_EVAL_FAKE_EXPERIMENT_INVALID = 'true'
            $env:SKILL_EVAL_FAKE_EXIT_CODE = "$exitCode"
            try {
                $caseOutput = Join-Path $testRoot "$($case.Name)-$exitCode"
                $command = "& '$runner' Run -Experiment '$customExperiment' $($case.Selection) " +
                    "-Vally '$fakeVally' -VallyPrefix @() -OutputDirectory '$caseOutput' " +
                    "-Arguments $($case.Arguments); exit `$LASTEXITCODE"
                $messages = (& pwsh -NoProfile -Command $command 2>&1 | Out-String)
                $actualExitCode = $LASTEXITCODE
            } finally {
                Remove-Item Env:SKILL_EVAL_FAKE_EXPERIMENT_INVALID
                Remove-Item Env:SKILL_EVAL_FAKE_EXIT_CODE
            }
            $checked = $case.ContainsKey('Checked')
            $expectedExitCode = if ($checked) { 1 } else { $exitCode }
            $hasCheckFailure = $messages -like "*plan has an invalid threshold*"
            $hasWarning = $messages -like '*result-set checks were not applied*'
            $expectsWarning = -not $checked -and $case.Name -ne 'DryRunExperiment'
            if ($actualExitCode -ne $expectedExitCode -or $hasCheckFailure -ne $checked -or
                $hasWarning -ne $expectsWarning) {
                $experimentCheckFailures.Add(
                    "$($case.Name)Exit$exitCode expected exit $expectedExitCode, checked=$checked, warning=$expectsWarning; " +
                    "got exit $actualExitCode, checked=$hasCheckFailure, warning=$hasWarning. $messages"
                )
                Write-Host "$($case.Name)Exit$exitCode failed."
            } else {
                Write-Host "$($case.Name)Exit$exitCode passed."
            }
        }
    }
    Assert-True ($experimentCheckFailures.Count -eq 0) ($experimentCheckFailures -join "`n")

    $validationRoot = Join-Path $testRoot 'validation-root'
    $validationEvalRoot = Join-Path $validationRoot 'eng/skill-evals'
    New-Item -ItemType Directory -Force -Path `
        (Join-Path $validationEvalRoot 'review-public-api'), `
        (Join-Path $validationRoot '.github/skills/review-public-api') | Out-Null
    Set-Content (Join-Path $validationEvalRoot 'review-public-api/eval.vally.yaml') 'name: review-public-api'
    Set-Content (Join-Path $validationRoot '.github/skills/review-public-api/SKILL.md') 'skill'
    Set-Content (Join-Path $validationEvalRoot 'skills-vs-baseline.experiment.yaml') 'standard'
    Set-Content (Join-Path $validationEvalRoot 'skills-smoke.experiment.yaml') 'smoke'
    & git init -q $validationRoot
    & git -C $validationRoot add eng/skill-evals/review-public-api/eval.vally.yaml
    if ($LASTEXITCODE -ne 0) {
        throw 'Could not set up the validation fixture.'
    }
    Remove-Item $record
    & $runner Validate -Root $validationRoot -Suite review-public-api -Vally $fakeVally -VallyPrefix @()
    $genericValidation = @(Read-Invocations | Where-Object { $_.Arguments[0] -eq 'experiment' })
    Assert-True ($genericValidation.Count -eq 2) (
        'Selected suite validation did not resolve both skill experiments.'
    )

    & $runner Run `
        -Eval eng/skill-evals/review-public-api/eval.vally.yaml `
        -Vally $fakeVally `
        -VallyPrefix @() `
        -OutputDirectory $relativeOutput `
        '--workers' '2'
    $standardInvocation = Read-Invocation
    Assert-True ($standardInvocation[0] -eq 'experiment') 'Standard run did not use Vally experiment.'
    Assert-True ($standardInvocation[1] -eq 'run') 'Standard run did not use Vally experiment run.'
    Assert-True ($standardInvocation -contains '--compare') 'Standard run omitted A/B comparison.'
    Assert-True ($standardInvocation -contains '--eval-filter') 'Standard run omitted --eval-filter.'
    Assert-True ($standardInvocation -contains 'review-public-api/eval.vally.yaml') (
        'Standard run did not resolve the repository-relative eval path.'
    )
    Assert-True ($standardInvocation -contains '--workers') 'Run did not forward additional arguments.'
    Assert-True ($standardInvocation -contains '2') 'Run did not forward the workers value.'
    Assert-True ($standardInvocation -contains (Join-Path $repoRoot $relativeOutput)) (
        'Run did not resolve the repository-relative output path.'
    )

    & $runner Run `
        -Eval eng/skill-evals/review-public-api/eval.vally.yaml `
        -Experiment eng/skill-evals/skills-smoke.experiment.yaml `
        -Vally $fakeVally `
        -VallyPrefix @() `
        -OutputDirectory $output
    $smokeInvocation = Read-Invocation
    Assert-True ($smokeInvocation -contains (
        Join-Path $repoRoot 'eng/skill-evals/skills-smoke.experiment.yaml'
    )) 'Smoke run did not use the selected experiment.'

    & $runner Run `
        -Eval $specialized `
        -Vally $fakeVally `
        -VallyPrefix @() `
        -OutputDirectory $output
    $specializedInvocation = Read-Invocation
    Assert-True ($specializedInvocation[0] -eq 'eval') 'Specialized run did not use Vally eval.'
    Assert-True ($specializedInvocation -contains '--eval-spec') 'Specialized run omitted --eval-spec.'

    Remove-Item $record
    & $runner Run -Vally $fakeVally -VallyPrefix @() -OutputDirectory (Join-Path $testRoot 'all-results')
    $allRuns = @(Read-Invocations | Where-Object { $_.Arguments[0] -in @('experiment', 'eval') })
    $suiteCount = Get-ExpectedSuiteCount $repoRoot
    Assert-True ($allRuns.Count -eq $suiteCount) 'Default run omitted a standard suite.'

    foreach ($invalidSuite in @('../outside', '..', 'missing-suite')) {
        $rejected = $false
        try {
            & $runner Lint -Suite $invalidSuite -Vally $fakeVally -VallyPrefix @()
        } catch {
            $rejected = $_.Exception.Message -match 'Invalid suite name|Missing suite specification'
        }
        Assert-True $rejected "Invalid or missing suite '$invalidSuite' was not rejected."
    }
    $ambiguousSelectionRejected = $false
    try {
        & $runner Lint -Suite review-public-api -Eval $specialized -Vally $fakeVally -VallyPrefix @()
    } catch {
        $ambiguousSelectionRejected = $_.Exception.Message -like '*Specify either -Suite or -Eval*'
    }
    Assert-True $ambiguousSelectionRejected 'Conflicting suite and eval selectors were not rejected.'

    $env:SKILL_EVAL_FAKE_FAILURE = 'true'
    $failurePropagated = $false
    try {
        & $runner Run -Vally $fakeVally -VallyPrefix @() -OutputDirectory $output
    } catch {
        $failurePropagated = $_.Exception.Message -like '*fake Vally failure*'
    }
    Assert-True $failurePropagated 'Vally invocation failure was not propagated.'
    Remove-Item Env:SKILL_EVAL_FAKE_FAILURE -ErrorAction SilentlyContinue

    $pinnedRoot = Join-Path $testRoot 'pinned-toolchain'
    $pinnedEvalRoot = Join-Path $pinnedRoot 'eng/skill-evals'
    $pinnedRunner = Join-Path $pinnedEvalRoot 'run.ps1'
    $pinnedBin = Join-Path $pinnedEvalRoot 'evaluation-tools/node_modules/.bin'
    $pinnedSdkManifest = Join-Path $pinnedEvalRoot 'evaluation-tools/node_modules/@github/copilot-sdk/package.json'
    New-Item -ItemType Directory -Force -Path `
        $pinnedBin, `
        (Split-Path $pinnedSdkManifest -Parent), `
        (Join-Path $pinnedEvalRoot 'suite-a') | Out-Null
    Copy-Item $runner $pinnedRunner
    Copy-Item (Join-Path $PSScriptRoot 'assert_results.ps1') (Join-Path $pinnedEvalRoot 'assert_results.ps1')
    Set-Content (Join-Path $pinnedEvalRoot 'skills-vs-baseline.experiment.yaml') 'standard'
    Set-Content (Join-Path $pinnedEvalRoot 'skills-smoke.experiment.yaml') 'smoke'
    $pinnedSuiteSpec = Join-Path $pinnedEvalRoot 'suite-a/eval.vally.yaml'
    Set-Content $pinnedSuiteSpec 'name: suite-a'
    Set-Content $pinnedSdkManifest '{"name":"@github/copilot-sdk"}'

    $externalSuite = Join-Path $testRoot 'external-suite'
    $linkedSuite = Join-Path $pinnedEvalRoot 'suite-a/linked-suite'
    $linkType = if ($IsWindows) { 'Junction' } else { 'SymbolicLink' }
    New-Item -ItemType Directory -Path $externalSuite | Out-Null
    Set-Content (Join-Path $externalSuite 'external.vally.yaml') 'name: external'
    New-Item -ItemType $linkType -Path $linkedSuite -Target $externalSuite | Out-Null
    try {
        Remove-Item $record -ErrorAction SilentlyContinue
        & $pinnedRunner Lint -Root $pinnedRoot -Vally $fakeVally -VallyPrefix @()
        $lintInvocations = @(Read-Invocations)
        Assert-True ($lintInvocations.Count -eq 1 -and $lintInvocations[0].Arguments -contains $pinnedSuiteSpec) (
            "Lint should discover only the real suite spec, not the target of a $linkType."
        )
    } finally {
        Remove-Item -LiteralPath $linkedSuite -Force
    }

    if ($IsWindows) {
        Set-Content (Join-Path $pinnedBin 'vally.cmd') "@pwsh -NoProfile -File `"$fakeVally`" %*"
    } else {
        $pinnedVally = Join-Path $pinnedBin 'vally'
        Set-Content $pinnedVally "#!/usr/bin/env pwsh`n& '$fakeVally' @args`n"
        chmod +x $pinnedVally
    }

    $savedCliPath = [Environment]::GetEnvironmentVariable('COPILOT_CLI_PATH')
    $hadSavedCliPath = Test-Path Env:COPILOT_CLI_PATH
    $savedConnection = [Environment]::GetEnvironmentVariable('COPILOT_SDK_DEFAULT_CONNECTION')
    $hadSavedConnection = Test-Path Env:COPILOT_SDK_DEFAULT_CONNECTION
    try {
        Remove-Item Env:SKILL_EVAL_VALLY -ErrorAction SilentlyContinue
        Remove-Item Env:COPILOT_CLI_PATH -ErrorAction SilentlyContinue
        Remove-Item Env:COPILOT_SDK_DEFAULT_CONNECTION -ErrorAction SilentlyContinue

        Remove-Item $record -ErrorAction SilentlyContinue
        & $pinnedRunner Run -Root $pinnedRoot -Eval $specialized -OutputDirectory (Join-Path $testRoot 'pinned-single')
        $pinnedSingle = @(Read-Invocations)[-1]
        Assert-True ($null -eq $pinnedSingle.CopilotCliPath) (
            'Run set COPILOT_CLI_PATH instead of letting the SDK use its bundled runtime.'
        )
        Assert-True ($pinnedSingle.CopilotSdkConnection -eq 'stdio') (
            "Expected COPILOT_SDK_DEFAULT_CONNECTION 'stdio'; got '$($pinnedSingle.CopilotSdkConnection)'."
        )
        Assert-True (-not (Test-Path Env:COPILOT_CLI_PATH)) 'Run leaked COPILOT_CLI_PATH into the caller.'
        Assert-True (-not (Test-Path Env:COPILOT_SDK_DEFAULT_CONNECTION)) (
            'Run leaked COPILOT_SDK_DEFAULT_CONNECTION into the caller.'
        )

        Remove-Item $record -ErrorAction SilentlyContinue
        & $pinnedRunner Run -Root $pinnedRoot -OutputDirectory (Join-Path $testRoot 'pinned-all')
        $pinnedAll = @(Read-Invocations)[-1]
        Assert-True ($null -eq $pinnedAll.CopilotCliPath) (
            'All-suite Run set COPILOT_CLI_PATH instead of letting the SDK use its bundled runtime.'
        )
        Assert-True ($pinnedAll.CopilotSdkConnection -eq 'stdio') (
            'All-suite Run did not forward COPILOT_SDK_DEFAULT_CONNECTION.'
        )

        $env:COPILOT_CLI_PATH = '/custom/copilot'
        $env:COPILOT_SDK_DEFAULT_CONNECTION = 'inprocess'
        Remove-Item $record -ErrorAction SilentlyContinue
        & $pinnedRunner Run -Root $pinnedRoot -Eval $specialized -OutputDirectory (Join-Path $testRoot 'pinned-override')
        $pinnedOverride = @(Read-Invocations)[-1]
        Assert-True ($pinnedOverride.CopilotCliPath -eq '/custom/copilot') (
            'Run overwrote an explicit COPILOT_CLI_PATH.'
        )
        Assert-True ($env:COPILOT_CLI_PATH -eq '/custom/copilot') (
            'Run did not preserve caller COPILOT_CLI_PATH.'
        )
        Assert-True ($pinnedOverride.CopilotSdkConnection -eq 'inprocess' -and
            $env:COPILOT_SDK_DEFAULT_CONNECTION -eq 'inprocess') (
            'Run did not preserve an explicit COPILOT_SDK_DEFAULT_CONNECTION.'
        )
        Remove-Item Env:COPILOT_CLI_PATH -ErrorAction SilentlyContinue

        Remove-Item $pinnedSdkManifest
        $missingSdkRejected = $false
        try {
            & $pinnedRunner Run -Root $pinnedRoot -Eval $specialized -OutputDirectory (Join-Path $testRoot 'pinned-missing')
        } catch {
            $missingSdkRejected = $_.Exception.Message -like '*Run requires the pinned evaluation tools*'
        }
        Assert-True $missingSdkRejected 'Run did not reject a missing pinned Copilot SDK.'
    } finally {
        if ($hadSavedCliPath) {
            $env:COPILOT_CLI_PATH = $savedCliPath
        } else {
            Remove-Item Env:COPILOT_CLI_PATH -ErrorAction SilentlyContinue
        }
        if ($hadSavedConnection) {
            $env:COPILOT_SDK_DEFAULT_CONNECTION = $savedConnection
        } else {
            Remove-Item Env:COPILOT_SDK_DEFAULT_CONNECTION -ErrorAction SilentlyContinue
        }
    }

    Write-Host 'Skill-eval runner self-test passed.'
} finally {
    Remove-Item Env:SKILL_EVAL_RUNNER_RECORD -ErrorAction SilentlyContinue
    Remove-Item Env:SKILL_EVAL_FAKE_FAILURE -ErrorAction SilentlyContinue
    Remove-Item Env:SKILL_EVAL_FAKE_EXIT_CODE -ErrorAction SilentlyContinue
    Remove-Item Env:SKILL_EVAL_FAKE_EXIT_MODE -ErrorAction SilentlyContinue
    if ($hadPreviousVally) {
        $env:SKILL_EVAL_VALLY = $previousVally
    } else {
        Remove-Item Env:SKILL_EVAL_VALLY -ErrorAction SilentlyContinue
    }
    Remove-Item -Recurse -Force $testRoot
    Remove-Item -Recurse -Force (Join-Path $repoRoot $relativeOutput) -ErrorAction SilentlyContinue
}
