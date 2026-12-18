#requires -Version 7.0
param(
    [Parameter(Position = 0)]
    [ValidateSet('Validate', 'Test', 'Lint', 'Run')]
    [string]$Action = 'Validate',

    [string]$Eval,

    [string]$Suite,

    [string]$Experiment,

    [string]$OutputDirectory,

    [string]$Root,

    [string]$Vally = 'npx',

    [string[]]$VallyPrefix = @(
        '--yes',
        '--registry=https://packagefeedproxy.microsoft.io/npm/',
        '@microsoft/vally-cli@0.22.0'
    ),

    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$Arguments
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3

$usePinnedCopilotRuntime = $false
if (-not $PSBoundParameters.ContainsKey('Vally')) {
    $installedVally = if ($IsWindows) {
        Join-Path $PSScriptRoot 'evaluation-tools/node_modules/.bin/vally.cmd'
    } else {
        Join-Path $PSScriptRoot 'evaluation-tools/node_modules/.bin/vally'
    }
    $installedSdkManifest = Join-Path $PSScriptRoot 'evaluation-tools/node_modules/@github/copilot-sdk/package.json'
    if (-not [string]::IsNullOrWhiteSpace($env:SKILL_EVAL_VALLY)) {
        $Vally = $env:SKILL_EVAL_VALLY
        if (-not $PSBoundParameters.ContainsKey('VallyPrefix')) {
            $VallyPrefix = @()
        }
    } elseif (Test-Path $installedVally -PathType Leaf) {
        if ($Action -eq 'Run' -and -not (Test-Path $installedSdkManifest -PathType Leaf)) {
            throw 'Run requires the pinned evaluation tools. Run npm ci --prefix eng/skill-evals/evaluation-tools first.'
        }
        $Vally = $installedVally
        $usePinnedCopilotRuntime = $Action -eq 'Run'
        if (-not $PSBoundParameters.ContainsKey('VallyPrefix')) {
            $VallyPrefix = @()
        }
    } elseif ($Action -eq 'Run') {
        throw 'Run requires the pinned evaluation tools. Run npm ci --prefix eng/skill-evals/evaluation-tools first.'
    }
}

$repoRoot = if ($Root) {
    (Resolve-Path $Root).Path
} else {
    (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
}
$evalRoot = Join-Path $repoRoot 'eng/skill-evals'

function Test-IsLink {
    param([IO.FileSystemInfo]$Item)

    return $null -ne $Item.LinkType -or (
        ($Item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0
    )
}

function Assert-UnlinkedSuiteDirectory {
    param([string]$Path)

    if ((Test-Path -LiteralPath $Path) -and (Test-IsLink (Get-Item -LiteralPath $Path -Force))) {
        throw "Suite directory '$Path' is a symlink or reparse point. Select a suite in a real directory."
    }
}

if ($Suite) {
    if ($Suite -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]*$' -or $Suite.Contains('..')) {
        throw "Invalid suite name '$Suite'."
    }
    if ($Eval) {
        throw 'Specify either -Suite or -Eval, not both.'
    }
    $suiteDirectory = Join-Path $evalRoot $Suite
    Assert-UnlinkedSuiteDirectory $suiteDirectory
    $Eval = Join-Path $suiteDirectory 'eval.vally.yaml'
    if (-not (Test-Path $Eval -PathType Leaf)) {
        throw "Missing suite specification at '$Eval'."
    }
}
$runtimeRoot = Join-Path $repoRoot '.github/skills'
$standardExperiment = Join-Path $evalRoot 'skills-vs-baseline.experiment.yaml'
$smokeExperiment = Join-Path $evalRoot 'skills-smoke.experiment.yaml'
$hasExplicitExperiment = -not [string]::IsNullOrWhiteSpace($Experiment)
$selectedExperiment = if ($hasExplicitExperiment) {
    $candidate = if ([IO.Path]::IsPathRooted($Experiment)) {
        $Experiment
    } else {
        Join-Path $repoRoot $Experiment
    }
    (Resolve-Path $candidate).Path
} else {
    $standardExperiment
}
$script:vallyInitialized = $false

function Resolve-Eval {
    if (-not $Eval) {
        return $null
    }

    $candidate = if ([IO.Path]::IsPathRooted($Eval)) {
        $Eval
    } else {
        Join-Path $repoRoot $Eval
    }
    return (Resolve-Path $candidate).Path
}

function Get-EvalTreeDirectories {
    param([string]$Root)

    $excludedNodeModules = [IO.Path]::GetFullPath((Join-Path $evalRoot 'evaluation-tools/node_modules'))
    $rootDirectory = Get-Item -LiteralPath $Root -Force
    if (Test-IsLink $rootDirectory) {
        $rootDirectory
        return
    }

    $stack = [Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    $stack.Push($rootDirectory)
    while ($stack.Count -gt 0) {
        $current = $stack.Pop()
        $current
        foreach ($child in Get-ChildItem -LiteralPath $current.FullName -Directory) {
            if ([IO.Path]::GetFullPath($child.FullName) -eq $excludedNodeModules) {
                continue
            }
            if (Test-IsLink $child) {
                $child
            } else {
                $stack.Push($child)
            }
        }
    }
}

function Get-EvalTreeSpecs {
    param([string]$Root)

    return @(
        Get-EvalTreeDirectories $Root |
            Where-Object { -not (Test-IsLink $_) } |
            ForEach-Object { Get-ChildItem -LiteralPath $_.FullName -File -Filter '*.vally.yaml' } |
            Sort-Object FullName
    )
}

function Get-EvalSpecs {
    $resolvedEval = Resolve-Eval
    if ($resolvedEval) {
        return @($resolvedEval)
    }
    return @(
        Get-EvalTreeSpecs $evalRoot |
            ForEach-Object FullName
    )
}

if ($Eval -and -not $Suite) {
    $resolvedSelection = Resolve-Eval
    $relativeSelection = [IO.Path]::GetRelativePath($evalRoot, $resolvedSelection).Replace('\', '/')
    if ($relativeSelection -match '^(?!\.\./)([^/]+)/') {
        Assert-UnlinkedSuiteDirectory (Join-Path $evalRoot $Matches[1])
    }
    if ($relativeSelection -match '^[^/]+/eval\.vally\.yaml$') {
        $Suite = Split-Path (Split-Path $resolvedSelection -Parent) -Leaf
    }
}

function Invoke-WithCopilotRuntime {
    param([scriptblock]$ScriptBlock)

    $previousConnection = $env:COPILOT_SDK_DEFAULT_CONNECTION
    if (-not $usePinnedCopilotRuntime -or -not [string]::IsNullOrWhiteSpace($previousConnection)) {
        & $ScriptBlock
        return
    }

    try {
        $env:COPILOT_SDK_DEFAULT_CONNECTION = 'stdio'
        & $ScriptBlock
    } finally {
        $env:COPILOT_SDK_DEFAULT_CONNECTION = $previousConnection
    }
}

function Invoke-Vally {
    param(
        [string[]]$VallyArguments,
        [switch]$TolerateExitOne
    )

    $command = Get-Command $Vally -ErrorAction SilentlyContinue
    if (-not $command) {
        throw "Vally command '$Vally' was not found."
    }

    if (-not $script:vallyInitialized) {
        $global:LASTEXITCODE = 0
        $versionOutput = & $Vally @VallyPrefix --version
        $versionSucceeded = $?
        $versionExitCode = $LASTEXITCODE
        if (-not $versionSucceeded -or $versionExitCode -ne 0) {
            throw "Vally version probe failed with exit code $versionExitCode."
        }

        $identity = ($versionOutput | Out-String).Trim()
        $commandPath = if ($command.Path) { $command.Path } else { $Vally }
        $invocation = (@($commandPath) + $VallyPrefix) -join ' '
        Write-Host "Using Vally: $invocation (reported version: $identity)"
        $script:vallyInitialized = $true
    }

    Invoke-WithCopilotRuntime {
        $global:LASTEXITCODE = 0
        & $Vally @VallyPrefix @VallyArguments
        $script:lastVallySucceeded = $?
        $script:lastVallyExitCode = $LASTEXITCODE
    }
    $invocationSucceeded = $script:lastVallySucceeded
    $invocationExitCode = $script:lastVallyExitCode
    $script:vallyExitCode = $invocationExitCode
    if ($TolerateExitOne -and $invocationExitCode -eq 1) {
        return
    }
    if (-not $invocationSucceeded -or $invocationExitCode -ne 0) {
        if ($invocationExitCode -eq 0) {
            $invocationExitCode = 1
        }
        exit $invocationExitCode
    }
}

function Invoke-VallyLint {
    $specs = @(Get-EvalSpecs)
    if ($specs.Count -eq 0) {
        throw "No Vally eval specifications were found under '$evalRoot'."
    }

    foreach ($spec in $specs) {
        $vallyArguments = @('lint', '--strict', $runtimeRoot, '--eval-spec', $spec)
        $vallyArguments += $Arguments
        Invoke-Vally $vallyArguments
    }
}

function Invoke-VallyIsolated {
    param(
        [string[]]$VallyArguments,
        [switch]$TolerateExitOne
    )

    $workDirectory = Join-Path ([IO.Path]::GetTempPath()) (
        'aspnetcore-skill-evals-' + [guid]::NewGuid().ToString('N')
    )
    New-Item -ItemType Directory -Path $workDirectory | Out-Null
    try {
        Push-Location $workDirectory
        Invoke-Vally $VallyArguments -TolerateExitOne:$TolerateExitOne
    } finally {
        Pop-Location
        Remove-Item -Recurse -Force $workDirectory
    }
}

function Invoke-VallyExperimentDryRun {
    param([string]$ExperimentPath)

    $vallyArguments = @(
        'experiment',
        'run', $ExperimentPath,
        '--compare',
        '--dry-run',
        '--output-dir', 'plan-results'
    )
    if ($Suite) {
        $vallyArguments += @('--eval-filter', "$Suite/eval.vally.yaml")
    }
    Invoke-VallyIsolated $vallyArguments
}

function Get-TrackedFiles {
    $global:LASTEXITCODE = 0
    $files = @(& git -C $repoRoot -c core.quotepath=false ls-files)
    if ($LASTEXITCODE -ne 0) {
        throw "Could not read tracked files from '$repoRoot'."
    }
    return [Collections.Generic.HashSet[string]]::new(
        [string[]]($files | ForEach-Object { $_.Replace('\', '/') })
    )
}

function Get-LayoutErrors {
    $errors = [Collections.Generic.List[string]]::new()
    if (-not (Test-Path $standardExperiment -PathType Leaf)) {
        $errors.Add("Missing standard experiment: $standardExperiment")
    }
    if (-not (Test-Path $smokeExperiment -PathType Leaf)) {
        $errors.Add("Missing smoke experiment: $smokeExperiment")
    }

    $layoutEvalRoot = if ($Suite) { Join-Path $evalRoot $Suite } else { $evalRoot }
    $standardSpecs = @(
        if ($Suite) {
            $Eval
        } else {
            Get-ChildItem $evalRoot -Directory -ErrorAction SilentlyContinue |
                Where-Object { -not (Test-IsLink $_) } |
                ForEach-Object { Join-Path $_.FullName 'eval.vally.yaml' } |
                Where-Object { Test-Path $_ -PathType Leaf }
        }
    )
    if ($standardSpecs.Count -eq 0) {
        $errors.Add("No standard */eval.vally.yaml specs were found under '$evalRoot'.")
    }
    foreach ($spec in $standardSpecs) {
        $skillName = Split-Path (Split-Path $spec -Parent) -Leaf
        $skillFile = Join-Path $runtimeRoot "$skillName/SKILL.md"
        if (-not (Test-Path $skillFile -PathType Leaf)) {
            $errors.Add("$spec has no matching runtime skill at '$skillFile'.")
        }
    }

    if (Test-Path $runtimeRoot -PathType Container) {
        foreach ($spec in Get-ChildItem $runtimeRoot -Recurse -File -Filter '*.vally.yaml') {
            $errors.Add("$($spec.FullName) is eval-only and belongs under '$evalRoot'.")
        }
        foreach ($directory in Get-ChildItem $runtimeRoot -Recurse -Directory) {
            if ($directory.Name -eq 'evals') {
                $errors.Add("$($directory.FullName) is eval-only and belongs under '$evalRoot'.")
            }
        }
    }

    $tracked = Get-TrackedFiles
    foreach ($spec in Get-EvalTreeSpecs $layoutEvalRoot) {
        $relative = [IO.Path]::GetRelativePath($repoRoot, $spec.FullName).Replace('\', '/')
        if (-not $tracked.Contains($relative)) {
            $errors.Add("$relative is not tracked by git and will not exist in CI.")
        }
    }

    foreach ($fixtures in Get-EvalTreeDirectories $layoutEvalRoot |
        Where-Object { $_.FullName -ne $layoutEvalRoot -and $_.Name -eq 'fixtures' }) {
        if (Test-IsLink $fixtures) {
            $errors.Add("$($fixtures.FullName) is a symlink; eval fixtures must be self-contained.")
            continue
        }
        $items = @(Get-ChildItem $fixtures.FullName -Recurse -Force)
        $fixtureFiles = @($items | Where-Object { -not $_.PSIsContainer })
        if ($fixtureFiles.Count -eq 0) {
            $errors.Add("$($fixtures.FullName) is empty and cannot be represented in git.")
            continue
        }
        foreach ($item in $items) {
            if (Test-IsLink $item) {
                $errors.Add("$($item.FullName) is a symlink; eval fixtures must be self-contained.")
            }
            if (-not $item.PSIsContainer) {
                $relative = [IO.Path]::GetRelativePath(
                    $repoRoot,
                    $item.FullName
                ).Replace('\', '/')
                if (-not $tracked.Contains($relative)) {
                    $errors.Add("$relative is not tracked by git and will not exist in CI.")
                }
            }
        }
    }
    return $errors
}

function Invoke-LayoutValidation {
    $errors = @(Get-LayoutErrors)
    if ($errors.Count -gt 0) {
        throw "Skill-eval layout validation failed:`n  - $($errors -join "`n  - ")"
    }
    Write-Host 'Skill-eval layout validation passed.'
}

switch ($Action) {
    'Validate' {
        Invoke-LayoutValidation
        Invoke-VallyLint
        if ($hasExplicitExperiment) {
            Invoke-VallyExperimentDryRun $selectedExperiment
        } else {
            Invoke-VallyExperimentDryRun $standardExperiment
            Invoke-VallyExperimentDryRun $smokeExperiment
        }
    }
    'Test' {
        & (Join-Path $PSScriptRoot 'test_validate.ps1')
        & (Join-Path $PSScriptRoot 'test_run.ps1')
        & (Join-Path $PSScriptRoot 'test_assert_results.ps1')
        & (Join-Path $PSScriptRoot 'test_stage_run.ps1')
        & (Join-Path $PSScriptRoot 'test_workflow.ps1')
    }
    'Lint' {
        Invoke-VallyLint
    }
    'Run' {
        $resolvedEval = Resolve-Eval
        $output = if ($OutputDirectory) {
            if ([IO.Path]::IsPathRooted($OutputDirectory)) {
                $OutputDirectory
            } else {
                Join-Path $repoRoot $OutputDirectory
            }
        } else {
            Join-Path $repoRoot 'artifacts/skill-evals'
        }

        if (-not $resolvedEval -and -not $hasExplicitExperiment) {
            $experimentOnlyOptions = @(
                $Arguments |
                    Where-Object { $_ -match '^--(?:variant|eval-filter|shard|shard-strategy|compare|dry-run)(?:=|$)' } |
                    ForEach-Object { ($_ -split '=', 2)[0] } |
                    Select-Object -Unique
            )
            if ($experimentOnlyOptions.Count -gt 0) {
                throw "Options $($experimentOnlyOptions -join ', ') require -Suite or -Experiment."
            }
            Invoke-WithCopilotRuntime {
                foreach ($directory in Get-ChildItem $evalRoot -Directory |
                    Where-Object { -not (Test-IsLink $_) }) {
                    if (Test-Path (Join-Path $directory.FullName 'eval.vally.yaml')) {
                        $suiteOutput = Join-Path $output $directory.Name
                        & $PSCommandPath Run -Root $repoRoot -Suite $directory.Name `
                            -OutputDirectory $suiteOutput `
                            -Vally $Vally -VallyPrefix $VallyPrefix @Arguments
                        if (-not $? -or $LASTEXITCODE -ne 0) {
                            throw "The '$($directory.Name)' suite run failed."
                        }
                    }
                }
            }
            break
        }
        $selectedSuite = if ($resolvedEval) {
            Split-Path (Split-Path $resolvedEval -Parent) -Leaf
        }
        if ($resolvedEval -and (Split-Path $resolvedEval -Leaf) -ne 'eval.vally.yaml' -and
            ($Arguments -match '^--dry-run(?:=|$)')) {
            throw '--dry-run is not supported by direct Vally eval runs. Use Validate to check the selected specification without running models.'
        }
        if (-not $resolvedEval -or (Split-Path $resolvedEval -Leaf) -eq 'eval.vally.yaml') {
            $vallyArguments = @(
                'experiment',
                'run', $selectedExperiment,
                '--compare',
                '--output-dir', $output
            )
            if ($resolvedEval) {
                $relativeEval = [IO.Path]::GetRelativePath(
                    $evalRoot,
                    $resolvedEval
                ).Replace('\', '/')
                $vallyArguments += @('--eval-filter', $relativeEval)
            }
        } else {
            $vallyArguments = @(
                'eval',
                '--eval-spec', $resolvedEval,
                '--output-dir', $output
            )
        }

        $vallyArguments += $Arguments
        $assertOptions = @{}
        if ($vallyArguments[0] -eq 'experiment') {
            for ($index = 0; $Arguments -and $index -lt $Arguments.Count; $index++) {
                if ($Arguments[$index] -match '^--variant(?:=(.*))?$') {
                    $assertOptions.Variant = if ($Arguments[$index].Contains('=')) {
                        $Matches[1]
                    } else {
                        if (++$index -ge $Arguments.Count) {
                            throw 'Missing value for --variant.'
                        }
                        $Arguments[$index]
                    }
                }
            }
        }
        $assertsResults = $vallyArguments[0] -eq 'experiment' -and $resolvedEval -and
            -not ($Arguments -match '^--(?:eval-filter|shard)(?:=|$)') -and
            $Arguments -notcontains '--dry-run'
        if ($vallyArguments[0] -eq 'experiment' -and -not $assertsResults -and $Arguments -notcontains '--dry-run') {
            Write-Warning "Result-set checks were not applied; Vally's exit status is returned. Use -Suite to check one eval; if --compare reports conflicting judge models, add --judge-model."
        }
        $existingRunDirectoryNames = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        if ($assertsResults -and (Test-Path -LiteralPath $output -PathType Container)) {
            foreach ($directory in Get-ChildItem -LiteralPath $output -Directory -ErrorAction SilentlyContinue) {
                [void]$existingRunDirectoryNames.Add($directory.Name)
            }
        }
        Invoke-VallyIsolated $vallyArguments -TolerateExitOne:(
            $assertsResults -and $Arguments -notcontains '--require-pass'
        )
        if ($assertsResults) {
            $newRunDirectories = @(
                Get-ChildItem -LiteralPath $output -Directory -ErrorAction SilentlyContinue |
                    Where-Object { -not $existingRunDirectoryNames.Contains($_.Name) }
            )
            if ($script:vallyExitCode -ne 0 -and (
                $newRunDirectories.Count -ne 1 -or
                -not (Test-Path -LiteralPath (Join-Path $newRunDirectories[0].FullName 'plan-snapshot.json') -PathType Leaf)
            )) {
                throw "Vally exited with code $script:vallyExitCode for '$selectedSuite' without producing a completed experiment plan."
            }
            if ($newRunDirectories.Count -ne 1) {
                throw "Expected one new Vally run directory under '$output'; found $($newRunDirectories.Count)."
            }
            # Vally 0.22 no longer includes a threshold in the plan snapshot.
            $minimumPassRate = switch ($selectedSuite) {
                { $_ -in 'review-public-api', 'validate-blazor-feature' } { 0.6 }
                { $_ -in 'pr-attention-queue', 'port-components-platform-api' } { 0.8 }
                default { 1.0 }
            }
            & (Join-Path $PSScriptRoot 'assert_results.ps1') -RunDirectory $newRunDirectories[0].FullName `
                -MinimumPassRate $minimumPassRate @assertOptions
            if ($script:vallyExitCode -eq 1) {
                Write-Warning "Vally exited with code 1 for '$selectedSuite'. Complete trials passed the applicable result-set checks."
            }
            $global:LASTEXITCODE = 0
        }
    }
}
