#requires -Version 7.0
[CmdletBinding(DefaultParameterSetName = 'Files')]
param(
    [Parameter(Mandatory)]
    [int[]]$Pr,

    [Parameter(Mandatory, ParameterSetName = 'Files')]
    [string[]]$Path,

    [Parameter(Mandatory, ParameterSetName = 'Skill')]
    [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9_-]*$')]
    [string]$Skill,

    [switch]$AllowExcluded,
    [string]$BaseRef,
    [string]$CacheDir = (Join-Path ([IO.Path]::GetTempPath()) 'aspnetcore-code-review-replay-source'),
    [string]$OutputDir = (Join-Path ([IO.Path]::GetTempPath()) "aspnetcore-code-review-replay-$([guid]::NewGuid().ToString('N'))"),
    [string]$RemoteUrl = 'https://github.com/dotnet/aspnetcore.git',
    [switch]$SkipFetch
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3
$PSNativeCommandUseErrorActionPreference = $false
$OutputEncoding = [Text.UTF8Encoding]::new($false)

$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$cacheRoot = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($CacheDir)
$outputRoot = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDir)
$specName = 'corpus-replay.vally.yaml'

function Invoke-YamlCli {
    param([string]$Text, [string]$Description, [switch]$AsJson)

    # Use the same bundled CLI version as stage_run.ps1.
    $options = @('--single', '--strict')
    if ($AsJson) {
        $options += '--json'
    }
    $result = $Text | & npx --yes --registry=https://packagefeedproxy.microsoft.io/npm/ yaml@2.9.1 @options
    if ($LASTEXITCODE -ne 0 -or -not $result) {
        throw "Could not process $Description as a single, strict YAML document."
    }
    return $result
}

# Remove this slicing step when Vally supports experiment stimulus selection by tag.
function Select-Corpus {
    param([string]$SpecPath)

    $corpus = Invoke-YamlCli (Get-Content -LiteralPath $SpecPath -Raw) "'$SpecPath'" -AsJson |
        ConvertFrom-Json -AsHashtable -Depth 100
    $selected = @($corpus['stimuli'] | Where-Object { [string]$_['tags']['pr'] -in $Pr })
    $selectedNumbers = @($selected | ForEach-Object { $_['tags']['pr'] })
    foreach ($number in $Pr) {
        if ($number -notin $selectedNumbers) {
            throw "PR $number was not found in '$SpecPath'."
        }
    }
    foreach ($stimulus in $selected) {
        $tags = $stimulus['tags']
        if ($tags['cohort'] -eq 'excluded' -and -not $AllowExcluded) {
            throw "PR $($tags['pr']) is excluded. Specify -AllowExcluded to replay it explicitly."
        }
        foreach ($pin in @(Get-ReplayPins $stimulus)) {
            if ($pin -cnotmatch '\A[0-9a-fA-F]{40}\z') {
                throw "PR $($tags['pr']) has a missing or invalid head, mergeBase, or baseTip SHA."
            }
        }
    }
    if (-not ($selected | Where-Object { $_['tags']['cohort'] -eq 'control' })) {
        Write-Warning 'No selected PR has cohort=control. Include a clean control when comparing guidance.'
    }
    $corpus['stimuli'] = $selected
    return $corpus
}

function Get-ReplayPins {
    param($Stimulus)

    $environment = $Stimulus['agent_environment']
    $git = if ($environment) { $environment['git'] }
    return @(
        $(if ($git) { $git['ref'] } else { $null })
        $Stimulus['tags']['mergeBase']
        $Stimulus['tags']['baseTip']
    )
}

function Get-BaselineCommit {
    if ($BaseRef) {
        $commit = & git -C $repoRoot rev-parse --verify --end-of-options "$BaseRef^{commit}"
        if ($LASTEXITCODE -eq 0) {
            return $commit
        }
        throw "Could not resolve -BaseRef '$BaseRef' to a commit."
    }
    foreach ($ref in 'origin/main', 'main') {
        $commit = & git -C $repoRoot merge-base HEAD $ref 2>$null
        if ($LASTEXITCODE -eq 0) {
            return $commit
        }
    }
    throw 'Could not find the merge base of HEAD and origin/main or main. Fetch main or specify -BaseRef.'
}

function Get-WorkingPath {
    param([string]$RepoPath)

    if ([IO.Path]::IsPathRooted($RepoPath) -or $RepoPath.Contains(':')) {
        throw "Expected a repo-relative path, not '$RepoPath'."
    }
    $fullPath = [IO.Path]::GetFullPath($RepoPath.Replace('\', '/'), $repoRoot)
    $relativePath = [IO.Path]::GetRelativePath($repoRoot, $fullPath).Replace('\', '/')
    if ([IO.Path]::IsPathRooted($relativePath) -or $relativePath -eq '..' -or
        $relativePath.StartsWith('../', [StringComparison]::Ordinal) -or
        $relativePath -match '^\.git(?:/|$)') {
        throw "Path '$RepoPath' escapes the working tree or refers to Git metadata."
    }

    $currentPath = $repoRoot
    foreach ($segment in $relativePath.Split('/')) {
        $currentPath = Join-Path $currentPath $segment
        $item = Get-Item -LiteralPath $currentPath -Force -ErrorAction SilentlyContinue
        if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Path '$RepoPath' traverses a symlink or reparse point at '$currentPath'."
        }
    }
    return $relativePath
}

function Get-GitFiles {
    param([string]$Root, [string]$Commit, [string[]]$Paths)

    $entries = & git -C $Root --literal-pathspecs -c core.quotePath=false ls-tree `
        -r --full-tree $Commit -- @Paths
    if ($LASTEXITCODE -ne 0) {
        throw "Could not list files at commit '$Commit' in '$Root'."
    }
    $files = [Collections.Generic.Dictionary[string, object]]::new([StringComparer]::Ordinal)
    foreach ($entry in $entries) {
        if ($entry -notmatch '^(?<mode>\d+) \w+ (?<oid>[a-f0-9]+)\t(?<path>[^"].*)$') {
            throw "Cannot stage or compare Git tree entry '$entry'."
        }
        $files.Add($Matches['path'], @{ Mode = $Matches['mode']; Oid = $Matches['oid'] })
    }
    return ,$files
}

function Copy-BaselineFile {
    param([string]$Commit, [string]$RepoPath, [string]$Destination)

    # PowerShell 7.0 native redirection decodes text; use the raw blob stream.
    $start = [Diagnostics.ProcessStartInfo]::new('git')
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    foreach ($argument in @('-C', $repoRoot, 'show', '--no-textconv', "${Commit}:$RepoPath")) {
        $start.ArgumentList.Add($argument)
    }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $file = [IO.File]::Create($Destination)
        try {
            $process.StandardOutput.BaseStream.CopyTo($file)
        } finally {
            $file.Dispose()
        }
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) {
            throw "Could not stage '$RepoPath' from '$Commit'."
        }
    } finally {
        $process.Dispose()
    }
}

function Test-CachedPin {
    param([string]$Pin)

    & git -C $cacheRoot cat-file -e "$Pin^{commit}" 2>$null
    return $LASTEXITCODE -eq 0
}

function Initialize-ReplayCache {
    param([string[]]$Pins)

    if (-not [IO.Directory]::Exists($cacheRoot) -or
        -not (Get-ChildItem -LiteralPath $cacheRoot -Force | Select-Object -First 1)) {
        & git init --quiet -- $cacheRoot
        if ($LASTEXITCODE -ne 0) {
            throw "Could not initialize replay cache '$cacheRoot'."
        }
    }
    $gitDir = & git -C $cacheRoot rev-parse --git-dir 2>$null
    if ($LASTEXITCODE -ne 0 -or $gitDir -notin '.', '.git') {
        throw "Replay cache '$cacheRoot' is not a standalone Git repository."
    }
    $missing = @($Pins | Where-Object { -not (Test-CachedPin $_) })
    if ($missing.Count -eq 0) {
        Write-Host "All replay pins already present in '$cacheRoot'."
        return
    }
    if ($SkipFetch) {
        throw "Replay cache '$cacheRoot' is missing pins with -SkipFetch: $($missing -join ', ')."
    }
    $refspecs = @($missing | ForEach-Object { "${_}:refs/replay/$_" })
    Write-Host "Fetching $($missing.Count) missing replay pin(s) into '$cacheRoot'."
    & git -C $cacheRoot fetch --no-tags --no-recurse-submodules -- $RemoteUrl @refspecs | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "Could not fetch replay pins into '$cacheRoot': $($missing -join ', ')."
    }
    foreach ($pin in $missing) {
        if (-not (Test-CachedPin $pin)) {
            throw "Replay pin '$pin' is still missing after fetching into '$cacheRoot'."
        }
    }
}

function New-FileOverlay {
    param([string]$Arm, [string[]]$Paths)

    foreach ($repoPath in $Paths) {
        @{ src = "./$Arm/$repoPath"; dest = $repoPath }
    }
}

function Format-CommandPath {
    param([string]$Value)

    return "'" + $Value.Replace("'", "''") + "'"
}

$corpus = Select-Corpus (Join-Path $PSScriptRoot $specName)
$baseline = Get-BaselineCommit
Write-Host "Baseline commit: $baseline"

if ($Skill) {
    $skillPath = Get-WorkingPath ".github/skills/$Skill"
    $before = Get-GitFiles $repoRoot $baseline @($skillPath)
    if (-not $before.ContainsKey("$skillPath/SKILL.md")) {
        throw "Skill '$Skill' does not exist at baseline '$baseline'. A skill comparison requires both versions."
    }
    if (-not (Test-Path -LiteralPath (Join-Path $repoRoot "$skillPath/SKILL.md") -PathType Leaf)) {
        throw "Missing working-tree skill '$Skill' (expected '$skillPath/SKILL.md')."
    }
    $candidatePaths = @(
        foreach ($item in Get-ChildItem -LiteralPath (Join-Path $repoRoot $skillPath) -Recurse -Force) {
            $relative = Get-WorkingPath ([IO.Path]::GetRelativePath($repoRoot, $item.FullName))
            if (-not $item.PSIsContainer) {
                $relative
            }
        }
    )
} else {
    $candidatePaths = @(
        foreach ($repoPath in $Path) {
            $relative = Get-WorkingPath $repoPath
            if (-not (Test-Path -LiteralPath (Join-Path $repoRoot $relative) -PathType Leaf)) {
                throw "Missing or deleted working-tree file '$relative'. environment.files cannot delete files."
            }
            $relative
        }
    )
    $candidatePaths = @($candidatePaths | Sort-Object -Unique -CaseSensitive)
    $before = Get-GitFiles $repoRoot $baseline @($candidatePaths)
}

$beforePaths = @($before.Keys | Sort-Object -CaseSensitive)
foreach ($repoPath in $beforePaths) {
    if ($before[$repoPath].Mode -notin '100644', '100755' -or
        (-not $Skill -and $repoPath -cnotin $candidatePaths)) {
        throw "Baseline entry '$repoPath' is not a regular file overlay at the requested path."
    }
}
$changed = $before.Count -ne $candidatePaths.Count
foreach ($repoPath in $candidatePaths) {
    if (-not $before.ContainsKey($repoPath)) {
        if (-not $Skill) {
            Write-Warning "New baseline-relative file '$repoPath': before leaves the historical checkout unchanged at this path."
        }
        $changed = $true
        continue
    }
    $candidateOid = & git -C $repoRoot hash-object --no-filters -- $repoPath
    if ($LASTEXITCODE -ne 0) {
        throw "Could not compare working-tree file '$repoPath' with the baseline."
    }
    $changed = $changed -or $candidateOid -cne $before[$repoPath].Oid
}
if (-not $changed) {
    throw 'The before and after inputs are byte-identical. Select at least one changed file.'
}

if ((Test-Path -LiteralPath $outputRoot) -and (
    -not [IO.Directory]::Exists($outputRoot) -or
    (Get-ChildItem -LiteralPath $outputRoot -Force | Select-Object -First 1))) {
    throw "Output directory '$outputRoot' must be new or empty."
}
$relativeCache = [IO.Path]::GetRelativePath($outputRoot, $cacheRoot).Replace('\', '/')
if (-not [IO.Path]::IsPathRooted($relativeCache) -and $relativeCache -ne '..' -and
    -not $relativeCache.StartsWith('../', [StringComparison]::Ordinal)) {
    throw '-CacheDir must not be inside -OutputDir.'
}
$pins = @($corpus['stimuli'] | ForEach-Object { Get-ReplayPins $_ } | Sort-Object -Unique)
Initialize-ReplayCache $pins

if ($Skill) {
    $beforeDir = 'before'
    $afterDir = 'after'
    $vary = '/environment/skills'
    $beforeEnvironment = @{ skills = @("./$beforeDir/$skillPath") }
    $afterEnvironment = @{ skills = @("./$afterDir/$skillPath") }
} else {
    $beforeDir = 'baseline'
    $afterDir = 'candidate'
    $vary = '/environment/files'
    $beforeEnvironment = @{ files = @(New-FileOverlay $beforeDir $beforePaths) }
    $afterEnvironment = @{ files = @(New-FileOverlay $afterDir $candidatePaths) }
}
$experiment = [ordered]@{
    name = 'review-guidance-ab'
    evals = @($specName)
    vary = @($vary)
    baseline = 'before'
    variants = [ordered]@{
        before = @{ environment = $beforeEnvironment }
        after = @{ environment = $afterEnvironment }
    }
}

[void][IO.Directory]::CreateDirectory((Join-Path $outputRoot $beforeDir))
[void][IO.Directory]::CreateDirectory((Join-Path $outputRoot $afterDir))
foreach ($repoPath in $beforePaths) {
    $target = Join-Path $outputRoot "$beforeDir/$repoPath"
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
    Copy-BaselineFile $baseline $repoPath $target
}
foreach ($repoPath in $candidatePaths) {
    $target = Join-Path $outputRoot "$afterDir/$repoPath"
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
    Copy-Item -LiteralPath (Join-Path $repoRoot $repoPath) -Destination $target
}

$allPaths = @(@($beforePaths) + @($candidatePaths) | Sort-Object -Unique -CaseSensitive)
foreach ($stimulus in $corpus['stimuli']) {
    $head = $stimulus['agent_environment']['git']['ref']
    $historical = Get-GitFiles $cacheRoot $head $allPaths
    foreach ($repoPath in $allPaths) {
        $status = if (-not $historical.ContainsKey($repoPath)) {
            'absent'
                } elseif ($before.ContainsKey($repoPath) -and
                    $historical[$repoPath].Mode -in '100644', '100755' -and
                    $historical[$repoPath].Oid -ceq $before[$repoPath].Oid) {
            'same'
        } else {
            'different'
        }
        Write-Host "PR $($stimulus['tags']['pr']) ($head): $repoPath = $status"
    }
}

$specPath = Join-Path $outputRoot $specName
$experimentPath = Join-Path $outputRoot 'guidance.experiment.yaml'
Invoke-YamlCli ($corpus | ConvertTo-Json -Depth 100) 'sliced replay corpus' | Set-Content -LiteralPath $specPath
Invoke-YamlCli ($experiment | ConvertTo-Json -Depth 100) 'replay experiment' | Set-Content -LiteralPath $experimentPath

$replayArgs = "--backend local --workers 1 --param $(Format-CommandPath "ASPNETCORE_REPLAY_REPO=$cacheRoot")"
$runCommand = "vally experiment run $(Format-CommandPath $experimentPath) $replayArgs"
Write-Host ''
Write-Host "vally lint --strict --eval-spec $(Format-CommandPath $specPath)"
Write-Host "$runCommand --dry-run --output-dir $(Format-CommandPath (Join-Path $outputRoot 'plan-results'))"
Write-Host "$runCommand --output-dir $(Format-CommandPath (Join-Path $outputRoot 'results'))"
Write-Host 'After a model run, inspect events.jsonl manually to verify which guidance each arm received.'
