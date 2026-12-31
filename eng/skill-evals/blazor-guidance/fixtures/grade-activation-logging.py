# Licensed to the .NET Foundation under one or more agreements.
# The .NET Foundation licenses this file to you under the MIT license.

import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET


TEST_DIR = Path("src/Components/Server/test")
TEST_PROJECT = TEST_DIR / "Microsoft.AspNetCore.Components.Server.Tests.csproj"
EXPECTED = {
    "Pilot_ActivationLogsOriginalException",
    "Pilot_CircuitHandlerLogsOnlyOneError",
    "Pilot_InitialRootLimitRejectsWithoutError",
}
BUILD_ERROR = re.compile(r"^(?:.*?:\s*)?error(?:\s+([a-z][a-z0-9]*\d))?\s*:\s*(.*)$", re.IGNORECASE | re.MULTILINE)
INFRASTRUCTURE_FAILURE = re.compile(
    r"no space left on device|disk (?:is full|full)|input/output error|(?:system\.)?ioexception|"
    r"cannot allocate memory|out of memory|permission denied|access .* denied|"
    r"failed to (?:start|launch) (?:the )?process|process (?:was killed|terminated unexpectedly)",
    re.IGNORECASE,
)


def git(*args):
    return subprocess.check_output(["git", *args])


def run(*args):
    return subprocess.run(args, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)


def require_success(result):
    if result.returncode:
        raise ValueError(result.stdout[-4000:])


def is_build_infrastructure_failure(result):
    errors = BUILD_ERROR.findall(result.stdout)
    if errors:
        return all(
            code.upper().startswith(("MSB", "NU", "NETSDK"))
            or code.upper() in {"CS0016", "CS2012"}
            or (not code and INFRASTRUCTURE_FAILURE.search(message))
            for code, message in errors
        )
    return result.returncode < 0 or bool(INFRASTRUCTURE_FAILURE.search(result.stdout))


def instrument_factory(source):
    # The historical factory has neither options nor a logger parameter.
    if "CircuitOptions options = null" not in source:
        source = source.replace(
            "CircuitClientProxy clientProxy = null)",
            "CircuitClientProxy clientProxy = null,\n        CircuitOptions options = null)",
        ).replace("new CircuitOptions()", "options")
        source = source.replace(
            "        clientProxy = clientProxy",
            "        options ??= new CircuitOptions();\n        clientProxy = clientProxy",
        )
    substitutions = {
        "CircuitOptions options = null)": "CircuitOptions options = null,\n        ILoggerFactory loggerFactory = null)",
        "NullLoggerFactory.Instance,": "loggerFactory ?? NullLoggerFactory.Instance,",
        "NullLogger.Instance,": "loggerFactory?.CreateLogger<RemoteRenderer>() ?? NullLogger<RemoteRenderer>.Instance,",
        "NullLogger<CircuitHost>.Instance);": "loggerFactory?.CreateLogger<CircuitHost>() ?? NullLogger<CircuitHost>.Instance);",
    }
    for before, after in substitutions.items():
        if source.count(before) != 1:
            raise ValueError(f"Unexpected TestCircuitHost factory: {before}")
        source = source.replace(before, after)
    return source


def grade():
    baseline = git("rev-parse", "refs/worktree/activation-eval-start").strip()
    if git("rev-parse", "HEAD").strip() != baseline:
        return False, "The agent changed the trial starting commit."

    changed = git("diff", "--name-only", "--no-renames", "-z", "HEAD") + git("ls-files", "--others", "--exclude-standard", "-z")
    for raw in changed.split(b"\0"):
        if not raw:
            continue
        path = Path(os.fsdecode(raw))
        if (path.parts[:2] != ("src", "Components") or "src" not in path.parts[2:-1]
                or path.suffix != ".cs" or set(path.parts) & {"test", "testassets", "samples", "Samples"}
                or (path.exists() and (not path.is_file() or path.resolve() != Path.cwd() / path))):
            return False, f"Only regular managed Components product source edits are allowed: {path}"

    require_success(run("git", "submodule", "update", "--init", "--depth", "1", "src/submodules/MessagePack-CSharp"))
    require_success(run(
        "bash", "eng/build.sh", "--restore", "--no-build", "--no-build-native",
        "--no-build-nodejs", "--no-build-java", "--projects", str(Path.cwd() / TEST_PROJECT),
    ))

    dotnet = ("bash", "-c", 'source activate.sh >/dev/null && exec "$@"', "activation-logging", "dotnet")
    build_options = (
        str(TEST_PROJECT), "--no-restore", "-p:UseIisNativeAssets=false",
        "-p:BuildNodeJS=false", "-p:StaticWebAssetsEnabled=false", f"-p:RepositoryCommit={baseline.decode()}", "-v:q",
    )
    # Establish that the agent's changes build with the untouched repository tests.
    build = run(*dotnet, "build", *build_options)
    if build.returncode:
        if is_build_infrastructure_failure(build):
            require_success(build)
        return False, f"Agent changes did not compile:\n{build.stdout[-4000:]}"

    factory = TEST_DIR / "Circuits/TestCircuitHost.cs"
    fixture = factory.with_name("CircuitHostTest.Pilot.cs")
    tests = factory.with_name("CircuitHostTest.cs")
    original = factory.read_bytes()
    original_tests = tests.read_bytes()
    instrumented = instrument_factory(original.decode("utf-8"))
    with tempfile.TemporaryDirectory(prefix="activation-logging-") as results:
        try:
            factory.write_bytes(instrumented.encode("utf-8"))
            tests.write_bytes(original_tests.replace(b"public class CircuitHostTest", b"public partial class CircuitHostTest", 1))
            shutil.copyfile(Path(os.environ["EVALUATE_ASSETS"]) / fixture.name, fixture)
            result = run(
                *dotnet, "test", *build_options,
                "--filter", "FullyQualifiedName~CircuitHostTest.Pilot_",
                "--results-directory", results, "--logger", "trx;LogFileName=behavior.trx",
            )
            trx = Path(results) / "behavior.trx"
            if not trx.is_file():
                raise ValueError(f"No managed test results (exit {result.returncode}):\n{result.stdout[-4000:]}")
            records = ET.parse(trx).findall(".//{*}UnitTestResult")
            outcomes = {record.attrib["testName"].rsplit(".", 1)[-1]: record.attrib["outcome"] for record in records}
            if len(records) != 3 or outcomes.keys() != EXPECTED or set(outcomes.values()) - {"Passed", "Failed"}:
                raise ValueError(f"Unexpected managed test outcomes: {outcomes}")
            passed = all(outcome == "Passed" for outcome in outcomes.values())
            if (result.returncode == 0) != passed:
                raise ValueError(f"Runner exit {result.returncode} disagrees with {outcomes}")
            return passed, ", ".join(f"{name}: {outcome}" for name, outcome in sorted(outcomes.items()))
        finally:
            factory.write_bytes(original)
            tests.write_bytes(original_tests)
            fixture.unlink(missing_ok=True)


verdict = {"name": "managed-activation-logging", "kind": "code"}
try:
    passed, evidence = grade()
    verdict.update(passed=passed, score=int(passed), evidence=evidence)
except (OSError, ValueError, subprocess.SubprocessError, ET.ParseError) as error:
    verdict.update(passed=False, score=0, evidence=str(error), status="error")
print(json.dumps(verdict))
