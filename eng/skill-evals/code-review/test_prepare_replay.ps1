#requires -Version 7.0
param(
    [string]$Vally = 'npx',
    [string[]]$VallyPrefix = @('--yes', '--registry=https://packagefeedproxy.microsoft.io/npm/', '@microsoft/vally-cli@0.22.0')
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3

function Invoke-TestGit {
    $result = & git @args
    if ($LASTEXITCODE -ne 0) {
        throw "Fixture Git command failed: git $args"
    }
    return $result
}

function Assert-Equal {
    param($Expected, $Actual, [string]$Description)

    if ($Expected -cne $Actual) {
        throw "Expected $Description to be '$Expected'; got '$Actual'."
    }
}

function Assert-Fails {
    param([string]$Expected, [scriptblock]$Action)

    try {
        & $Action
    } catch {
        if ($_.Exception.Message.Contains($Expected, [StringComparison]::Ordinal)) {
            return
        }
        throw
    }
    throw "Expected a failure containing '$Expected'."
}

function Read-Yaml {
    param([string]$File)

    $json = Get-Content -LiteralPath $File -Raw |
        & npx --yes --registry=https://packagefeedproxy.microsoft.io/npm/ yaml@2.9.1 --json --single --strict
    if ($LASTEXITCODE -ne 0) {
        throw "Could not parse '$File'."
    }
    return $json | ConvertFrom-Json -AsHashtable -Depth 100
}

function Test-VallyPlan {
    param([string]$Output)

    Push-Location $Output
    try {
        & $Vally @VallyPrefix lint --strict --eval-spec corpus-replay.vally.yaml | Out-Host
        Assert-Equal 0 $LASTEXITCODE 'Vally lint exit code'
        $plan = & $Vally @VallyPrefix experiment run guidance.experiment.yaml --dry-run `
            --backend local --workers 1 --param "ASPNETCORE_REPLAY_REPO=$cache" --output-dir plan-results
        Assert-Equal 0 $LASTEXITCODE 'Vally dry-run exit code'
        $plan | Out-Host
        $summary = $plan -join "`n"
        if ($summary -notmatch '(?m)^Baseline:\s+before$' -or $summary -notmatch '(?m)^Plans:\s+2$') {
            throw 'Vally dry run did not resolve both arms with before as the baseline.'
        }
    } finally {
        Pop-Location
    }
}

$testRoot = Join-Path ([IO.Path]::GetTempPath()) "aspnetcore-replay-test-$([guid]::NewGuid().ToString('N'))"
$root = Join-Path $testRoot 'source'
$cache = Join-Path $testRoot 'cache with spaces'
$suite = Join-Path $root 'eng/skill-evals/code-review'
$skill = Join-Path $root '.github/skills/widget'
New-Item -ItemType Directory -Path $suite, $skill -Force | Out-Null

try {
    $helper = Join-Path $suite 'prepare_replay.ps1'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'prepare_replay.ps1') -Destination $helper
    [IO.File]::WriteAllText("$root/rules.md", "baseline rules`r`nwithout final newline")
    Set-Content -LiteralPath "$root/companion.md" 'shared companion'
    Set-Content -LiteralPath "$root/newer.md" 'baseline-only in historical comparison'
    Set-Content -LiteralPath "$skill/SKILL.md" "---`nname: widget`ndescription: Review widgets.`n---`nBaseline skill."
    Invoke-TestGit -C $root init -q -b main
    Invoke-TestGit -C $root config user.email skill-evals@example.invalid
    Invoke-TestGit -C $root config user.name 'Skill eval self-test'
    Invoke-TestGit -C $root config core.autocrlf false
    Invoke-TestGit -C $root add -- rules.md companion.md newer.md .github
    Invoke-TestGit -C $root commit -qm baseline
    $baseline = Invoke-TestGit -C $root rev-parse HEAD
    Invoke-TestGit -C $root update-ref refs/remotes/origin/main $baseline
    Invoke-TestGit -C $root switch -qc historical
    Set-Content -LiteralPath "$root/rules.md" 'historical rules'
    Invoke-TestGit -C $root rm -q -- newer.md
    Invoke-TestGit -C $root commit -qam historical
    $historical = Invoke-TestGit -C $root rev-parse HEAD
    Invoke-TestGit -C $root switch -qc candidate main
    Set-Content -LiteralPath "$root/rules.md" 'candidate rules'
    Invoke-TestGit -C $root commit -qam candidate
    Add-Content -LiteralPath "$skill/SKILL.md" 'Candidate skill detail.'
    Set-Content -LiteralPath "$root/addition.md" 'added rule'

    $spec = Join-Path $suite 'corpus-replay.vally.yaml'
    Set-Content -LiteralPath $spec @"
name: replay-fixture
type: capability
defaults:
  executor: copilot-sdk
  model: gpt-6.2-sol
  judge_model: gpt-6.2-sol
  runs: 1
stimuli:
  - name: must-find
    tags: { pr: "101", cohort: must-find, mergeBase: "$baseline", baseTip: "$baseline" }
    agent_environment:
      git: { type: worktree, source: '`${ASPNETCORE_REPLAY_REPO=./aspnetcore-replay-source}', ref: "$historical" }
    prompt: |
      Review the pinned change.
      Report relevant findings.
    rubric: [Explains the material finding.]
    graders:
      - type: prompt
        config:
          scoring: binary
          threshold: 1
          prompt: Grade only the final report.
  - name: control
    tags: { pr: "102", cohort: control, mergeBase: "$baseline", baseTip: "$baseline" }
    agent_environment:
      git: { type: worktree, source: '`${ASPNETCORE_REPLAY_REPO=./aspnetcore-replay-source}', ref: "$baseline" }
    prompt: Review the clean control.
  - name: excluded
    tags: { pr: "103", cohort: excluded, mergeBase: "$baseline", baseTip: "$baseline" }
    agent_environment:
      git: { type: worktree, source: '`${ASPNETCORE_REPLAY_REPO=./aspnetcore-replay-source}', ref: "$baseline" }
    prompt: Retain for provenance only.
"@

    Invoke-TestGit init --quiet -- $cache
    Invoke-TestGit -C $cache fetch --quiet -- $root "${baseline}:refs/seed/baseline"
    $common = @{ Pr = @(101, 102); Path = @('rules.md', 'companion.md', 'newer.md'); CacheDir = $cache }
    $filesOutput = Join-Path $testRoot 'files output'
    Assert-Fails 'missing pins with -SkipFetch' { & $helper @common -SkipFetch -OutputDir $filesOutput }
    $messages = (& $helper @common -RemoteUrl $root -OutputDir $filesOutput 6>&1 | Out-String)
    foreach ($expected in @(
        "Baseline commit: $baseline"
        'Fetching 1 missing replay pin(s)'
        "PR 101 ($historical): rules.md = different"
        "PR 101 ($historical): companion.md = same"
        "PR 101 ($historical): newer.md = absent"
        "PR 102 ($baseline): rules.md = same"
        'vally lint --strict'
        'vally experiment run'
        '--dry-run'
        'inspect events.jsonl manually'
    )) {
        Assert-Equal $true $messages.Contains($expected) "prep output containing $expected"
    }
    $fetched = @(Invoke-TestGit -C $cache for-each-ref '--format=%(refname)' refs/replay)
    Assert-Equal "refs/replay/$historical" ($fetched -join ',') 'fetched refs'
    Assert-Equal "baseline rules`r`nwithout final newline" ([IO.File]::ReadAllText("$filesOutput/baseline/rules.md")) 'baseline file bytes'
    Assert-Equal 'candidate rules' (Get-Content -LiteralPath "$filesOutput/candidate/rules.md") 'candidate file'
    foreach ($arm in 'baseline', 'candidate') {
        Assert-Equal 'shared companion' (Get-Content -LiteralPath "$filesOutput/$arm/companion.md") "$arm companion file"
    }
    $original = Read-Yaml $spec
    $original['stimuli'] = @($original['stimuli'][0..1])
    $slice = Read-Yaml "$filesOutput/corpus-replay.vally.yaml"
    Assert-Equal ($original | ConvertTo-Json -Depth 100 -Compress) ($slice | ConvertTo-Json -Depth 100 -Compress) 'sliced corpus'
    $experiment = Read-Yaml "$filesOutput/guidance.experiment.yaml"
    Assert-Equal '/environment/files' ($experiment['vary'] -join ',') 'file vary path'
    foreach ($arm in 'before', 'after') {
        $files = $experiment['variants'][$arm]['environment']['files']
        Assert-Equal 'companion.md,newer.md,rules.md' ($files.dest -join ',') "$arm overlay destinations"
    }
    Test-VallyPlan $filesOutput
    Write-Host '  [OK] committed edit, identical companion, historical statuses, and native file plan'

    $skillOutput = Join-Path $testRoot 'skill'
    $messages = (& $helper -Pr 101, 102 -Skill widget -CacheDir $cache `
        -RemoteUrl (Join-Path $testRoot 'nonexistent remote') -OutputDir $skillOutput 6>&1 | Out-String)
    Assert-Equal $true $messages.Contains('All replay pins already present') 'persistent cache reuse without reaching the remote'
    $experiment = Read-Yaml "$skillOutput/guidance.experiment.yaml"
    Assert-Equal '/environment/skills' ($experiment['vary'] -join ',') 'skill vary path'
    foreach ($arm in 'before', 'after') {
        $skillSpec = $experiment['variants'][$arm]['environment']['skills'] -join ','
        Assert-Equal $true (Test-Path -LiteralPath "$skillOutput/$skillSpec/SKILL.md" -PathType Leaf) "$arm staged skill"
    }
    Test-VallyPlan $skillOutput
    Write-Host '  [OK] persistent cache and native skill plan'

    $additionOutput = Join-Path $testRoot 'addition'
    $warnings = (& $helper -Pr 103 -AllowExcluded -Path addition.md -CacheDir $cache `
        -SkipFetch -OutputDir $additionOutput 3>&1 | Out-String)
    Assert-Equal $true $warnings.Contains('cohort=control') 'missing control warning'
    Assert-Equal $true $warnings.Contains('New baseline-relative file') 'baseline addition warning'
    $experiment = Read-Yaml "$additionOutput/guidance.experiment.yaml"
    Assert-Equal 0 $experiment['variants']['before']['environment']['files'].Count 'before overlays for new file'
    Assert-Equal 'addition.md' $experiment['variants']['after']['environment']['files'][0]['dest'] 'new file after overlay'
    Test-VallyPlan $additionOutput
    Write-Host '  [OK] explicitly included excluded case and baseline-relative addition'

    $failureOutput = Join-Path $testRoot 'should-not-exist'
    $failure = @{ Pr = @(101, 102); CacheDir = $cache; SkipFetch = $true; OutputDir = $failureOutput }
    Assert-Fails 'byte-identical' { & $helper @failure -Path companion.md -BaseRef $baseline }
    Assert-Fails 'byte-identical' { & $helper @failure -Path rules.md -BaseRef HEAD }
    Assert-Fails 'PR 999 was not found' { & $helper -Pr 999 -Path rules.md -SkipFetch -OutputDir $failureOutput }
    Assert-Fails 'PR 103 is excluded' { & $helper -Pr 103 -Path rules.md -SkipFetch -OutputDir $failureOutput }
    Assert-Fails 'escapes the working tree' { & $helper @failure -Path ../outside.md }
    Remove-Item -LiteralPath "$root/newer.md"
    Assert-Fails 'Missing or deleted working-tree file' { & $helper @failure -Path rules.md, newer.md }
    $invalidSpec = Read-Yaml $spec
    $invalidSpec['stimuli'][0]['tags']['baseTip'] = 'not-a-pin'
    $invalidSpec | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath $spec
    Assert-Fails 'invalid head, mergeBase, or baseTip SHA' { & $helper @failure -Path rules.md }
    Assert-Equal $false (Test-Path -LiteralPath $failureOutput) 'no scratch directory on input failure'
    Write-Host '  [OK] identical arms and invalid inputs fail before staging'
    Write-Host 'Replay preparation self-tests passed.'
} finally {
    Remove-Item -LiteralPath $testRoot -Recurse -Force
}
