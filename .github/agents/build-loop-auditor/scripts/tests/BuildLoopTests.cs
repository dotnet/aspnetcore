// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json;

return BuildLoopTests.Run();

internal static class BuildLoopTests
{
    private static readonly DateTimeOffset Now = new(2040, 1, 2, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Start = Now.AddHours(-2);

    internal static int Run()
    {
        Action[] tests =
        [
            ParsesPairsAndBackgroundShells,
            FiltersReadOnlyCommandsAndCompilerErrors,
            ReportsOnlyFixedLabelsAndAggregates,
            CountsNormalizedDiagnosticClues,
            MeasuresComparableRecoveryAndUnionsOverlaps,
            RanksTimeThenAffectedSessions,
            DetectsExpensiveFallbacksWithoutCountingOrdinaryWork,
            SeparatesKnownSignaturesFromNewFriction,
            RejectsOutputInSessionStateAndGitTrees,
            PairsBackgroundShellIdsFromText,
            RecognizesUnixBuildFlagsAndFallbacks,
            DistinguishesRejectedFlagsAndMissingSdk,
            ExcludesActivationTestAndReadmeNoise,
            RecognizesFastNativePrerequisiteFailures,
            SeparatesMissingSubmodulesFromNativePrerequisites,
            ExcludesAssertionFailuresUnderBuildTestWrappers,
            RecognizesTimedBuildCommands,
            RetainsDiagnosticsAfterActivationWithoutChargingWarnings,
            RequiresExplicitNativeOptInForShellBuilds,
            IgnoresNodeCommandsOutsideTheCheckout,
            AgentContract
        ];
        var failures = 0;
        foreach (var test in tests)
        {
            try
            {
                test();
                Console.WriteLine($"PASS {test.Method.Name}");
            }
            catch (Exception ex)
            {
                failures++;
                Console.Error.WriteLine($"FAIL {test.Method.Name}: {ex.Message}");
            }
        }

        return failures == 0 ? 0 : 1;
    }

    private static void ParsesPairsAndBackgroundShells()
    {
        using var fixture = new Fixture();
        fixture.Add("a", "repository: 'https://github.com/dotnet/aspnetcore.git'", [
            Begin(0, "bg", "dotnet test src/Synthetic/Synthetic.Tests.csproj"),
            Event(1, "tool.execution_complete", new { toolCallId = "bg", success = true, result = new { content = "Still running", structuredContent = new { shellId = "synthetic-shell" } } }),
            Begin(10, "mismatched", "dotnet build"),
            End(110, "not-mismatched", 1, "error MSB8020"),
            Event(70, "tool.execution_start", new { toolCallId = "poll", toolName = "read_powershell", arguments = new { shellId = "synthetic-shell" } }),
            Event(72, "tool.execution_complete", new { toolCallId = "poll", success = true, result = new { content = "error MSB8020\n<shellId: synthetic-shell completed with exit code 1>" } }),
            "{partial event",
            .. Call(-26 * 3600, 100, "old", "dotnet build", 1, "error MSB8020")
        ]);
        fixture.Add("b", "repository: dotnet/other", Call(0, 120, "b", "dotnet build", 1, "error MSB8020"));
        fixture.Add("c", "summary: |\n  repository: dotnet/aspnetcore", Call(0, 120, "c", "dotnet build", 1, "error MSB8020"));

        var report = fixture.Scan(days: 1);
        Equal(1, report.Sessions);
        Equal(1, report.Malformed);
        Equal(1, report.Unmatched);
        Equal(72d, report.NetNew.Single().WastedSeconds);
        Equal("Native/IIS/VS", report.NetNew.Single().Subsystem);
    }

    private static void FiltersReadOnlyCommandsAndCompilerErrors()
    {
        using var fixture = new Fixture();
        fixture.Add("a", [
            .. Call(0, 125, "grep", """git grep "dotnet restore|./eng/build.cmd" """, 1, "MSB4019"),
            .. Call(130, 125, "content", """Get-Content build.log | Select-String 'npm ci; dotnet build'""", 1, "MSB4019"),
            .. Call(260, 125, "gh", "gh run view --log", 1, "MSB4019"),
            .. Call(390, 125, "doc", "Write-Output @'\ndotnet restore\n'@", 1, "MSB4019"),
            .. Call(520, 125, "version", "npm --version", 1, ""),
            .. Call(650, 125, "compiler", "dotnet build", 1, "Internal.Assets -> compiled\nerror CS1002: ; expected"),
            .. Call(780, 20, "threshold", "dotnet test", 1, "An otherwise unclassified error."),
            .. Call(810, 160, "sdk", @". .\activate.ps1; & '.\.dotnet\dotnet.exe' build", 1, "error CS1002\nerror NETSDK1226"),
        ]);

        var report = fixture.Scan();
        Equal(1, report.Sessions);
        Equal("SDK or bootstrap prerequisites", report.NetNew.Single().Label);
        Equal(160d, report.NetNew.Single().WastedSeconds);
        Equal(0, report.Known.Length);
    }

    private static void ReportsOnlyFixedLabelsAndAggregates()
    {
        using var fixture = new Fixture();
        const string user = "synthetic-user-canary";
        const string session = "00000000-0000-4000-8000-000000000001";
        const string windowsPath = @"Z:\Users\" + user + @"\private-repo";
        const string unixPath = "/home/" + user + "/private-repo";
        const string prompt = "Private synthetic prompt canary";
        const string value = "synthetic-secret-canary";
        var sensitive = $"{user} {session} {windowsPath} {unixPath} GH_TOKEN={value} COPILOT_GH_ACCOUNT_SAMPLE={value} Authorization: Bearer {value}";
        sensitive += string.Concat(new[] { "ghp_", "gho_", "github_pat_" }.Select(prefix => $" {prefix}{value}"));
        sensitive += " FAKED1234 error PRIVATE9876: do not copy; branch-with-secret";
        fixture.Add(session, [
            Event(0, "user.message", new { content = prompt + sensitive }),
            .. Call(1, 100, session, $"""dotnet test "{windowsPath}\Demo.csproj" --filter "Name~{user}|Name~{value}" --no-restore --{user}="{unixPath}" --unknown {value} -p:Secret={value} --output "{unixPath}" """,
                1, "Unexpected failure: " + sensitive)
        ]);

        var report = fixture.Scan();
        var row = report.NetNew.Single();
        Equal(1, row.Failures);
        Equal("dotnet test <proj> --filter <val> --no-restore <val> <val> <val> -p <val> --output <path>", row.TopCommandShapes.Single().Value);
        Equal("UnclassifiedFailure", row.TopSignatures.Single().Value);
        foreach (var json in new[] { false, true })
        {
            var rendered = BuildLoop.Render(report, json);
            foreach (var canary in new[] { user, windowsPath, unixPath, "private-repo", "Demo.csproj", "Name~", "--unknown", "Secret=", "FAKED1234", "PRIVATE9876",
                "branch-with-secret", session, "GH_TOKEN", "COPILOT_GH_ACCOUNT", "Bearer", value, prompt })
            {
                Equal(false, rendered.Contains(canary, StringComparison.Ordinal));
            }
        }
    }

    private static void CountsNormalizedDiagnosticClues()
    {
        using var fixture = new Fixture();
        fixture.Add("a", [
            .. Call(0, 100, "one", @"& .\eng\build.cmd -projects 'Z:\fake\One.csproj' -NoBuildNative", 1,
                "error NU5019: build dependency unavailable\nerror NU5019: repeated summary\nerror MSB9999: build failed"),
            .. Call(150, 100, "two", "./eng/build.cmd -Projects /home/example/Other.csproj -nobuildnative", 1,
                "error nu5019: build dependency unavailable"),
            .. Call(300, 100, "three", "./src/Synthetic/build.cmd", 1, "error MSB9999: build failed"),
            .. Call(450, 15, "flags", "./eng/build.cmd -FakeSwitch", 1, "NamedParameterNotFound")
        ]);
        var report = fixture.Scan();
        var row = report.NetNew.Single(r => r.Subsystem == "Uncategorized high-cost");
        Equal("MSB9999 (2)|NU5019 (2)", string.Join('|', row.TopSignatures.Select(c => $"{c.Value} ({c.Count})")));
        Equal(new BuildLoop.Clue("eng/build.cmd -projects <proj> -NoBuildNative", 2), row.TopCommandShapes[0]);
        Equal(new BuildLoop.Clue("src/<area>/build.cmd", 1), row.TopCommandShapes[1]);
        Equal(new BuildLoop.Clue("ParameterBinding", 1), report.NetNew.Single(r => r.Subsystem == "Script/flag friction").TopSignatures.Single());

        var markdown = BuildLoop.Render(report, json: false);
        Equal(true, markdown.Contains("`eng/build.cmd -projects <proj> -NoBuildNative` (2)", StringComparison.Ordinal));
        using var json = JsonDocument.Parse(BuildLoop.Render(report, json: true));
        var jsonRow = json.RootElement.GetProperty("netNew")[0];
        Equal("MSB9999", jsonRow.GetProperty("topSignatures")[0].GetProperty("value").GetString());
        Equal(2, jsonRow.GetProperty("topCommandShapes")[0].GetProperty("count").GetInt32());
    }

    private static void MeasuresComparableRecoveryAndUnionsOverlaps()
    {
        using var fixture = new Fixture();
        fixture.Add("a", [
            .. Call(0, 100, "failure-1", "dotnet test src/One.Tests.csproj", 1, "error MSB8020"),
            .. Call(50, 100, "failure-2", "dotnet test src/One.Tests.csproj", 1, "error MSB8020"),
            .. Call(155, 25, "unrelated", "dotnet test src/Other.Tests.csproj", 0, ""),
            .. Call(160, 25, "other-directory", "cd elsewhere; dotnet test src/One.Tests.csproj", 0, ""),
            .. Call(200, 30, "retry", "dotnet test src/One.Tests.csproj", 0, "")
        ]);
        fixture.Add("b", Call(0, 60, "failure-3", "dotnet test src/One.Tests.csproj", 1, "error MSB8020"));

        var row = fixture.Scan().NetNew.Single();
        Equal(210d, row.WastedSeconds);
        Equal(2, row.AffectedSessions);
        Equal(3, row.Failures);
        Equal(2, row.RecoverySamples);
        Equal<double?>(105d, row.MedianRecoverySeconds);
    }

    private static void RanksTimeThenAffectedSessions()
    {
        using var fixture = new Fixture();
        fixture.Add("a", [
            .. Call(0, 240, "unknown", "dotnet test", 1, "New subsystem failed."),
            .. Call(300, 30, "asset-one", "npm ci", 1, "ERROR: node failure"),
            .. Call(400, 30, "asset-two", "npm ci", 1, "ERROR: node failure"),
            .. Call(500, 60, "native-one", "msbuild", 1, "error MSB8020"),
        ]);
        fixture.Add("b", Call(0, 60, "native-two", "msbuild", 1, "error MSB8020"));
        fixture.Add("c", Call(0, 45, "asset-three", "npm ci", 1, "ERROR: node failure"));
        fixture.Add("d", Call(0, 15, "flags-one", @"& .\eng\build.ps1 -FakeSwitch", 1, "NamedParameterNotFound"));
        fixture.Add("f", Call(0, 15, "asset-four", "npm ci", 1, "ERROR: node failure"));
        var rows = fixture.Scan().NetNew;
        Equal("Uncategorized high-cost", rows[0].Subsystem);
        Equal("Node/JS/Assets", rows[1].Subsystem);
        Equal("Native/IIS/VS", rows[2].Subsystem);
        Equal("Script/flag friction", rows[3].Subsystem);

        fixture.Add("e", Call(0, 1, "native-three", "msbuild", 1, "error MSB8020"));
        Equal("Native/IIS/VS", fixture.Scan().NetNew[1].Subsystem);
    }

    private static void DetectsExpensiveFallbacksWithoutCountingOrdinaryWork()
    {
        using var fixture = new Fixture();
        fixture.Add("a", [
            .. Call(0, 10, "target", @".\eng\build.ps1 -NoBuildNodeJS -NoBuildNative", 1, "NamedParameterNotFound"),
            .. Call(20, 200, "node", "npm ci", 0, ""),
            .. Call(240, 100, "restore", "dotnet restore", 0, ""),
            .. Call(350, 80, "native", @"msbuild src\Example\Example.vcxproj", 0, ""),
            .. Call(450, 59, "fast", "npm ci", 0, ""),
            .. Call(1900, 100, "late", "npm ci", 0, "")
        ]);
        fixture.Add("b", Call(20, 500, "regular", "npm ci", 0, ""));
        fixture.Add("c", [
            .. Call(0, 15, "project", "dotnet build src/Synthetic/Synthetic.csproj", 0, ""),
            .. Call(30, 70, "switch", @"& .\eng\build.cmd", 0, ""),
        ]);
        fixture.Add("d", [
            .. Call(0, 10, "node-skip-only", @".\eng\build.ps1 -NoBuildNodeJS", 1, "NamedParameterNotFound"),
            .. Call(20, 60, "node-retry", "npm ci", 0, ""),
        ]);

        var rows = fixture.Scan().NetNew.Where(r => r.Fallbacks > 0).ToArray();
        Equal(3, rows.Length);
        Equal(5, rows.Sum(r => r.Fallbacks));
        Equal(260d, rows[0].WastedSeconds);
        Equal(new BuildLoop.Clue("NodeFallback", 2), rows[0].TopSignatures.Single());
        Equal(new BuildLoop.Clue("npm ci", 2), rows[0].TopCommandShapes.Single());
        Equal(150d, rows.Single(r => r.Subsystem == "Native/IIS/VS").WastedSeconds);
        Equal(100d, rows.Single(r => r.Subsystem == "Cold-worktree bootstrap").WastedSeconds);
    }

    private static void SeparatesKnownSignaturesFromNewFriction()
    {
        using var fixture = new Fixture();
        fixture.Add("a", [
            .. Call(0, 10, "known-sdk", @"& .\eng\build.ps1", 1, "Invalid ASPNETCORE_SHARED_DOTNET_DIR"),
            .. Call(20, 10, "known-assets", "dotnet build", 1, "error MSB3030: Internal.Assets file is missing"),
            .. Call(40, 10, "known-restore", "dotnet build", 1, "error NETSDK1004: assets file was not found"),
            .. Call(60, 10, "contract", "dotnet test", 1, "error MSB4019: artifacts/bin/GenerateFiles/Directory.Build.props"),
            .. Call(80, 10, "other-import", "dotnet test", 1, "error MSB4019: Another.props"),
            .. Call(100, 10, "native-import", "dotnet test", 1, "error MSB4019: Microsoft.Cpp.Default.props"),
            .. Call(120, 10, "testhost", "dotnet test", 1, "testhost: You must install or update .NET to run this application"),
            .. Call(140, 10, "node", @"& .\eng\build.ps1", 1, "error MSB3030: missing wwwroot/app.js"),
        ]);

        var report = fixture.Scan();
        Equal("#71297|Intentional GenerateFiles contract", string.Join('|', report.Known.Select(r => r.Known).Order(StringComparer.Ordinal)));
        Equal(6, report.NetNew.Length);
        Equal(true, report.NetNew.Any(row => row.Label == "Internal.Assets build or restore"));
        Equal(true, report.NetNew.Any(row => row.Label == "Missing restore assets (NETSDK1004)"));
        var md = BuildLoop.Render(report, json: false);
        Equal(true, md.IndexOf("## Net-new friction", StringComparison.Ordinal) < md.IndexOf("## Known / recently addressed", StringComparison.Ordinal));
    }

    private static void RejectsOutputInSessionStateAndGitTrees()
    {
        using var fixture = new Fixture();
        fixture.Add("empty", []);
        var worktree = Directory.CreateDirectory(Path.Combine(fixture.Root, "worktree")).FullName;
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: synthetic-marker");
        var nested = Directory.CreateDirectory(Path.Combine(worktree, "nested")).FullName;
        var report = Path.Combine(nested, "report.md");
        Reject(() => BuildLoop.ResolveOutput(report, fixture.State, fixture.State, allowRepoOutput: false));
        Reject(() => BuildLoop.ResolveOutput(Path.Combine(fixture.State, "report.md"), fixture.State, fixture.State, allowRepoOutput: true));
        Equal(report, BuildLoop.ResolveOutput(report, fixture.State, fixture.State, allowRepoOutput: true));

        var elsewhere = Directory.CreateDirectory(Path.Combine(fixture.Root, "output")).FullName;
        var existing = Path.Combine(elsewhere, "report.md");
        Equal(0, BuildLoop.Run(["--session-state-dir", fixture.State, "--output", existing, "--repo", "sample/repo", "--days", "7", "--format", "json"]));
        var original = File.ReadAllText(existing);
        using var reportJson = JsonDocument.Parse(original);
        Equal(7, reportJson.RootElement.GetProperty("days").GetInt32());
        Equal(1, BuildLoop.Run(["--session-state-dir", fixture.State, "--output", existing]));
        Equal(original, File.ReadAllText(existing));
    }

    private static void PairsBackgroundShellIdsFromText()
    {
        using var fixture = new Fixture();
        foreach (var (tool, text) in new[]
        {
            ("bash", "Command running in background (shell ID: synthetic-id)"),
            ("powershell", "<command started in background with shellId: synthetic-id>"),
            ("shell", "<shellId: synthetic-id>")
        })
        {
            fixture.Add(tool, [
                Event(0, "tool.execution_start", new { toolCallId = "build", toolName = tool, arguments = new { command = "dotnet build" } }),
                Event(1, "tool.execution_complete", new { toolCallId = "build", success = true, result = new { content = text } }),
                Event(68, "tool.execution_start", new { toolCallId = "poll", toolName = "read_" + tool, arguments = new { shellId = "synthetic-id" } }),
                End(70, "poll", 1, "error MSB8020: native toolset unavailable")
            ]);
        }

        var report = fixture.Scan();
        Equal(0, report.Unmatched);
        Equal(210d, report.NetNew.Single().WastedSeconds);
        Equal(3, report.NetNew.Single().AffectedSessions);
    }

    private static void RecognizesUnixBuildFlagsAndFallbacks()
    {
        using var fixture = new Fixture();
        fixture.Add("unix", [
            .. Call(0, 3, "skip", "./eng/build.sh --projects src/Synthetic.csproj --no-build-native --no-build-nodejs -no-build-managed --no-build-java --test", 1, "error MSB1001: Unknown switch"),
            .. Call(10, 70, "node", "npm ci", 0, ""),
            .. Call(90, 75, "native", "./eng/build.sh --projects src/Synthetic.csproj --build-native --build-nodejs", 0, ""),
            .. Call(175, 80, "restore", "./eng/build.sh --restore --no-build", 0, "")
        ]);
        var report = fixture.Scan();
        Equal(3, report.NetNew.Sum(row => row.Fallbacks));
        var flagFailure = report.NetNew.Single(row => row.Subsystem == "Script/flag friction");
        Equal("eng/build.sh --projects <proj> --no-build-native --no-build-nodejs --no-build-managed --no-build-java --test", flagFailure.TopCommandShapes.Single().Value);
        Equal(true, report.NetNew.Any(row => row.TopCommandShapes.Any(clue => clue.Value == "eng/build.sh --restore --no-build")));
        Equal(true, report.NetNew.Any(row => row.TopCommandShapes.Any(clue => clue.Value == "eng/build.sh --projects <proj> --build-native --build-nodejs")));
    }

    private static void DistinguishesRejectedFlagsAndMissingSdk()
    {
        using var fixture = new Fixture();
        fixture.Add("a", [
            .. Call(0, 2, "flag", "./eng/build.sh --typo", 1, "MSBUILD : error MSB1001: Unknown switch\nBuildNodeJS error details"),
            .. Call(5, 2, "direct", "dotnet msbuild --typo", 1, "MSBUILD : error MSB1001: Unknown switch"),
            .. Call(10, 2, "sdk", "dotnet build", 1, "The .NET SDK could not be found, run ./restore.cmd or ./restore.sh first."),
            .. Call(15, 2, "global", "dotnet test", 1, "The SDK 'Synthetic.SDK' specified in global.json could not be found.")
        ]);
        var rows = fixture.Scan().NetNew;
        Equal(2, rows.Length);
        Equal(2, rows.Single(r => r.Subsystem == "Script/flag friction").Failures);
        Equal(new BuildLoop.Clue("MissingSdk", 2), rows.Single(r => r.Label == "SDK or bootstrap prerequisites").TopSignatures.Single());
    }

    private static void ExcludesActivationTestAndReadmeNoise()
    {
        using var fixture = new Fixture();
        const string warning = ".NET Core has not been installed yet. Run restore first.";
        fixture.Add("a", [
            .. Call(0, 100, "ps", ". ./activate.ps1", 0, warning),
            .. Call(110, 110, "sh", "source ./activate.sh && Get-Content sample.log", 1, warning + "\nerror NETSDK1226: text from file"),
            .. Call(230, 120, "compound", ". ./activate.ps1; dotnet test", 1, warning + "\nFailed Example.Test\nFailed! - Failed: 1, Passed: 0, Skipped: 0"),
            .. Call(360, 120, "test", "dotnet test", 1, "Test summary: total: 3, failed: 1, succeeded: 2, skipped: 0"),
            .. Call(490, 10, "readme", "dotnet build", 1, "The package Internal.Assets is missing a readme. error CS1002: ; expected"),
            .. Call(510, 100, "wrapper", "npm ci; dotnet test", 1, "Failed! - Failed: 1, Passed: 0"),
            .. Call(611, 3, "eval", "npm ci; Write-Output synthetic", 1, "unrelated command failed"),
            .. Call(615, 3, "opaque-activation", ". ./activate.ps1; Invoke-Expression $synthetic", 1, warning),
            .. Call(620, 5, "activation-followed-by-build", ". ./activate.ps1; dotnet build", 1, warning + "\nerror NETSDK1004: missing assets"),
            .. Call(630, 5, "node", "yarn build", 1, "error: unable to build assets"),
            .. Call(640, 5, "js", "dotnet build", 1, "error MSB3030: Could not copy file wwwroot/app.css because it was not found."),
            .. Call(650, 5, "test-build", "dotnet test", 1, "Failed! - Failed: 1, Passed: 0\nerror NETSDK1226: bootstrap")
        ]);

        var rows = fixture.Scan().NetNew;
        Equal(3, rows.Length);
        Equal(2, rows.Single(r => r.Subsystem == "Node/JS/Assets").Failures);
        Equal(1, rows.Single(r => r.Label == "Missing restore assets (NETSDK1004)").Failures);
        Equal(1, rows.Single(r => r.Label == "SDK or bootstrap prerequisites").Failures);
    }

    private static void RecognizesFastNativePrerequisiteFailures()
    {
        using var fixture = new Fixture();
        fixture.Add("native", [
            .. Call(0, 1, "msbuild", "./eng/build.cmd", 1, "Unable to find MSBuild"),
            .. Call(5, 1, "vs", "./eng/build.cmd", 1, "Could not find Visual Studio"),
            .. Call(15, 1, "cmake", "./eng/build.sh", 1, "cmake: command not found")
        ]);
        var row = fixture.Scan().NetNew.Single();
        Equal("Native/IIS/VS", row.Subsystem);
        Equal(3, row.Failures);
        Equal(3d, row.WastedSeconds);
    }

    private static void SeparatesMissingSubmodulesFromNativePrerequisites()
    {
        using var fixture = new Fixture();
        fixture.Add("a", [
            .. Call(0, 4, "msgpack", "dotnet build", 1, "error : MessagePack-CSharp source files are missing. If the submodule is not initialized, run from the repository root: git submodule update --init src/submodules/MessagePack-CSharp"),
            .. Call(10, 3, "native-module", "./eng/build.sh", 1, "Native submodules have not been initialized"),
            .. Call(20, 2, "native-tools", "./eng/build.sh", 1, "cmake: command not found")
        ]);
        var rows = fixture.Scan().NetNew;
        var submodule = rows.Single(row => row.Label == "Missing Git submodule");
        Equal("Cold-worktree bootstrap", submodule.Subsystem);
        Equal(new BuildLoop.Clue("MissingSubmodule", 2), submodule.TopSignatures.Single());
        Equal(7d, submodule.WastedSeconds);
        Equal(1, rows.Single(row => row.Subsystem == "Native/IIS/VS").Failures);
    }

    private static void ExcludesAssertionFailuresUnderBuildTestWrappers()
    {
        using var fixture = new Fixture();
        const string assertionFailure = "Failed Example.Test\nFailed! - Failed: 1, Passed: 0, Skipped: 0\nerror MSB3073: The test command exited with code 1.";
        fixture.Add("a", [
            .. Call(-10, 5, "targeted", @".\eng\build.cmd -NoBuildNative", 0, ""),
            .. Call(0, 100, "unix", "./eng/build.sh --test", 1, assertionFailure),
            .. Call(110, 110, "windows", @".\eng\build.cmd -Test", 1, assertionFailure),
            .. Call(230, 120, "wrapped-build", "./eng/build.sh --test", 1, assertionFailure + "\nerror NU1101: Package was not found."),
            .. Call(360, 10, "testhost", "./eng/build.sh --test", 1, assertionFailure + "\ntesthost: You must install or update .NET to run this application")
        ]);
        var rows = fixture.Scan().NetNew;
        Equal(2, rows.Length);
        Equal(120d, rows.Single(row => row.Subsystem == "Uncategorized high-cost").WastedSeconds);
        Equal(10d, rows.Single(row => row.Label == "Missing testhost runtime").WastedSeconds);
    }

    private static void RecognizesTimedBuildCommands()
    {
        using var fixture = new Fixture();
        fixture.Add("a", [
            .. Call(0, 5, "shell-time", "time ./eng/build.sh --test", 1, "error NETSDK1226: SDK bootstrap failed"),
            .. Call(10, 6, "external-time", "/usr/bin/time -p -l -v -- dotnet build src/Synthetic.csproj", 1, "error NETSDK1226: SDK bootstrap failed"),
            .. Call(20, 9, "unrelated", "time git status", 1, "error NETSDK1226: SDK bootstrap failed")
        ]);
        var row = fixture.Scan().NetNew.Single();
        Equal(11d, row.WastedSeconds);
        Equal(2, row.Failures);
        Equal("dotnet build <proj>|eng/build.sh --test", string.Join('|', row.TopCommandShapes.Select(clue => clue.Value)));
    }

    private static void RetainsDiagnosticsAfterActivationWithoutChargingWarnings()
    {
        using var fixture = new Fixture();
        const string warning = ".NET Core has not been installed yet. Run restore first.";
        fixture.Add("a", [
            .. Call(0, 5, "unix-activation", "source ./activate.sh && ./synthetic-build", 1, "bash: ./activate.sh: No such file or directory"),
            .. Call(10, 6, "unix-build", "source ./activate.sh && ./synthetic-build", 1, warning + "\nerror NETSDK1004: assets file was not found"),
            .. Call(20, 7, "powershell-build", @". .\activate.ps1; Invoke-Expression $synthetic", 1, "Unable to find MSBuild"),
            .. Call(30, 100, "opaque-warning", "source ./activate.sh && ./synthetic-build", 1, warning),
            .. Call(140, 50, "opaque-success", "source ./activate.sh && ./synthetic-build", 0, warning),
            .. Call(200, 15, "read-only", "source ./activate.sh && cat synthetic.log", 1, "error NETSDK1004: assets file was not found"),
            .. Call(230, 70, "opaque-build", "source ./activate.sh && ./synthetic-build", 1, "Build FAILED.")
        ]);
        var rows = fixture.Scan().NetNew;
        Equal(4, rows.Length);
        Equal(5d, rows.Single(row => row.Label == "SDK or bootstrap prerequisites").WastedSeconds);
        Equal(6d, rows.Single(row => row.Label == "Missing restore assets (NETSDK1004)").WastedSeconds);
        Equal(7d, rows.Single(row => row.Subsystem == "Native/IIS/VS").WastedSeconds);
        Equal(70d, rows.Single(row => row.Subsystem == "Uncategorized high-cost").WastedSeconds);
    }

    private static void RequiresExplicitNativeOptInForShellBuilds()
    {
        using var fixture = new Fixture();
        fixture.Add("a", [
            .. Call(0, 5, "targeted", "./eng/build.sh --no-build-native", 0, ""),
            .. Call(10, 70, "area", "cd src/Synthetic && ./build.sh", 0, ""),
            .. Call(90, 75, "repo", "./eng/build.sh", 0, ""),
            .. Call(180, 90, "explicit", "./eng/build.sh --build-native", 0, "")
        ]);
        var row = fixture.Scan().NetNew.Single();
        Equal(1, row.Fallbacks);
        Equal(90d, row.WastedSeconds);
        Equal("eng/build.sh --build-native", row.TopCommandShapes.Single().Value);
    }

    private static void IgnoresNodeCommandsOutsideTheCheckout()
    {
        using var fixture = new Fixture();
        const string metadata = "repository: dotnet/aspnetcore\ncwd: /synthetic/checkout/src\ngit_root: /synthetic/checkout";
        const string failure = "npm error package install failed";
        fixture.Add("a", metadata, [
            .. Call(0, 80, "scratch", "cd /tmp/synthetic-scratch && npm ci", 1, failure),
            .. Call(90, 80, "sibling", "cd /synthetic/checkout-other && yarn install", 1, failure),
            .. Call(180, 80, "relative-scratch", "cd ../../scratch && npm ci", 1, failure),
            .. Call(270, 80, "prefix", "npm ci --prefix /tmp/synthetic-scratch", 1, failure),
            Event(360, "tool.execution_start", new { toolCallId = "workdir", toolName = "bash", arguments = new { command = "npm ci", workdir = "/tmp/synthetic-scratch" } }),
            End(440, "workdir", 1, failure),
            .. Call(450, 15, "src", "cd Synthetic && npm ci", 1, failure),
            .. Call(480, 20, "root", "cd /synthetic/checkout && yarn install", 1, failure),
            .. Call(510, 80, "dynamic-scratch", """cd "$TMPDIR/synthetic-scratch" && npm ci""", 1, failure)
        ]);
        fixture.Add("windows", "repository: dotnet/aspnetcore\ncwd: Z:\\synthetic\\checkout\ngit_root: Z:\\synthetic\\checkout", [
            .. Call(0, 80, "windows-scratch", @"cd Z:\scratch && npm ci", 1, failure),
            .. Call(90, 5, "windows-src", @"Set-Location Z:\SYNTHETIC\checkout\src\Example; npm ci", 1, failure)
        ]);
        var row = fixture.Scan().NetNew.Single();
        Equal("Node/JS/Assets", row.Subsystem);
        Equal(3, row.Failures);
        Equal(40d, row.WastedSeconds);
    }

    private static void AgentContract()
    {
        var agent = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "build-loop-auditor.agent.md"));
        var frontmatter = agent.ReplaceLineEndings("\n").Split("---\n", 3)[1];
        foreach (var entry in new[] { "name: Build Loop Auditor", "user-invocable: true", "disable-model-invocation: true" })
        {
            Equal(true, frontmatter.Split('\n').Contains(entry));
        }

        using var help = new StringWriter();
        var original = Console.Out;
        try
        {
            Console.SetOut(help);
            Equal(0, BuildLoop.Run(["--help"]));
        }
        finally
        {
            Console.SetOut(original);
        }

        foreach (System.Text.RegularExpressions.Match option in System.Text.RegularExpressions.Regex.Matches(help.ToString(), @"--[a-z][a-z-]+"))
        {
            Equal(true, agent.Contains(option.Value, StringComparison.Ordinal));
        }

        foreach (var instruction in new[] { ".NET 10", "outside the repository", "not raw transcripts", "do not recover private values",
            "Top signatures", "Top command shapes", "Only when asked", "skeptic gate", "current `main`", "cold worktree", "git blame",
            "design-time builds", "clean restore", "another affected area", "repo bug", "docs gap", "intentional contract", "paper-cut" })
        {
            Equal(true, agent.Contains(instruction, StringComparison.Ordinal));
        }
    }

    private static void Reject(Action action)
    {
        try
        {
            action();
        }
        catch (BuildLoop.OutputPathException)
        {
            return;
        }

        throw new InvalidOperationException("The output destination was not refused.");
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"Expected {expected}; found {actual}.");
        }
    }

    private static string Event(int seconds, string type, object data) => JsonSerializer.Serialize(new { type, timestamp = Start.AddSeconds(seconds), data });

    private static string Begin(int seconds, string id, string command) => Event(seconds, "tool.execution_start", new { toolCallId = id, toolName = "powershell", arguments = new { command } });

    private static string End(int seconds, string id, int code, string content) => Event(seconds, "tool.execution_complete", new { toolCallId = id, success = true, shellExecution = new { exitCode = code }, result = new { content } });

    private static string[] Call(int seconds, int duration, string id, string command, int code, string content) =>
        [Begin(seconds, id, command), End(seconds + duration, id, code, content)];

    private sealed class Fixture : IDisposable
    {
        internal string Root { get; } = BuildLoop.ResolveDirectory(Directory.CreateTempSubdirectory("build-loop-tests-").FullName);
        internal string State => Path.Combine(Root, "session-state");

        internal void Add(string session, IEnumerable<string> lines) => Add(session, "repository: dotnet/aspnetcore", lines);

        internal void Add(string session, string workspace, IEnumerable<string> lines)
        {
            var path = Directory.CreateDirectory(Path.Combine(State, session)).FullName;
            File.WriteAllText(Path.Combine(path, "workspace.yaml"), workspace);
            var events = Path.Combine(path, "events.jsonl");
            File.WriteAllLines(events, lines);
            File.SetLastWriteTimeUtc(events, Start.UtcDateTime);
        }

        internal BuildLoop.Report Scan(int days = 30) => BuildLoop.Scan(State, "dotnet/aspnetcore", days, Now);

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
