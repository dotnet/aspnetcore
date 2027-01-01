# Components E2E tests (Components.Testing)

Playwright-based end-to-end tests for Blazor that use `Microsoft.AspNetCore.Components.Testing`. Tests are being migrated here from the Selenium suite in `src/Components/test/E2ETest` (see [#70051](https://github.com/dotnet/aspnetcore/issues/70051)). This suite doesn't share test apps with the Selenium suite.

## Layout

| Project | Purpose |
|---|---|
| `Microsoft.AspNetCore.Components.E2E.Next.Tests` | The tests |
| `testassets/BlazorE2E.Scenarios` | Razor class library with the test scenarios, their routes, and the shared layout. All hosts render these components. |
| `testassets/BlazorE2E.WebApp` (+ `.Client`) | Blazor Web App host. Its render mode, interactivity location, and prerendering come from the `E2EApp:*` configuration values. |
| `testassets/BlazorE2E.StandaloneApp` | Standalone Blazor WebAssembly app |
| `testassets/BlazorE2E.StandaloneHost` | Serves the standalone app as static files. It signs users in with a cookie and gives the app the user (`api/user`), like an ASP.NET Core app that hosts a WebAssembly app. |
| `testassets/BlazorE2E.WebViewHost` | Blazor Hybrid host. A browser page stands in for the native web view: each page gets its own `WebViewManager`, which serves the app's files and exchanges messages with `blazor.webview.js` over a WebSocket. It covers the WebView renderer, IPC, JS interop, and navigation in this repo, but not the native WinForms, WPF, or MAUI controls, which live in dotnet/maui. |
| `testassets/BlazorE2E.NotFoundApp` | Statically rendered Blazor Web App whose handling of "not found" each `NotFoundTest` case chooses (`NotFound:*` configuration). |
| `testassets/BlazorE2E.ApiServer` | API on another origin, with CORS and a SignalR hub, for the HTTP and SignalR client scenarios. Also the weather API and the OpenTelemetry collector of `GatewayTelemetryTest`: it logs each export. |
| `testassets/BlazorE2E.GatewayHost` (+ `BlazorE2E.GatewayClient`) | The Blazor gateway, compiled from this repo's sources, serving a standalone app with the WebAssembly service defaults of the template (OpenTelemetry, service discovery). The tests configure the client's configuration and the reverse proxy routes, as Aspire does. |
| `testassets/BlazorE2E.ClassicHost` (+ `.Client`, `.PathBaseClient`) | The hosting models before .NET 8, at fixed paths: Razor pages that render components with the component tag helper and `<persist-component-state />`, interactive with Blazor Server (`blazor.server.js`) or WebAssembly, and WebAssembly apps hosted with `UseBlazorFrameworkFiles` and `MapFallbackToFile` at `/`, at `/app` (the second client), and in a pipeline branch for `/subdir`. Its root app's `custom-boot-resources.html` loads the boot resources itself (`BootResourceCachingTest`). |
| `testassets/BlazorE2E.RemoteAuthApp` (+ `.Client`) | A Blazor Web App whose WebAssembly components sign in with OIDC, a fake identity provider for them, and a page that initializes MSAL (`RemoteAuthenticationTest`). |
| `testassets/BlazorE2E.BenchmarkHost` | Serves the WebAssembly benchmark app (`src/Components/benchmarkapps/Wasm.Performance/TestApp`) as static files (`PerformanceTest`). |
| `testassets/BlazorE2E.RouterLibrary`, `BlazorE2E.OtherLibrary` | Class libraries with a page each: one in the router's additional assemblies, one that the router doesn't search (`RoutingTest`). |
| `testassets/BlazorE2E.LazyLibrary` | A class library with a page, which the standalone app loads lazily (`WebAssemblyLazyLoadTest`). |
| `testassets/Shared` | Code that every host app compiles in, such as the endpoints that report the app options a test declared. |
| `testassets/BlazorE2E.Matrix.Tasks` | The MSBuild task that generates the [test matrix](#test-matrix) from the test assembly |

The host apps set `IsE2EHostApp`, which makes them reference every project of the shared framework (`Directory.Build.targets`), so they run on the ASP.NET Core that this repo builds. The shared framework that comes with the SDK doesn't contain the repo's changes.

Keep the set of apps small, and don't turn an app into another app at run time:

- The run's configuration chooses the hosting model and the render mode (see [Test configurations](#test-configurations)).
- Per-test configuration sets real framework options, as an app would: circuit, form mapping, endpoint, and browser options.
- A structural variant that several tests need, such as another role, root component, router, or middleware, gets an app of its own or a fixed path in an app. A variant that one test needs may stay a configuration switch.
- Browser behavior that only some pages need is an opt-in of the scenarios' JavaScript initializer (see [Adding a scenario](#adding-a-scenario)).

## Test configurations

Each test run targets one configuration, set with environment variables. Tests don't subclass per configuration.

| Variable | Values | Applies to |
|---|---|---|
| `E2E_HOSTING_MODEL` | `WebApp` (default), `StandaloneWebAssembly`, `WebView` | All runs |
| `E2E_RENDER_MODE` | `Static`, `Server` (default), `WebAssembly`, `Auto` | Blazor Web App |
| `E2E_INTERACTIVITY` | `Global` (default), `PerPage` | Interactive Blazor Web App |
| `E2E_PRERENDER` | `true` (default), `false` | Interactive Blazor Web App |
| `E2E_AUTO_VISIT` | `FirstVisit` (default), `ReturningVisit` | `Auto` render mode |

Setting a variable that doesn't apply to the rest of the configuration fails the run, so differently configured runs never test the same thing. All valid combinations make 19 configurations: `Static`; `Server` and `WebAssembly` with each interactivity and prerendering option (8); `Auto` with each visit, interactivity, and prerendering option (8); `StandaloneWebAssembly`; and `WebView`.

- `PerPage` renders the router and layout statically and makes each scenario page interactive, like a Blazor Web App created with per-page interactivity.
- `E2E_AUTO_VISIT` sets what each test's browser remembers from earlier visits, which decides whether `Auto` renders with Server (`FirstVisit`) or WebAssembly (`ReturningVisit`). It uses the suite's `PrepareAutoRenderModeVisitAsync`.

Tests declare what they need instead of listing configurations:

- `[RequiresInteractivity]` skips the test when the app is static.
- `[RequiresServerSideRendering]` skips the test unless the server renders the page's HTML, with static rendering or prerendering.
- `[RequiresMixedRenderModes]` runs the test only with `E2E_RENDER_MODE=Auto` and default options for the rest. These tests put components with their own render modes on statically rendered pages (`[ExcludeFromInteractiveRouting]`), for example to test how `Auto` chooses between Server and WebAssembly, so the other options don't affect them. The tests of `BlazorE2E.ClassicHost`, `BlazorE2E.RemoteAuthApp`, and `BlazorE2E.BenchmarkHost` use it too: they don't depend on the run's configuration.
- `[RequiresStaticRendering]` runs the test only with `E2E_RENDER_MODE=Static`, for what only static server-side rendering does, such as handling form posts and redirections on the server.
- `[RequiresCircuit]` runs the test only when the scenario pages run interactively on the server: with `Server`, or with `Auto` on a first visit.
- `[RequiresWebAssembly]` runs the test only when the scenario pages run on WebAssembly: with `WebAssembly`, with `Auto` on a returning visit, and in the standalone app.
- `[RequiresStandaloneWebAssembly]` runs the test only with `E2E_HOSTING_MODEL=StandaloneWebAssembly`, for tests of how standalone apps are hosted that don't depend on the rest of the configuration, such as the gateway's tests.
- `[RequiresTestSignIn]` runs the test only when a server authenticates the browser's requests, so the test can sign in (see [App options](#app-options)): in the Blazor Web App and the standalone app, not in the WebView app.
- `[RequiresGlobalInteractivity]` runs the test only when the whole app is interactive, including its root components such as `HeadOutlet`: with `Global` interactivity, and in the standalone and WebView apps. With `PerPage`, the host renders `HeadOutlet` statically, so the pages can't change the document's head once they're interactive.
- `[ExcludesPerPageInteractivity]` skips the test with `PerPage` interactivity in the Blazor Web App. Static rendering, global interactivity, and the standalone and WebView apps run it. `RoutingTest` uses it: per-page routing coverage is deferred.
- `[RequiresPublishedRelease]` runs the test only when the apps run published in Release (see [Published apps](#published-apps)), for what the trimmer does to WebAssembly.

## Test matrix

CI doesn't run every test in every configuration. By default, a test runs once per renderer and hosting model: in `Static`, `Server-Global-Prerender`, `StandaloneWebAssembly`, and `WebView`. WebAssembly is the exception: a test runs it in `StandaloneWebAssembly` when its conditions allow that, and `WebAssembly-Global-Prerender` runs only the tests that declare a dimension, because WebAssembly tests are expensive. `Server-Global-NoPrerender` also runs every test (`[E2EConfiguration(RunsAllTests = true)]`): Server tests are cheap, and it keeps the coverage of Server without prerendering that the Selenium suite had, as `StandaloneWebAssembly` does for WebAssembly. The other configurations change dimensions of the Blazor Web App from these defaults, and each runs only the tests that depend on every dimension that it changes:

| Dimension | Changed by |
|---|---|
| `Interactivity` | `E2E_INTERACTIVITY=PerPage` |
| `Prerendering` | `E2E_PRERENDER=false` |
| `AutoRenderMode` | `E2E_RENDER_MODE=Auto` |
| `WebAssemblyHosting` | `E2E_RENDER_MODE=WebAssembly` in the Blazor Web App (`WebAssembly-Global-Prerender`), which also runs the tests that declare another dimension |

A test declares the dimensions that its behavior depends on with `[DependsOnConfiguration]`, on the class or the method. For example, `WebAssembly-PerPage-NoPrerender` runs `PrerenderingTest`, which has:

```csharp
[DependsOnConfiguration(ConfigurationDimensions.Interactivity | ConfigurationDimensions.Prerendering)]
```

Declare a dimension when the test checks something that differs with it, such as how a page becomes interactive, the HTML that prerendering produces, or which renderer `Auto` chooses. Dimensions widen where a test runs, and its conditions (`[Requires...]`) still narrow it. So a test with `[RequiresMixedRenderModes]` needs `[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]` on the same class or method, because it runs only in `Auto-FirstVisit-Global-Prerender`. The build fails with `E2EMATRIX001` for a test that runs in no configuration.

Declare `WebAssemblyHosting` when the test depends on WebAssembly running in a Blazor Web App, or when its conditions rule out the standalone app, as with `[RequiresServerSideRendering]`. The build fails with `E2EMATRIX003` for a test that its conditions allow on WebAssembly but that runs WebAssembly in no configuration.

`[DependsOnConfiguration]` is a test category for each dimension, such as `DependsOnConfiguration.Prerendering`, so a configuration selects its tests with a test filter: `TestCategory=DependsOnConfiguration.Interactivity&TestCategory=DependsOnConfiguration.Prerendering`. `WebAssembly-Global-Prerender` selects the tests with any of the categories.

`Infrastructure/TestMatrix.cs` declares the configurations with `[assembly: E2EConfiguration]`. After the build, `GenerateE2EMatrix` (`testassets/BlazorE2E.Matrix.Tasks`, `eng/E2EMatrix.targets`) reads them, and the tests' categories and conditions, from the test assembly, and writes `e2e-matrix` in the test output: each configuration's environment variables (`<name>.env`) and test filter (`<name>.filter`), the configurations of each CI shard (`shard-<n>.txt`), and `matrix.json`. It logs the estimated tests and minutes of each configuration, and drops a configuration that no test depends on. For Helix, it splits a long configuration into parts (see [CI](#ci)).

Pull requests run this matrix. Branch builds of `aspnetcore-components-e2e` and the `helix-matrix` pipeline run every test in every configuration that its conditions allow, as `-p:E2EAllConfigurations=true` does locally.

To run the matrix locally like CI, each configuration in its own process with a summary at the end:

```powershell
.\src\Components\test\E2ENext\eng\run-matrix.ps1 -Filter "FullyQualifiedName~RoutingTest"
```

`-Name` runs only the given configurations, and `-Configuration Release` runs the Release build.

## Test infrastructure

Components.Testing starts the apps and the browser, runs the test's lifecycle, and keeps the artifacts of failed tests. What makes Blazor tests easier to write lives in this suite, in `Infrastructure/`, so it can change with the tests: the readiness waits and other page helpers (`Infrastructure/Blazor`), the browser console and the server log with their checks for unexpected errors (`Infrastructure/Diagnostics`), and the test sign-in (`Infrastructure/SignIn`). A helper moves to Components.Testing only when other test suites need it too.

`BlazorPageTest<TApp>` (`Infrastructure/BlazorPageTest.cs`) derives from Components.Testing's `PageTest<TApp>`, which starts the test's app, creates its browser context and page, and exposes them as `App`, `Context` and `Page`. It adds what the suite does for every test in features (`TestFeature`), which get the events of the test's lifecycle from the library (an app is starting or started, a browser context was created, the test method ended, the test ended) in a fixed order:

- `BrowserConsoleFeature` records each context's console, reports the errors that the test doesn't expect, and keeps the consoles of a failed test.
- `ServerLogFeature` adds its recorder to every app (`ServerLogAppServices`), tells a dedicated app its test, reads what each app logged for the test, reports the errors that the test doesn't expect, and keeps the logs of a failed test.
- `TestSignInFeature` adds the test sign-in to every app that uses authentication.
- `BlazorReadinessFeature` and `BlazorStartFeature` install the readiness script and apply the `Blazor.start` options in each browser context.

The checks report what they find with the library's `ReportWarning` or `ReportFailure`, by the run's severity (see [Unexpected errors](#unexpected-errors)). `ScenarioTest` derives from `BlazorPageTest`, and so do the test classes that use another app.

## Options per test

The run's `TestConfiguration` chooses the app (`ScenarioTest.StartAppAsync`). The page's base URL is the app, so tests navigate with relative URLs.

Some tests need more than the run's configuration, such as a configuration value, an AppContext switch, or a `Blazor.start` option. Tests declare these options with attributes that derive from Components.Testing's `TestOptionAttribute`: the library's app options, and the suite's `[ServerLogLevel]` and `[BlazorStartOption]`.

- Put the attributes on a test method, on a test class to apply them to every test in it, or on the assembly. Method attributes override class attributes with the same key, which override assembly attributes, and one of them can't set the same option twice.
- For data-driven tests, take the value from a test argument: `[AppContextSwitch(FrameworkSwitches.DisableThrowNavigationException, FromParameter = nameof(disableThrowNavigationException))]`. Each data row then runs with the options it needs.

### App options

Each distinct set of app options runs in its own app instance, which every test with the same options shares. Tests never change an app that other tests use, so they don't depend on the order they run in.

- `[AppConfiguration("Section:Key", "value")]` sets a configuration value. Keys under `E2EApp:` are reserved for the run's configuration.
- `[AppContextSwitch("Switch.Name", true)]` sets an AppContext switch in the app process before the app starts, so it also works for switches that the framework caches the first time it reads them. `FrameworkSwitches` has the names of framework switches.
- `[ServerLogLevel("Category", LogLevel.Debug)]` makes the app record a log category's entries from that level on for the server log (see [Server log](#server-log)).
- `[DedicatedApp]` gives the test an app instance of its own, which starts for the test and stops after it (see [Server log](#server-log)). It costs an app start, so use it only for tests that observe the whole app process.
- To replace services of the app, call `options.App.ConfigureTestServices` with a static lambda or a static method of the test assembly, which runs in the app process after the app has registered its own services. To declare it, write an attribute named after what the test gets, such as `[FakePayments]`, that derives from `TestOptionAttribute` and calls `ConfigureTestServices` in `Apply`. Service overrides add up: the app applies those of the assembly, the class, the method, and then `ConfigureAppAsync`, in that order, so a later one wins for the same service.
- For values only known at run time, such as the URL of another app, override `ConfigureAppAsync(TestOptions options)` and set `options.App`. `StartAppAsync(new AppStartOptions())` returns the run's app without options, for example to use as another origin.
- The Blazor Web App binds `CircuitOptions` to the `CircuitOptions` configuration section, so tests set circuit options with `[AppConfiguration("CircuitOptions:RootComponents:MaxJSRootComponents", "5")]`. `[AppConfiguration("DetailedErrors", "false")]` turns off the detailed errors that the hosts' Development environment turns on.
- The Blazor Web App also binds `RazorComponentsServiceOptions` to `RazorComponents` (for example `RazorComponents:MaxFormMappingCollectionSize`), and reads `Scenarios:NotFoundPage` (the router without its `NotFoundPage`) and `Scenarios:RootComponent` (another root component than `App`, such as `NamedForm`). Its browser options come from `Scenarios:BrowserOptions:*` (see `BrowserOptionsScenarios`), for example `WebAssemblyOutOfProcessRenderer`, which turns on the WebAssembly renderer's out-of-process mode.
- The Server render mode's endpoint options come from `Scenarios:ServerTransports` (the SignalR transports that the server accepts), `Scenarios:WebSocketCompression:*`, `Scenarios:AuthenticationExpiration` (connections close when their authentication expires, 40 minutes after it was last refreshed), and `Scenarios:LongPolling:PollTimeoutMilliseconds` (see `ServerEndpointScenarios` and `[WebSocketCompression]`). The client's transport is the scenarios' `scenarios.signalRTransport` start option, which their JavaScript initializer turns into a `configureSignalR` callback. The `scenarios.authenticationRefresh` start option exposes the circuit's connection to the auth tests (`ServerAuthTest`).
- The HTTP and SignalR client scenarios call `BlazorE2E.ApiServer`, an API with CORS. Tests derive from `ApiOriginScenarioTest`, which starts it and passes its direct URL, another origin than the test proxy's.
- Tests sign the browser context in with the suite's `Context.SignInAsync` (see `AuthTest`), which the test sign-in that `TestSignInFeature` adds to every app accepts when the app uses authentication. In the standalone app, the auth scenarios get the user from the host's `api/user`. The Blazor Web App also has its own fake sign-in, whose user comes from a `username` query parameter, for the authentication state scenarios. It passes all of the user's claims to WebAssembly unless a test sets `[AppConfiguration("Auth:SerializeAllClaims", "false")]`.

The options apply to the app's .NET process, not to WebAssembly code in the browser. `AppOptionsTest` checks that they reach the app.

### Blazor start options

`[BlazorStartOption("ssr.disableDomPreservation", true)]` makes the test's pages start Blazor with `Blazor.start({ ssr: { disableDomPreservation: true } })` instead of the default start. The path is relative to the options object of the app's Blazor script, and the value can be a bool, a number, or a string. The options apply to each browser context of the test when it's created (`Infrastructure/Blazor/BlazorStartFeature.cs`), so the hosts need no code for them, and tests with different start options share the app. The attribute keeps them in the test's `TestOptions.Properties`, so Components.Testing resolves them like its own options: method over class over assembly.

The options depend on the Blazor script: `blazor.webassembly.js` ignores the `ssr` and `circuit` options of `blazor.web.js`, and `blazor.webview.js` ignores all options. Use conditions or `TestConfiguration` (for example `UsesEnhancedNavigation`) for what to expect in each configuration.

Options under `scenarios` are for the scenarios' JavaScript initializer, which Blazor ignores. They choose behavior that the app's .NET code in the browser can't get from the app options. For example, `scenarios.customLogger` makes the WebAssembly apps register the custom logger of `WebAssemblyLoggingTest` (`ScenarioLogging`), and `scenarios.lazyLoading` makes the standalone app's router load assemblies lazily (`LazyRouteAssemblies`).

`TestConfigurationTest` checks that the app really runs in the selected configuration.

## Unexpected errors

At the end of each test, the suite checks the browser console and the server log for errors that the test doesn't expect. `E2E_UNEXPECTED_ERRORS` sets what they do to the test:

- `warning` (the default): the test still passes, its output has the errors, and it keeps its artifacts like a failed test, with the errors in the `warnings` of its `failure.json`.
- `error`: the errors fail the test, with their message alone.
- `none`: the checks don't run.

With `warning` and `error`, a test that failed for another reason ends its failure message with a summary of the errors, because they often explain the failure. `run-matrix.ps1 -UnexpectedErrors <severity>` sets the variable, and lists the tests that passed with warnings at the end of its summary. The checks that a test calls itself, `BrowserConsole.AssertNoUnexpectedErrorsAsync()` and `ServerLog.AssertNoUnexpectedErrorsAsync()`, fail the test regardless.

## Browser console

Each test records the browser console from the start (`BlazorPageTest.BrowserConsole`): console messages of every page and worker, and uncaught exceptions. Blazor logs its unhandled exceptions, and the exceptions that error boundaries catch, as errors.

- **The browser's errors that the test doesn't expect are reported at the end of the test** (see [Unexpected errors](#unexpected-errors)). The check runs before the browser context closes.
- To expect an error that the test causes, wait for it: `await BrowserConsole.WaitForErrorAsync("text")`. Every error that contains the text is then expected.
- To expect errors without requiring them, for example errors that a whole class causes on purpose, use `[AllowErrors("text")]` on the test method, the class, or the assembly. `[AllowErrors]` without a text expects any error. The attribute covers both the browser console and the server log.
- To wait for other messages, use `WaitForMessageAsync`. Waits return the first match since the console was last cleared, so for a step that the test repeats, run the step with `RunAndWaitForMessageAsync(() => button.ClickAsync(), "text")` (or `RunAndWaitForErrorAsync`), which only sees what the console logs from the start of the action. `ClearAsync` also limits later waits and checks to what the console logs afterwards; the end-of-test check still covers the whole test.
- `AssertNoUnexpectedErrorsAsync` checks at a point in the test. It covers what the pages logged before the call, so wait until the operation under test has finished first.

Reads and checks never miss a message that the page logged before them, and waits don't poll, so none of these depend on timing. A Server app's messages reach the console only when the circuit delivers them, though, so check for them with a wait rather than relying on the end-of-test check. Tests that keep their artifacts (failed, or passed with warnings) also keep everything the console logged in `console-N.txt`, numbered in the order of the test's browser contexts.

## Server log

Each test also records what the app logs while the test runs (`BlazorPageTest.ServerLog`): framework events, the app's own logging, and errors. The suite's services in the app process record the entries and attribute each one to the test whose request or circuit logged it, from the test session that Components.Testing gives each request, so other tests and the app's background work don't affect a test's log.

- **The app's errors for the test that the test doesn't expect are reported at the end of the test**, like the browser's (see [Unexpected errors](#unexpected-errors)). `[AllowErrors]` and `ServerLog.WaitForErrorAsync("text")` expect errors.
- To wait for what the server does, wait for its log: `await ServerLog.WaitForEventAsync("CircuitTerminatedGracefully")`, `WaitForEntryAsync`. Waits don't poll; the app answers as soon as it logs a matching entry. For a step that the test repeats, `RunAndWaitForEventAsync(() => Page.ReloadAsync(), "CircuitTerminatedGracefully")` (and `RunAndWaitForEntryAsync`, `RunAndWaitForErrorAsync`) only sees what the app logs from the start of the action.
- To check that something doesn't happen, make the server finish a later operation first, then read the log or call `ServerLog.AssertNoUnexpectedErrorsAsync()`. Reads include everything that the app logged before it handled them.
- The app records what its logging configuration allows, usually `Information` and above. For debug events, raise a category's level with `[ServerLogLevel]`.

Some outcomes happen outside of any request. For example, when a task faults and nothing observes its exception, the runtime reports the exception when it finalizes the task, and the server log records it as an error. To test them, give the test an app of its own with `[DedicatedApp]`: everything that the app logs then belongs to the test. Call `App.CollectGarbageAsync()` to collect the garbage and run the finalizers once the operation under test has finished. The end-of-test check of a dedicated app also collects the garbage first, so its result doesn't depend on when the runtime collects garbage.

Tests that keep their artifacts keep everything that the app logged since the test started in `{App}-{Id}.server-log.txt`, with the test's own entries marked.

## Waiting for the page

Blazor ignores the events of a prerendered element until its interactive renderer has rendered it, so tests wait for readiness (`Infrastructure/Blazor/BlazorReadinessExtensions.cs`) instead of markers or timeouts. The waits observe what Blazor does in the page (loading, an enhanced navigation, interactive components that haven't rendered, or a disconnected circuit), so the waits don't depend on timing.

- `NavigateToScenarioAsync` waits until the page is ready (`Page.WaitForBlazorReadyAsync()`). Ready means that Blazor has started and every interactive component in the page has rendered interactively, so it's also the fence for a check that a component stays static: if Blazor were going to activate it, it has by then.
- For an action that navigates, use `Page.RunAndWaitForBlazorNavigationAsync(() => link.ClickAsync())`. It waits until the new page is ready, and reports whether the navigation was `Enhanced`, a `FullPageLoad`, or `SameDocument` (an interactive router or a fragment), so tests don't mark the document to tell them apart. An enhanced navigation ends after Blazor has updated the page and dispatched `enhancedload`, so the page's `enhancedload` listeners have run when it returns. A navigation to a page without Blazor is a `FullPageLoad`.
- A streaming page that a server lock holds doesn't fire `load` until its response ends, so navigate to it with `Page.GotoAsync(url, new() { WaitUntil = WaitUntilState.Commit })`, then wait until the page reaches the lock (`GetServerLock(name).WaitUntilReachedAsync()`). The same goes for `Page.ReloadAsync`.
- A server lock stays released for the rest of the test. When a test loads a held page more than once, give each response its own lock, for example by counting them on the server (`LockedStatePersistenceStreamingControl`).
- An interactive router handles link clicks and programmatic navigations only after its first render, which can come after the page is ready; until then, a link starts an enhanced navigation or loads the page in full. `NavigateToScenarioAsync` also waits for it (`Page.WaitForInteractiveRouterAsync()`) when the app's router is interactive: with global interactivity, unless the page is excluded from interactive routing, and in the standalone and WebView apps. After a full page load, call it again before a navigation that the router should handle.
- To wait for one element while the rest of the page isn't ready, for example while the WebAssembly runtime is held, use `locator.WaitForInteractiveAsync()` (from Components.Testing). It waits for what makes the component interactive, so wait for a component this way rather than with an assertion on what it renders. `WaitForInteractiveCounterAsync` does it for the scenarios' `RenderModeCounter`.
- For an interaction with interactive components, `Page.RunAndWaitForBlazorEventsAsync(() => button.ClickAsync())` waits until Blazor has handled the events that the action dispatched, including the work that the handlers await, and the page shows what they rendered. It returns the names of the events. Use it when the next step depends on the render (a toggle that sets an event flag, a registration), and to check that an event had no effect: once it returns, the page shows everything that the action caused, so no later event is needed as a fence.
- To change the value of a field, use `field.ChangeValueAsync("42")`. It fills the field and takes the focus away from it, so the field fires `change`, which `@bind` listens to. `FillAsync` alone fires only `input` for text fields.
- After an interaction, assert on its result with Playwright's assertions, which wait for it. The suite raises their timeout to 15 seconds (`TestRoot`), the default of the suite's own waits (`WaitTimeouts`), and what the Selenium suite's waits used.

When a wait times out, its message lists what Blazor still had to do, and the last errors in the browser console.

### Circuits and page visibility

- To pause the circuit from the client, use `Page.PauseCircuitAsync()` rather than a script or a button that calls `Blazor.pauseCircuit()`. It returns when the pause has finished in the page; `Page.ResumeCircuitAsync()` resumes it and waits until the page is ready.
- The server persists a paused circuit's state after the page's pause has finished, and a resume fails until it has. To resume, wait for the circuit's `DisposeStarted` event as well (`ServerLog.RunAndWaitForEventAsync(..., "DisposeStarted")`, with `[ServerLogLevel("Microsoft.AspNetCore.Components.Server.Circuits.CircuitHost", LogLevel.Debug)]`). `CircuitResumeExtensions` has the scenarios' pause and resume steps, including pauses that a button, the server, or auto-pause starts.
- `disconnection.ReconnectAsync()` fails if Blazor resumes the circuit in a new one instead of reconnecting it, which happens when the server no longer has the circuit. Every test leaves its circuit disconnected when its browser context closes, and an app instance serves many tests, so the WebApp keeps up to 10,000 disconnected circuits rather than Blazor's 100. To test a resume after a disconnection, let the page reconnect with `disconnection.DisposeAsync()` inside `Page.RunAndWaitForCircuitResumeAsync`.
- To hide or show the page, as when the user switches tabs, use `Page.SetVisibilityStateAsync(PageVisibilityState.Hidden)`. To check that a timer that a visibility change starts does nothing, control the page's time with Playwright's clock (`Page.Clock`) instead of waiting: pause it with `Page.PauseClockAsync()`, change the visibility, and run it past the timer's delay.
- Auto-pause waits to pause a hidden page's circuit while work goes through the circuit or the user edits a focused element (`AutoPauseDeferralTests`). To check that it waits, run the clock past its hidden delay, then call `navigator.locks.query()` in the page: auto-pause makes that call last before it decides, so once the page's call returns, auto-pause has either started to wait or called the circuit's pausing handlers. The scenarios record those calls in `window.autoPauseEvents`, and in `window.autoPauseLog` together with the circuit's activity changes (`busy`, `idle`), in order. A test can add its own pausing handlers to `window.autoPausePausingHandlers`.

## Build

From the repository root, after the initial setup in `src/Components/AGENTS.md`:

```powershell
.\eng\build.cmd -noBuildNative -noBuildJava -noBuildInstallers -projects "$PWD\src\Components\test\E2ENext\Microsoft.AspNetCore.Components.E2E.Next.Tests\Microsoft.AspNetCore.Components.E2E.Next.Tests.csproj" /p:UseIisNativeAssets=false
```

Don't pass `-noBuildNodeJS`. It sets `BuildNodeJS=false`, which removes the Blazor JavaScript files from the test apps' static web assets.

## Run

The test project is a Microsoft.Testing.Platform executable. Run it once per configuration:

```powershell
$env:E2E_RENDER_MODE = "WebAssembly"
$env:E2E_INTERACTIVITY = "PerPage"
dotnet run --project src/Components/test/E2ENext/Microsoft.AspNetCore.Components.E2E.Next.Tests/Microsoft.AspNetCore.Components.E2E.Next.Tests.csproj --no-build -- --filter "FullyQualifiedName~PrerenderingTest"
```

To watch the browser perform a test, set `$env:HEADED = "1"`, which shows the browser's window. `$env:PLAYWRIGHT_SLOWMO = "500"` also waits 500 ms before each browser operation, so the steps can be followed. The apps' output isn't part of the tests' output; `$env:E2E_SHOW_APP_OUTPUT = "1"` adds it, where the test framework attributes it to the test that started the app.

Each test process runs three tests at a time (`Infrastructure/TestParallelization.cs`). Tests with the same app options share the app, so a test's requests and circuits run next to other tests'. Mark a test that can't run next to others with `[DoNotParallelize]`.

Failed tests, and tests that passed with warnings, keep their artifacts under `test-artifacts` in the test output directory (`run-matrix.ps1` keeps them per configuration, in `TestResults/matrix/<configuration>/test-artifacts`), in a directory per test named after its class and method, such as `EventTest.Click_Works` (a data row adds a hash of its arguments). Start with:

- `failure.json`: how the test failed, the apps and the browser that it used, the run's configuration with the command that runs the test again, and the other files.
- `timeline.txt`: the test's steps, its Playwright calls, the browser console, and what the app logged for the test, in order of time.

The directory also has a `context-N` directory for each browser context, with its Playwright trace, each context's console (`console-N.txt`), and each app's output and server log. [Failed test artifacts](../../Testing/docs/FailedTestArtifacts.md) describes the files and what to look for in them. Running the test again replaces them. `$env:PLAYWRIGHT_TRACE = "on"` also keeps the traces of tests that pass, and `"off"` turns tracing off. `$env:PLAYWRIGHT_TRACE_SNAPSHOTS = "off"` traces without DOM snapshots and the network, as CI does (see [CI](#ci)). To step through a trace, open it with `pwsh artifacts\bin\Microsoft.AspNetCore.Components.E2E.Next.Tests\Debug\net12.0\playwright.ps1 show-trace <path to trace.zip>`.

### Published apps

In Debug, the tests run the apps from their build output (`dotnet run`). In Release, they run them published, as users deploy them:

```powershell
dotnet build src/Components/test/E2ENext/Microsoft.AspNetCore.Components.E2E.Next.Tests/Microsoft.AspNetCore.Components.E2E.Next.Tests.csproj -c Release
```

The apps are then published into `e2e-apps` in the test output directory, and their WebAssembly is trimmed. Release also turns off the features that a published app doesn't have, such as Hot Reload. Run the tests the same way, with `-c Release`. To run a Release build from the build output instead, add `-p:E2EAppMode=build`. `[RequiresPublishedRelease]` marks the tests that check the trimmed output, such as `WebAssemblyTrimmingTest`. They run only when the tests are built in Release, so CI must build the tests in Release.

## CI

CI builds the tests in Release and runs them on one OS per pull request: Blazor is high in the stack, so failures that depend on the OS are rare.

- Pull requests: the `aspnetcore-components-e2e` pipeline runs them on Windows (`.azure/pipelines/components-e2e-tests.yml`), when the pull request changes Components or the code that the tests depend on (the pipeline's path filter). One job builds the tests and sends them to Helix, to the Windows queue of the other Playwright tests (`Windows.Amd64.VS2026`), and the monitor job publishes the results (`jobs/components-e2e-next-helix-job.yml`). Branch builds of the pipeline run every configuration. With the pipeline's `testMachines` parameter set to `agents`, Linux build agents run the tests instead: the build splits the matrix into shards, one job each, and `eng/run-matrix-shard.sh` runs the configurations of the job's shard, one test run per configuration, with a log that lists only the failed tests (`--output Minimal`).
- The scheduled `helix-matrix` pipeline also runs every configuration on the Windows queue, like the other Playwright tests. The Helix runs of `aspnetcore-ci` skip the tests.

The Helix work items take a few minutes each, so that the longest configurations don't hold up the run. A configuration whose estimated run time is more than `E2EHelixPartMinutes` (3 minutes) runs in several work items, each with a share of its test classes, and the other configurations in one work item each (`eng/E2EMatrix.targets`). The longest work items go first, so that the ones that wait for a free machine are the short ones. The estimates come from the configurations' `EstimatedSecondsPerTest` (`Infrastructure/TestMatrix.cs`). A work item is named after its configuration and part, such as `Microsoft.AspNetCore.Components.E2E.Next.Tests--net12.0--WebAssembly-PerPage-Prerender` or `Microsoft.AspNetCore.Components.E2E.Next.Tests--net12.0--StandaloneWebAssembly-2of4`, and runs with the configuration's environment variables and the test filter of the configuration, or of the part: the configuration's filter and the part's classes. A new configuration only needs its `[assembly: E2EConfiguration]`. The Helix machines install only Chromium's headless shell, and the Windows machines don't enable Media Foundation: none of the browsers' binaries import it, the tests that play videos pass without it, and checking or enabling the feature can take minutes on a machine that doesn't have it (see the test project).

In CI, the traces of failed tests have screenshots, the test's actions, and the browser console, but not DOM snapshots and the network (`PLAYWRIGHT_TRACE_SNAPSHOTS=off`). With snapshots, the trace records the body of every response, which adds about 10–25% to each WebAssembly test. To get a full trace, run the test locally.

The artifacts of the failed tests of a configuration are in:

- Helix: the files of the test's work item, under `test-artifacts/<Class>.<Method>/`, which the Build Insights check links for each failed test. Helix doesn't upload empty files, such as an app's empty standard error, which `failure.json` still lists.
- Build agents: the `Components_E2ENext_Shard<N>_Test_Logs` artifact of the shard's job, under `<configuration>/test-artifacts/<Class>.<Method>/`. The configuration's TRX (`<configuration>/<configuration>.trx`) also links them, and copies them into its `_<machine>_<time>/In` directory, from which the test run in Azure DevOps attaches them to the test's result.

`details` in `failure.json` has the configuration and the `run-matrix.ps1` command that runs the test again in it.

## Known failures

Don't skip or quarantine a failing test in code. Every test runs, and in CI a known failure is filtered by a known-error issue (`Known Build Error`) that matches its failure message. So a test that fails because of a product bug must fail deterministically, with a message that identifies the failure without paths, ports, or other values that change between runs. Unexpected errors that only the checks after the test find are warnings by default, so they don't fail CI; look for them in the artifacts of the tests that passed with warnings. The test's comment links the bug, as `RedirectionTest.NavigationException_InAsyncContext_DoesNotBecomeUnobservedTaskException` does.

## Adding a scenario

Add the components to `BlazorE2E.Scenarios` with an `@page` route, then derive the test class from `ScenarioTest` and call `NavigateToScenarioAsync` with that route. It waits until the page is ready for interaction in the run's configuration, including the switch from prerendered to interactive rendering. To check the HTML that the server rendered before the page became interactive, pass assertions as the second argument; they run only in configurations that render on the server.

The app's router (`Routes`) renders each scenario page through `ScenarioPage`, by type name, so that the page can become interactive individually. Pages can take route parameters: the router passes each route value to `ScenarioPage` as a parameter of its own, so it keeps its type when it crosses a render mode boundary with per-page interactivity. With per-page interactivity, `ScenarioPage`, not the page, is the interactive root, so a navigation to another page gives the same root new parameters, unlike in an app whose pages have their own render modes. A page's `@layout` applies inside the scenarios' layout, so with per-page interactivity it's part of the interactive root. The router also has:

- A `NotFoundPage` (`NotFound.razor`, `/not-found`), which the Blazor Web App also renders for requests that no endpoint handles, like the Blazor Web App template.
- `FocusOnNavigate`, which focuses the element of a page that has the `data-focus-on-navigate` attribute after each navigation.
- `OnNavigateAsync` and `Navigating` only in the `RouterTest/OnNavigateCases` scenario, which enables them for its circuit, WebAssembly app, or web view page. A `Navigating` fragment makes the router replace the page's components during every navigation, even without a handler, so other scenarios don't have one.

The scenarios that come from the Selenium suite follow these conventions:

- One folder per area, usually one per test class, with the namespace `BlazorE2E.Scenarios.<Area>`. Components keep their names from the Selenium suite's test apps.
- The page that a test navigates to has the route `/<area>/<name>`: the area and the component name in kebab case, without a trailing `Component` (`Rendering/ElementRefComponent.razor` is `/rendering/element-ref`). A page named like its area uses `/<area>` (`Svg/SvgComponent.razor` is `/svg`). Child components go next to their page, without a route. Pages whose routes are what the tests check keep their routes under the area's path: the `RouterTest` pages keep the Selenium suite's routes, with their casing and parameters, under `/router-test`.
- Before porting a component, look for it by name: reuse it with an `@using` of its area's namespace rather than porting it again. `Rendering` has general building blocks, such as `CounterComponent`, `MessageComponent`, and `PassThroughContentComponent`.
- The hosts load no scripts of their own. Import JavaScript as modules, preferably collocated ones (`ElementRefComponent.razor.js`, imported from `./_content/BlazorE2E.Scenarios/Rendering/ElementRefComponent.razor.js`). Scoped CSS (`.razor.css`) works in every host, because the hosts link their CSS bundle. Put other static files in `wwwroot/<area>/`.
- Script that has to run before Blazor renders, such as the definition of a custom element that a scenario renders, goes in the scenarios' JavaScript initializer, `wwwroot/BlazorE2E.Scenarios.lib.module.js`. The Blazor script of every host imports it and calls it before it starts: `blazor.web.js` calls `beforeWebStart`, `blazor.webassembly.js` and `blazor.webview.js` call `beforeStart`. It runs for every test, so behavior that a test observes is opt-in: the initializer only does it when the page's URL asks for it with a query parameter (`?initializers`, `?capture-renderer-interop`).
- Register the services that scenarios inject in `AddScenarioServices` (`ScenarioServiceCollectionExtensions`), which every host calls: the Blazor Web App on the server and in WebAssembly, the standalone app, and the WebView app. Services that hold per-test state, such as gates, are scoped, because tests share the app.
- Tests run in parallel against the shared app, so don't keep per-test state in static fields. Key it by something that the test's page sends, as `StreamingInteractivityPage` does with the ID of its streaming response in its links.
- Register the components that scenarios add from JavaScript, JavaScript root components and custom elements, in `RegisterScenarioJSComponents` (`ScenarioJSComponentConfigurationExtensions`), which every host calls. Only one of a page's runtimes can enable them, so with `Auto` the Blazor Web App registers them on the server only for tests that ask for it with `[AppConfiguration(ScenarioJSComponentConfigurationExtensions.RegisterOnServerConfigurationKey, "true")]`.
- The hosts render the error UI (`#blazor-error-ui`) and the default title outside Blazor's DOM, so they exist before Blazor starts and when it fails to start.
- Replace delays that a test depends on with something the test can wait for, such as the events of an action (`RunAndWaitForBlazorEventsAsync`), a server lock, or a gate that the test releases. Don't add markers to a scenario only to show that the app has handled an event.
