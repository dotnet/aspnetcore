#!/usr/bin/env bash
#
# Runs one shard of the generated test matrix: each configuration in <test output>/e2e-matrix/shard-<shard>.txt, in its
# own test process, with the configuration's environment variables (<name>.env) and test filter (<name>.filter).
# Every configuration runs even when an earlier one fails. In Azure Pipelines, each configuration's results are
# published as their own test run.
#
# Usage: run-matrix-shard.sh <test output directory> <shard> <results directory> [<run title suffix>]

set -uo pipefail

if [ $# -lt 3 ]; then
  echo "Usage: $0 <test output directory> <shard> <results directory> [<run title suffix>]" >&2
  exit 2
fi

testDir="${1%/}"
shard="$2"
resultsRoot="${3%/}"
runTitleSuffix="${4:-}"
matrixDir="$testDir/e2e-matrix"
shardFile="$matrixDir/shard-$shard.txt"

if [ ! -f "$shardFile" ]; then
  echo "##vso[task.logissue type=error]The test matrix has no shard $shard ('$shardFile' doesn't exist)."
  exit 1
fi

mapfile -t configurations < "$shardFile"
echo "Shard $shard runs ${#configurations[@]} configuration(s): ${configurations[*]}"

exitCode=0
for name in "${configurations[@]}"; do
  [ -z "$name" ] && continue

  resultsDir="$resultsRoot/$name"
  filter="$(cat "$matrixDir/$name.filter")"
  args=(
    --results-directory "$resultsDir"
    --report-trx --report-trx-filename "$name.trx"
    --timeout 40m
    --minimum-expected-tests 1
    # List only the failed tests: most of the skipped ones don't apply to the configuration.
    --output Minimal
  )
  if [ -n "$filter" ]; then
    args+=(--filter "$filter")
  fi

  echo "##[group]$name"
  echo "Environment: $(tr '\n' ' ' < "$matrixDir/$name.env")"
  echo "Filter: ${filter:-(none)}"
  (
    set -a
    source "$matrixDir/$name.env"
    set +a
    export E2E_ARTIFACTS_DIR="$resultsDir/test-artifacts"
    dotnet exec "$testDir/Microsoft.AspNetCore.Components.E2E.Next.Tests.dll" "${args[@]}" < /dev/null
  )
  configurationExitCode=$?
  echo "##[endgroup]"

  # MSTest keeps a copy of each result file of its own, besides the TRX's (which the test run attaches) and test-artifacts.
  rm -rf "$resultsDir"/MSTest-*

  if [ $configurationExitCode -ne 0 ]; then
    echo "##vso[task.logissue type=error]The tests failed in configuration $name (exit code $configurationExitCode)."
    exitCode=1
  fi

  if [ -n "${TF_BUILD:-}" ] && [ -f "$resultsDir/$name.trx" ]; then
    echo "##vso[results.publish type=VSTest;mergeResults=false;runTitle=ComponentsE2ENext-$name${runTitleSuffix:+-$runTitleSuffix};resultFiles=$resultsDir/$name.trx;]"
  fi
done

exit $exitCode
