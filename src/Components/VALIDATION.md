# Components validation and E2E recipes

## Behavioral investigations and reviews

- Create or identify a scenario at the smallest faithful validation boundary.
- Before treating a combination of behaviors as a product defect, determine when each feature was introduced and identify any relevant compatibility switches. Use authoritative sources to verify that the configured switch values support the newer feature; compatibility switches preserve older behavior but do not guarantee that newer features work with that behavior. If support is unclear, report the uncertainty and escalate it. Report confirmed unsupported combinations explicitly instead of proposing product changes to make them work.
- Faithful validation includes the component, service, runtime, or browser mechanism that owns or produces each disputed precondition and observes the claimed material effect at the appropriate boundary.
- Before making an actionable finding that depends on DOM measurement, browser observers, resize, navigation, browser event ordering, or JS interop, validate the real producer path in a browser with Playwright when feasible.
- For decisive claims about native browser lifecycle or state behavior, use authoritative documentation and a minimal browser probe. Treat synthesized search results as leads, not evidence.
- Any test establishes only the downstream response, not producer reachability, if it directly injects callbacks or events or otherwise bypasses the owning producer. An isolated test can provide faithful evidence when it exercises the real producer.
- Treat faithful non-reproduction as evidence only for the exercised conditions. A single pass does not disprove race-, timing-, load-, browser-, or platform-dependent reachability; narrow the claim to the conditions and evidence it supports. Withdraw only when faithful evidence contradicts the claimed trigger or material effect and no supported materially different condition remains.
- Do not require E2E to validate a finding when its disputed preconditions and material effects are fully established at a lower faithful boundary. For shipped implementation work, select the smallest faithful permanent test surface under [Permanent regression test boundary](AGENTS.md#permanent-regression-test-boundary); a focused unit or module test that owns the final observable satisfies that requirement and does not also require E2E.

## Implementation work

- For a behavioral fix, reproduce the problem at the faithful boundary before attempting the fix. If faithful validation is impractical, state the observed boundary and limitation and do not call the behavioral claim verified.
- Research the problem area using the microsoft docs, existing code, git history, and logging on the sample project.
  - Components and template files move. Resolve historical paths with `git log --follow --name-status` or `git ls-tree` before using `git show <commit>:<path>`.
- First add the reproduction or feature scenario to the [sample project](#sample-projects) that matches the required render mode. Implement the actual fix or feature in product code, not in the sample.
- Build the sample and exercise the new feature, or reproduce the behavioral failure, interactively in a real browser using Playwright.
- For a browser regression or reproduced browser failure, reduce the reproduction to the smallest temporary JavaScript diagnostic probe and assertion that observes the same failure in that page. Keep the probe outside the production change; it is not permanent Jest or `.test.ts` coverage.
- For that regression, repeat the unchanged browser scenario and probe a recorded, bounded number of times. Ten runs is a reasonable default confidence sample when repository evidence does not suggest another count, not proof across environments. Treat the issue as deterministic only when every run fails the same assertion for the same reason.
- If the result is not deterministic, investigate the owning producer and timing before selecting permanent coverage. Use a faithful lower-boundary test when that boundary owns the final observable, or add an explicit test-controlled gate when managed timing must be controlled. Do not stabilize a regression assertion with an arbitrary fixed sleep.
- Once the fix or feature is validated in the sample, select its permanent test surface using the [permanent regression test boundary](AGENTS.md#permanent-regression-test-boundary).
  - For browser-owned behavior, translate the validated browser scenario and final observable into the real-browser suite selected by that boundary; for a regression, preserve the diagnostic assertion.
  - If an E2E test is failing, [run the test server manually](#running-e2e-tests-manually) and navigate to the scenario in a browser.
- Only after the selected permanent tests are passing, remove any temporary JavaScript probe and the sample code you added in the Samples projects.
  - Remove only the reproduction changes from the specific sample files you edited, and delete only the temporary files you created for it. Preserve unrelated edits, including those in the same files, and unrelated untracked files.

## Sample projects

The `src/Components/Samples` folder contains canonical Blazor Web App samples, and `src/Components/WebAssembly/Samples` contains a standalone WebAssembly sample, that you can use for developing and testing features. All are generated from the `dotnet new blazor`/`blazorwasm` templates with `Auto` interactivity and adapted to reference the in-tree framework:

- **BlazorWebAppGlobal** (+ **.Client**) - A Blazor Web App with **global** interactivity (`@rendermode="InteractiveAuto"` on `Routes`/`HeadOutlet` in `App.razor`). Change that one value to `InteractiveServer`/`InteractiveWebAssembly` to test the whole app on a single platform.
- **BlazorWebAppPerPage** (+ **.Client**) - A Blazor Web App with **per-page** interactivity. Apply `@rendermode` per page/component (`InteractiveServer`/`InteractiveWebAssembly`/`InteractiveAuto`), mix modes, or omit it for static SSR.
- **BlazorWebAssemblyStandalone** - A standalone Blazor WebAssembly app (no server host), under `src/Components/WebAssembly/Samples`.

Together these cover every interactivity platform (Server/WebAssembly/Auto/None) and location (Global/Per-page) by editing a single `@rendermode` rather than restructuring.

Before expanding validation across this full matrix, state the render modes and lifecycle boundaries the task requires. Evaluate that requested matrix first, and report broader compatibility separately rather than silently redefining the task.

### Debugging samples

- If something isn't working as expected, increase the logging level in the sample for `Microsoft.AspNetCore.Components` to `Debug` to see detailed logs.
- Check browser console logs using Playwright's `browser_console_messages`.
- Use Microsoft documentation to learn more about troubleshooting Blazor applications.
- You can also increase the log level for JavaScript console output.

## Selenium E2E

### E2E Testing Structure

Components E2E tests use xUnit and Selenium and live in `src/Components/test/E2ETest`. Their applications come from established `testassets` and `benchmarkapps` locations across Components, and `Components.TestServer` launches the scenario-specific servers. Reuse those applications and avoid adding new startup files unless strictly necessary.

Do not use `Microsoft.AspNetCore.Components.Testing` unless the request explicitly targets that project or asks to use it.

### Running E2E Tests Manually

1. **Build the tests**: Follow the [E2E build command](#running-e2e-tests) to build the E2E test project and its dependencies.
2. **Start Components.TestServer**:
   ```bash
   cd src\Components\test\testassets\Components.TestServer
   dotnet run --project Components.TestServer.csproj -p:UseIisNativeAssets=false
   ```
3. **Navigate to the test server** - The main server runs on `http://127.0.0.1:5019/subdir`
4. **Select a test scenario** - The main page shows a dropdown with all available test components
5. **Reproduce the scenario** to verify it works the same way as in the sample

Note: There are also other server instances launched for different test configurations (authentication, CORS, prerendering, etc.). These are listed in the "scenarios" table on the main page.

### Understanding Logging Configuration

#### Server-side (.NET) Logging

The server uses `Microsoft.Extensions.Logging.Testing.TestSink` for capturing logs. Log configuration is in `Program.cs`:

```csharp
.ConfigureLogging((ctx, lb) =>
{
    TestSink sink = new TestSink();
    lb.AddProvider(new TestLoggerProvider(sink));
    lb.Services.Add(ServiceDescriptor.Singleton(sink));
})
```

#### Client-side (Blazor WebAssembly) Logging

Logs appear in the browser console. Log levels:
- Logs with `warn:` prefix are Warning level
- Logs with `info:` prefix are Information level
- Logs with `fail:` prefix are Error level

The Blazor WebAssembly log level can be configured at startup:

```javascript
Blazor.start({
    logLevel: 1 // LogLevel.Debug
});
```

LogLevel values: Trace=0, Debug=1, Information=2, Warning=3, Error=4, Critical=5

For Server-side Blazor (SignalR):
```javascript
Blazor.start({
    circuit: {
        configureSignalR: builder => {
            builder.configureLogging("debug") // LogLevel.Debug
        }
    }
});
```

#### Viewing Logs in Playwright

Use `browser_console_messages` to see JavaScript console output including .NET logs routed to the console.

### Creating E2E Tests

The Selenium E2E tests are located in `src/Components/test/E2ETest`.

1. First, check if there are already E2E tests for the component/feature area you're working on
2. Try to add an additional test to existing test files when possible
3. When adding test coverage, prefer extending existing test components and assets over creating a set of new ones if it doesn't complicate the existing ones excessively. This reduces test infrastructure complexity and keeps related scenarios together.
4. Regression tests for lifecycle-sensitive behavior must exercise the render boundary that owns the relevant DOM. A page-level render mode can leave the surrounding layout static, so verify that the DOM under test is actually hydrated or replaced.
5. When the behavior under test is owned by generated template content, prefer extending the existing browser tests in `src/ProjectTemplates/test/Templates.Blazor.Tests` over duplicating the scenario in Components E2E.

For telemetry or distributed-state behavior, assert the real consumer-visible output rather than only an internal component probe. Capture exported activities, metrics, or state; correlate the scenario with a unique test ID and expose a test endpoint when needed; and assert operation names, tags, links, and platform-specific metadata relevant to the contract.

### Running E2E Tests

Playwright MCP is used for manual interactive validation of Components samples, not as this
suite's E2E framework. Adding another Components E2E framework requires agreement from
Components maintainers.

From the repository root, initialize submodules with `git submodule update --init --recursive`, then use the restore and SDK activation commands under [Initial Setup](BUILD.md#1-initial-setup---check-for-first-build) and [check that JavaScript assets are fresh](BUILD.md#2-check-that-javascript-assets-are-fresh). Run the repository restore before using the `--no-restore` build below. For this workflow, a successful Components build (`src/Components/build.cmd` on Windows or `./src/Components/build.sh` on Linux and macOS) satisfies the initial-build requirement; skip the full repository build and sentinel steps in Initial Setup. Do not run the README's `git clean -xdff` if you have an in-progress reproduction or other untracked work. Then build the test project and its dependencies:

```bash
# Build the E2E test project and its dependencies
dotnet build src/Components/test/E2ETest/Microsoft.AspNetCore.Components.E2ETests.csproj --no-restore -v:q -p:UseIisNativeAssets=false

# After the build succeeds, run a specific test
dotnet test src/Components/test/E2ETest/Microsoft.AspNetCore.Components.E2ETests.csproj --no-build --filter "FullyQualifiedName~TestName"
```

`-p:UseIisNativeAssets=false` is required here: the E2E project transitively references IIS projects that otherwise fail because ANCM has not been built. If this build instead fails on MessagePack types, check submodule initialization in the [initial setup](BUILD.md#1-initial-setup---check-for-first-build).

For the first E2E run in a fresh worktree, or after relevant build, configuration, or output changes, run the dependency-aware build above. Do not use `--no-dependencies` to prepare E2E tests when referenced test-app outputs may be stale or missing. It may copy existing dependency outputs, but it does not rebuild referenced projects or apps. After the build succeeds, `--no-build` is the supported fast loop for repeated targeted tests while those inputs remain unchanged.

**Important**: Never run all E2E tests locally as that is extremely costly. Full test runs should only happen on CI machines.

If a test is failing, it's best to run the server manually and navigate to the test to investigate. The test output won't be very useful for debugging.

## Running Native AOT E2E Tests

Complete steps 1 and 2 of the [efficient build strategy](BUILD.md#efficient-build-strategy) first. `NativeAotTestApp.E2E.Tests` is a Microsoft.Testing.Platform executable, so run only the targeted test through `dotnet run`, not `dotnet test`:

```bash
dotnet run --project src/Components/Testing/testassets/NativeAotTestApp.E2E.Tests/NativeAotTestApp.E2E.Tests.csproj -p:UseIisNativeAssets=false -- --filter "FullyQualifiedName~TestName"
```

This single-line form works in PowerShell, bash, and zsh; `dotnet` accepts `/` path separators on Windows.
