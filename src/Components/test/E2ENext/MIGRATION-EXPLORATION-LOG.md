# Migration exploration log

Exploratory migration of the legacy Selenium suite (`src/Components/test/E2ETest`) to the E2E.Next suite on
Components.Testing, for dotnet/aspnetcore#70051. Branch `components-testing-migration-exploration`, from
`components-testing-migration` at `2ff66149c8`.

The goal isn't the final shape of the tests. It's to migrate everything that can be migrated under the suite's design
principles, and to record what that surfaces: library API friction and gaps, proposals for the library, infrastructure
changes, framework bugs, and the tests that can't be migrated yet. The legacy suite stays unchanged.

## Design principles used

1. Deterministic only: no sleeps or fixed delays; waits on positive signals; absence proven with a causally later fence.
2. Tests use only public Components.Testing APIs, never framework internals.
3. No product changes; only the library, the E2E.Next suite and its testassets.
4. Unexpected browser console and server log errors fail a test; `[AllowErrors]` only for specific, understood errors.
   Known failures aren't skipped in code.
5. Service overrides with static method groups or lambdas; per-test options with the library's attributes;
   configuration-specific tests with `Requires*` conditions.
6. No absence checks through timeouts, and no vacuous passes.
7. Red/green checks for tests that claim non-trivial behavior.

## Phase 1: inventory and plan

**Legacy suite:** 1,260 test methods (1,795 cases with `InlineData` rows) in 141 files, before the Server/WebAssembly
subclasses run the shared bases a second time. Method counts come from `[Fact]`/`[Theory]` attributes.

**Already migrated before this branch** (on `components-testing-migration`): ErrorBoundaryTest (9/9), SectionsTest
(19/19), RedirectionTest (17/17, one fails on a known framework bug), EndpointsServerReconnectionTest (5/5),
CircuitGracefulTerminationTests (6/6), GlobalizationTest base (3/3), StreamingRenderingTest (7 of 12), PrerenderingTest
(4 of 6), InteractivityTest (about 22 of 70), NoInteractivityTest (1 of 24). About 90 methods.

**Groups.** Each group is one unit of work: port its scenarios, migrate its tests, run the group across the matrix, log,
commit and push. Counts are legacy methods (cases).

| Group | Legacy classes | Methods (cases) |
|---|---|---|
| G1 Component rendering | ComponentRenderingTestBase, ComponentRenderingTest, ServerComponentRenderingTest, WebAssemblyRenderingTest, DynamicComponentRenderingTest, KeyTest, SvgTest, MathMLTest, CascadingValueTest, PropertyInjectionTest | 77 (78) |
| G2 Events | EventTest, ServerEventTest, EventBubblingTest, EventCallbackTest, EventCustomArgsTest, EventFlagsTest, InputActionsTest | 54 (64) |
| G3 Binding | BindTest | 71 (71) |
| G4 Interactive forms | FormsTest, FormsInputDateTest, AsyncFormValidationTestBase (+ Server/WebAssembly subclasses) | 60 (61) |
| G5 Head, sections, error UI | HeadModificationTest, HeadModificationPrerenderingTest, SectionsWithCascadingParametersTest, SectionsWithErrorBoundaryTest, ErrorNotificationTest, StartupErrorNotificationTest | 22 (23) |
| G6 JS interop and JS roots | InteropTest, InteropValueTypesTest, ServerInteropTest*, JSRootComponentsTest, ServerJSRootComponentsTest, CustomElementsTest, JsInitializersTest, BlazorWebJsInitializersTest, JsonSerializationTest | 27 (30) |
| G7 Routing | RoutingTest, FocusOnNavigateTest, NavigationLockPrerenderingTest | 94 (100) |
| G8 SSR and enhanced navigation | EnhancedNavigationTest, NoInteractivityTest (rest), RenderingTest, ErrorHandlingTest, SectionsWithStreamingRenderingTest, StreamingRenderingTest (rest), UnifiedRoutingTests, MultibyteComponentTypeNameTest, ResourceCollectionTest | 90 (169) |
| G9 Render modes and state | InteractivityTest (rest), GlobalInteractivityTest, InteractiveHostRendermodeTest, RenderFragmentSerializationTest, StatePersistenceTest, SaveStateTest | 99 (167) |
| G10 SSR forms and validation | FormWithParentBindingContextTest, AntiforgeryTests, FormWithNoBackForwardCacheTest, NamedFormNoParentBindingContextTest, ClientValidationTest, AddValidationIntegrationTest, AsyncValidationStaticSsrTest | 90 (152) |
| G11 Media, files, storage | ImageTest, VideoTest, FileDownloadTest, InputFileTest, ProtectedBrowserStorage* | 35 (35) |
| G12 QuickGrid | QuickGridTest, QuickGridInteractiveTest, QuickGridInteractiveCompatTest, QuickGridNoInteractivityTest | 43 (45) |
| G13 Virtualization | VirtualizationTest, VirtualizationCspTest, VirtualizationRenderModesTest | 176 (413) |
| G14 Circuits | CircuitTests, CircuitContextTest, ServerReconnection*, ServerResume*, ServerTriggeredPauseTest, AutoPause*, ServerTransportsTest, WebSocketCompressionTests, ServerNestedOptionsTest | 96 (112) |
| G15 Session, TempData, cache | TempDataCookieTest, TempDataSessionStorageTest, SupplyParameterFromSession*, CacheViewTestBase, StreamingSessionPersistenceTest | 41 (41) |
| G16 Authentication | AuthTest, ServerAuthTest, ServerRenderedAuthenticationStateTest, DefaultAuthenticationStateSerializationOptionsTest, RemoteAuthenticationTest | 27 (32) |
| G17 WebAssembly configuration, environment, localization | WebAssemblyConfiguration*, WebAssemblyConfigureRuntimeTest, WebAssemblyEnvironmentTest, EnvironmentViewTest, WebAssemblyLoggingTest, *NestedOptionsTest, *LocalizationTest, LocalizationDisabledTest, ServerGlobalizationTest, BrowserConfigurationTest, ServerBrowserConfigurationTest | 39 (49) |
| G18 Hosting shapes and HTTP | StandaloneAppTest, StandaloneAppTelemetryTest, ClientSideHostingTest, HostedInAspNetTest, HostedInAlternativeBasePathTest, MultipleHostedAppTest, HttpClientTest, BinaryHttpClientTest, SignalRClientTest, ClientRenderingMultpleComponentsTest, ComponentWithParametersTest, MultipleRootComponentsTest, WebAssemblyOutOfProcessRendererTest, WebAssemblyPrerenderedTest, PrerenderingTest (rest) | 47 (50) |
| G19 Build variants | WebAssemblyICUShardingTest, WebAssemblyLazyLoadTest, WebAssemblyTrimmingTest, PerformanceTest, HotReloadTest, BootResourceCachingTest | 16 (19) |

**Order.** The BasicTestApp groups first (G1–G6): they hold most of the legacy tests, run in every interactive
configuration, and test whether porting components to routable scenario pages scales. Then navigation and SSR (G7–G10),
then feature areas (G11–G13), then groups that need new hosting or infrastructure (G14–G19), where most skips are
expected.

**How each group is validated:** a clean build; the group's tests in all 19 configurations
(`run-e2e-group.ps1`, which runs configurations in parallel); the smoke run; and the library tests when the library
changes. The full matrix runs at the end.

**Tooling added for this work** (outside the repo): `run-e2e-group.ps1` runs a filter across all 19 configurations,
several configurations at a time. A first run over SectionsTest took 2.3 min with 6 in parallel. Per test, WebAssembly
configurations take about 3 s and Server about 0.7 s, because each test's new browser context downloads the WebAssembly
runtime again (gap F20).

## G1: Component rendering

**Migrated** (74 of 77 legacy methods as tests, 75 cases; 3 mapped to existing tests; 0 skipped). Every class has
`[RequiresInteractivity]`, so the tests run in the 18 interactive configurations.

- ComponentRenderingTestBase (41) + ComponentRenderingTest (1) + ServerComponentRenderingTest (1) →
  `ComponentRenderingTest`, 41 methods (42 cases), legacy names. The Server subclass's rerun of the base is the matrix.
  - `CanDispatchAsyncWorkToSyncContext` (WebAssembly only in legacy) runs everywhere.
  - `ThrowsIfRenderIsRequestedOutsideSyncContext` (Server only in legacy) runs everywhere and branches on
    `TestRoot.Configuration.PageRendererName`: Server and WebView throw (their dispatcher has a synchronization
    context), WebAssembly renders "Success" (single-threaded runtime, no other thread).
  - `BasicTestAppCanBeServed` → mapped to `TestConfigurationTest.AppRunsWithConfiguredHostAndRenderer` (and every
    scenario test). It checked BasicTestApp's document title; the hosts have no common title.
  - `CanPerformInteropImmediatelyOnComponentInsertion` → mapped to `PrerenderingTest.CanUseJSInteropFromOnAfterRenderAsync`:
    same component (`/prerendered-interop`), same final assertions, every interactive configuration.
- WebAssemblyRenderingTest (4) → `WebAssemblyRenderingTest` (3), name kept for the mapping. The tests came with the
  WebAssembly render batch reader change (#65029); each renderer encodes bool attributes its own way, so they run in
  every interactive configuration. `CanUseAddMultipleAttributes_BoolAndStringValues` is identical to
  `ComponentRenderingTest.CanUseAddMultipleAttributes` → mapped.
- DynamicComponentRenderingTest 3/3, KeyTest 8/8, SvgTest 8/8, MathMLTest 5/5, CascadingValueTest 3/3,
  PropertyInjectionTest 3/3: same class and method names.
- Not run in Static: legacy ran them interactive only. The render-only ones (text, SVG/MathML namespaces, child content)
  would pass in Static, but there the browser's HTML parser builds the DOM, not Blazor's DOM builder.

**Scenario layout (pattern for later groups; summarized in the README's "Adding a scenario"):**

- One folder per area, about one per legacy test class: `Rendering/` (ComponentRendering* and WebAssemblyRendering),
  `DynamicComponents/`, `Key/`, `Svg/`, `MathML/`, `CascadingValues/`, `PropertyInjection/`. Namespace
  `BlazorE2E.Scenarios.<Area>`. Components keep their BasicTestApp names, so later groups find them by name.
- Route `/<area>/<name>`: kebab case, without a trailing `Component` (`ElementRefComponent` → `/rendering/element-ref`).
  A page named like its area is `/<area>` (`/svg`, `/mathml`, `/property-injection`). Children sit next to their page.
- Reuse with an `@using` of the owning area (DynamicComponentRendering uses `Rendering.CounterComponent`). `Rendering/`
  has the building blocks: `CounterComponent` (`/rendering/counter`), `MessageComponent`, `PassThroughContentComponent`,
  `EditableText`, `TemplatedTable`, `OrderedList`.
- No global scripts in the hosts: BasicTestApp's global `setElementValue` and `TestContentPackage.showPrompt` became
  modules (collocated `.razor.js`, or `wwwroot/rendering/prompt.js`). Static files go in `wwwroot/<area>/`.
- The scenario RCL stands in for the "external NuGet package" of `CanUseComponentAndStaticContentFromExternalNuGetPackage`:
  its static stylesheet (`_content/BlazorE2E.Scenarios/rendering/styles.css`, linked from the page body), its scoped CSS
  through the host's bundle, its JS module, and its components. No separate package project.
- Scenario edits for testability (all logged here): an id on RenderFragmentToggler's root div (scoping); rendered
  counters `#blur-count` (ContentEditable) and `#shuffle-count` (ReorderingFocusComponent); a seeded `Random` in
  ReorderingFocusComponent; a gate in DispatchingComponent; JS modules instead of global functions; dropped unasserted
  parts (ComponentFromPackage's JS module message, which also called JS interop in `OnInitializedAsync` and would throw
  during prerendering; its background image, which would 404; some prose).

**Skipped:** none.

**Failing (framework bugs):**

- `ComponentRenderingTest.CanAddAndRemoveEventHandlersDynamically`: fails in 17 of 18 interactive configurations (every
  Server, WebAssembly and Auto configuration, and standalone); passes in WebView. `@onclick="@(handleClicks ?
  (Action)IncrementCount : null)"` compiles to an `EventCallback` with a receiver and a null delegate, which the element
  keeps as an event handler, so "removing" the handler still dispatches clicks. `Renderer.DispatchEventAsync`
  dereferences `callback.Delegate.Method` in its tracing block (`ComponentActivitySource` is registered by default since
  .NET 10; WebView doesn't register it) and throws `NullReferenceException`, which the browser logs as an uncaught
  error. Failure: `UnexpectedErrorsException: The browser logged 1 unexpected error: [uncaught] Error:
  System.NullReferenceException: ...` at `Renderer.DispatchEventAsync` (Server: "Object reference not set to an instance
  of an object."; WebAssembly: "Arg_NullReferenceException"), raised by an explicit
  `BrowserConsole.AssertNoUnexpectedErrorsAsync()` at the end of the test. Matches open issue dotnet/aspnetcore#69459.
  The legacy test passes only because it doesn't check the browser log.

**Library API friction and proposals:**

- No way to wait until the app has handled an event when the DOM has no natural signal: ContentEditable's blur handler,
  and the reorder after each keystroke in ReorderingFocusComponent. I added rendered counters to the scenarios. The same
  gap caused the `CanRenderSvgWithTwoWayBinding` race (see Flakiness), where the rendered value happened to be a signal.
  Proposal: `Task IPage.WaitForBlazorEventsHandledAsync(TimeSpan? timeout = null)`, which waits until every event that
  Blazor dispatched from the page has been handled (including async handlers) and the resulting render batches are
  applied. The library should be able to observe the promise of each dispatch: the .NET side completes it when the
  handler's task completes. Variants: (a) scenario counters (today; explicit, but needs scenario edits); (b) the
  page-level wait; (c) per-action helpers such as `ILocator.ClickAndWaitForBlazorEventAsync()` (narrower, duplicates
  Playwright's actions). Recommendation: (b) if G2 (events) or G3 (binding) hit the same need; (a) until then.
- Playwright .NET has no presence-only attribute assertion (JS has `toHaveAttribute(name)`). Workaround:
  `Expect(l).ToHaveAttributeAsync(name, new Regex(".*"))` and `.Not.` for absence (absent attributes never match).
  Not a library issue; worth a shared `AnyValue` regex or an upstream request.
- Locators re-resolve, so Selenium's implicit "same element" checks (a stale `IWebElement` throws) silently disappear.
  `CanRenderFragmentsWhilePreservingSurroundingElements` claims the button is preserved; it now clicks an
  `ElementHandle` and checks `isConnected` (red check: a `@key` that replaces the button makes it fail with "Element is
  not attached to the DOM"). Guidance for later groups rather than an API change.
- Suite: `TestRoot.Configuration.PageRendererName == "WebAssembly"` is stringly typed; a `TestRenderer` enum (or
  `bool PageRunsOnWebAssembly`) would read better. Legacy `appElement` scoping has no equivalent: generic selectors
  (`div > *:last-child`) can hit the layout's error UI; `LogicalElementInsertionWorksHierarchically` uses the parent of
  `#e2e-renderer` with `UseInnerText`. A `ScenarioTest.ScenarioRoot` locator would help if more tests need it.

**Infrastructure changes** (suite only; no library changes):

- The hosts link their scoped CSS bundle: `App.razor` (`@Assets["BlazorE2E.WebApp.styles.css"]`), the standalone and
  WebView `index.html`. Needed by every `.razor.css` scenario; the WebView host serves it through the static web assets
  manifest. Red check: without the Web App link, the scoped-CSS tests fail in the Web App.
- `ScenarioServiceCollectionExtensions.AddScenarioServices()` in the RCL, called by all four hosts (Web App server and
  client, standalone, WebView). Registers the PropertyInjection keyed services. Later groups add their services there.
- README: "Adding a scenario" conventions.

**Determinism techniques:**

- `CanAcceptSimultaneousRenderRequests`: removed the test's `Task.Delay(1000)`; the assertion waits for the final
  output. ConcurrentRenderChild keeps a timer (1000 → 100 ms, commented): the timer callbacks of 100 instances are what
  make the render requests simultaneous; no assertion depends on the duration.
- ElementFocusComponent: `Task.Delay(500)` → `Task.Delay(1)`, commented: a timer so that the focusing render doesn't
  start from the click's dispatch (#30070); the test waits for the focus.
- DispatchingComponent: the `Task.Delay(250)` inside the dispatched work item raced with the caller appending " Third"
  (on Server the continuation runs on the sync context while the caller runs on the thread pool). Replaced with a
  `TaskCompletionSource` that the caller completes after " Third". `Task.Delay(1).ConfigureAwait(false)` stays
  (it leaves the sync context).
- ContentEditable: the blur handler's `Task.Delay(1000)` → `Task.Yield()` plus `#blur-count`; the legacy test checked
  the log right after the click, before the handler finished.
- `CanRetainFocusWhileMovingTextBox`: `Task.Delay(50)` between keystrokes → wait for `#shuffle-count` after each
  keystroke, so each keystroke lands after the previous reorder; `Random.Shared` → `new Random(12345)` so every run
  reorders the same way.
- KeyTest: legacy read the DOM right after clicking Update (racy on Server). Now it waits for the pre-order labels
  (`ToHaveTextAsync(string[])`), then reads the whole tree in one `EvaluateAsync`; the update renders in one batch.
- Absence checks with fences: `CanAddAndRemoveEventHandlersDynamically` reads the count after re-adding the handler (a
  later event, handled in order); the "didn't re-render" checks of CascadingValueTest and DynamicComponentRenderingTest
  read after the update they would have rendered with (same batch). Focus/scroll checks read `pageYOffset` after
  `ToBeFocusedAsync` (focusing scrolls synchronously).
- KeyTest's textarea: `FillAsync` + `DispatchEventAsync("change")` (legacy: set value by script + `SendKeys(" ")`).

**Flakiness:**

- `SvgTest.CanRenderSvgWithTwoWayBinding` failed once (auto-firstvisit-global-prerender, run 2): the value showed "5"
  instead of "15". Legacy ran SvgTest on WebAssembly only, where each keystroke renders synchronously. On the server,
  the test typed Backspace, Backspace, "1", "5" faster than the renders came back: the empty value sets the bound `int`
  to 0, and that render wrote "0" into the input after "1" was typed, so "5" made "05". Fixed by waiting for the
  rendered value after each Backspace ("1", then "0") before typing "15" (any interleaving after that converges to 15).
  Then 40 runs of it on the 8 circuit configurations, and the whole matrix again, passed.
- Nothing else intermittent in the group's runs.

**Validation:**

- Clean build (0 warnings, 0 errors).
- Group matrix, run 1: passed 1333, failed 17, skipped 75. static: 0/0/75. Each of server ×4, webassembly ×4, auto ×8,
  standalone: 74 passed, 1 failed (`CanAddAndRemoveEventHandlersDynamically`, #69459). webview: 75/0. 8.1 min with 6 in
  parallel; WebAssembly configurations take ~250 s for 75 tests (3.3 s per test) against ~37 s on Server (gap F20).
- Group matrix, run 2 (after the red checks): the same, plus the one `CanRenderSvgWithTwoWayBinding` failure above.
- Group matrix, run 3 (final, after the fix): passed 1333, failed 17, skipped 75, the same per configuration as run 1.
- Smoke: 31/31.
- Whole suite in static, server-global-prerender, auto-firstvisit-perpage-prerender, webview and standalone (for the host
  changes): 608 passed, 4 failed, 523 skipped; the failures are the known ones (CanAddAndRemoveEventHandlersDynamically,
  and RedirectionTest's #66118 row in static).
- Red checks (temporary mutations, run in server-global-prerender and webview, then restored):
  - CounterComponent always handling clicks: `CanAddAndRemoveEventHandlersDynamically` fails at the fence
    ("Current count: 2" instead of 1), also in WebView.
  - `IsFixed=false` on CascadingValueSupplier's `this`: the three CascadingValueTest tests fail at
    `#receive-by-interface-num-renders` ("3").
  - `@key` on RenderFragmentToggler's button that changes with the toggle: fails with "Element is not attached".
  - Prevented-scroll button focusing without `preventScroll`: fails (offset 0 → 9645).
  - App.razor without the CSS link: `CanRenderSvgWithScopedCSS` and the package test fail in the Web App.
  - parentNode reads in the large-markup tests: flat 1000, wrapped 0 (legacy range 0..10000). The flat case counts
    real reads; the wrapped case never reads a `p`'s parent, so it only catches a regression that starts to.
  - Without `@key` in KeyCasesTreeNode: CanInsert, CanInsertUnkeyed, CanDeleteUnkeyed and
    CanReorderInsertDeleteAndEdit fail; CanDelete and CanReorder still pass (positional reuse keeps every instance, so
    no node is new; same in legacy). Without `@key` in ReorderingFocusComponent: `CanRetainFocusWhileMovingTextBox`
    fails; `CanUpdateCheckboxStateWhileMovingIt` still passes (the diff patches the checkbox state positionally; same in
    legacy).
  - Not red-checked: `CanHandleClearedChild` (needs a Web.JS mutation of the #24707 guard).
- Process finding: restoring mutated files with `Copy-Item` kept their old timestamps, so the next incremental build
  skipped them and a whole matrix run used the mutated binaries. Touch restored files (or write them) before rebuilding.

## G2: Events

**Migrated** (55 of 56 legacy methods as tests, 65 cases; 1 mapped; 0 skipped; 0 failing). My count is 56 methods
(66 cases): EventTest has 26 methods (25 facts and a 3-row theory) and ServerEventTest one override. Every class has
`[RequiresInteractivity]`, so the tests run in the 18 interactive configurations.

- EventTest (26 methods, 28 cases) + ServerEventTest (1) → `EventTest`, 26 methods (28 cases), legacy names. The
  Server subclass's rerun of the base is the matrix. Its override of `EventDuringBatchRendering_CanTriggerDOMEvents`
  (quarantined on Server for #31195) → mapped to the same test, which now passes in every configuration (see
  Determinism).
  - `EventDuringBatchRendering_CannotTriggerJSInterop` branches on `PageRendererName`: WebAssembly expects "heap is
    currently locked"; Server (also Auto on a first visit) and WebView expect the .NET exception "There is no loaded
    assembly with the name 'SomeAssembly'". The hosts run in Development with `DetailedErrors`; the legacy server didn't,
    so it expected the sanitized "There was an exception invoking ...".
  - `MouseEnterAndMouseLeave_CanTrigger`, `PointerEnterAndPointerLeave_CanTrigger`: real mouse movement (`HoverAsync`)
    instead of the legacy synthetic `dispatchEvent`.
  - `DragDrop_CanTrigger`: asserts "dragstart,drop,". Legacy only checked that the output starts with "dragstart,"
    because drop didn't fire reliably with Selenium; Playwright's `DragToAsync` completes the drop.
  - `TouchEvent_CanTrigger`: a second browser context with `HasTouch` (`NewAppContextAsync(new() { HasTouch = true })`),
    `TapAsync`.
  - `InteractiveElementWithDisabledAttributeDoesNotRespondToMouseEvents`: `ClickAsync(new() { Force = true })`, because
    Playwright's actionability check waits for a disabled element to become enabled.
- EventBubblingTest 10/10 (11 cases), EventCallbackTest 1/1 (6 cases), EventCustomArgsTest 11/11, EventFlagsTest 6/6
  (8 cases): same class and method names.
- `InputFocusTest` (the class in InputActionsTest.cs) 1/1 → `InputFocusTest` (file named after the class). It also
  asserts that all 8 input groups exist; legacy only waited for the first.

**Scenarios:** `Events/` holds the components of all Event* classes (`/events/<name>`, for example
`/events/event-bubbling`, `/events/event-callback-cases`), with EventCallbackCases' children next to it. The custom event
types keep a namespace of their own (`BlazorE2E.Scenarios.Events.CustomEventTypes`), which the page imports with
`@using`, like BasicTestApp. `Forms/InputFocusComponent.razor` (`/forms/input-focus`) starts the `Forms` area for G4.
Scenario edits (all for testability or hosts):

- EventBubblingComponent renders its four options (`#options-state`), EventCustomArgsComponent its two custom keydown
  flags (`#custom-keydown-flags`), so tests can wait until the page has a flag (see Determinism).
- EventCustomArgsComponent: the inline `<script>` with globals (`setDotNetObjectReferenceForEventArgs`, ...) became the
  collocated module `EventCustomArgsComponent.razor.js`, which adds click handlers to the two buttons (`@ref`). The
  buttons are disabled until the module has set them up, so Playwright's click waits for it. Legacy raced here: it set
  the .NET object reference from `OnAfterRenderAsync` and never waited for it. An inline script would also run again
  when the interactive render replaces the prerendered one (and throw on the `let` redeclaration).
- EventPreventDefaultComponent: `Task.Delay(250)` ("to give time for default action") → `Task.Yield()`; the test checks
  that Blazor canceled the submit event instead.
- LaggyTypingComponent keeps its `Thread.Sleep(100)` (the lag is the scenario), with a comment.
- Dropped the unasserted `Console.WriteLine(JsonSerializer.Serialize(e))` of MouseEventComponent and TouchEventComponent.
- The custom elements of BasicTestApp's global scripts moved to the scenarios' JavaScript initializer (Infrastructure).

**Skipped:** none.

**Failing (framework bugs):** none.

**Library API friction and proposals:**

- Waiting until the app has handled an event (G1's proposal): G2 confirms the need. Without waiting for the rendered
  flag, `EventBubblingTest.PreventDefaultCanBlockKeystrokes` failed in 13 of 40 runs (Server, Auto first visit, WebView):
  the keystroke reached the browser before the render that set `@onkeydown:preventDefault`. G2 needed 6 rendered flags
  in 2 scenarios, 6 fences for "this event wasn't dispatched", and a wait per keystroke in
  `EventDuringBatchRendering_CanTriggerDOMEvents`. A page-level `Task IPage.WaitForBlazorEventsHandledAsync(TimeSpan?
  timeout = null)` would replace all of them with one call after the action, including the absence checks (a wrongly
  dispatched handler would be pending). Feasibility: every renderer dispatches through
  `DotNet.DotNetObject.prototype.invokeMethodAsync('DispatchEventAsync', ...)` (`WebRendererInteropMethods.dispatchEvent`;
  `DotNet` is a global in all three scripts), whose promise settles after the handler's task, and Server and WebView
  send the handler's render batches before the completion. WebAssembly defers a dispatch raised during a batch until the
  heap unlocks, still before control returns. Recommendation: implement it (variant (b) of G1) before G3 (binding),
  which types and toggles in the same way; keep the rendered counters as the documented fallback.
- Checking that Blazor canceled a browser event: tests read `defaultPrevented` from a window listener, which runs after
  Blazor's listener on the document (`EvaluateHandleAsync` returning a promise or an array, then `WaitForFunctionAsync`).
  It replaced a fixed delay (submit) and a "scrolled less than 3 px" read (wheel). It's ~6 lines per test. Proposal:
  `Task<IBrowserEventRecorder> IPage.RecordBrowserEventsAsync(string eventType)` with `Task<BrowserEventRecord>
  WaitForEventAsync()` exposing `DefaultPrevented` and `Cancelable`. Recommendation: guidance until a later group (G4,
  G8, G10 form submits) needs it repeatedly.
- Per-test browser context options: `GetContextOptions()` is per class, so the touch test creates a second context and
  page and navigates with `GotoAndWaitForBlazorReadyAsync`, because `NavigateToScenarioAsync` only uses `Page`.
  Proposal: a `TestOptionAttribute` for context options, for example `[BrowserContextOption(nameof(BrowserNewContextOptions.HasTouch), true)]`
  or typed `[HasTouch]`, applied when the library creates `Context` (consistent with `[BlazorStartOption]`). Variant: a
  `GetContextOptions(UITestCase)` overload. Recommendation: the attribute. Suite: `NavigateToScenarioAsync(IPage, ...)`.
- Playwright's `PressAsync`/`PressSequentiallyAsync` on an input that isn't focused focus it and reset the caret to the
  start (`setSelectionRange(0, 0)` in its injected `focusNode`); Selenium's `SendKeys` typed at the end. Typing into an
  input again after focus moved elsewhere inserts at the start ("ca" instead of "ac"). Workarounds: `FocusAsync()` (keeps
  the selection) and then `Page.Keyboard.PressAsync`, or press End first when End has no handler. `FillAsync` replaces
  the value and isn't affected. Guidance for G3 and G4, not a library issue.
- An input that the app moves (`EventDuringBatchRendering`'s list reversal) needs an `ElementHandle`; the locator
  `#reversible-list input` resolves to the other item's input after the move (G1's technique).
- The hosts' `DetailedErrors` changes error texts that legacy tests expect (see above); relevant for G6 (interop).

**Infrastructure changes** (suite only; no library changes):

- `BlazorE2E.Scenarios/wwwroot/BlazorE2E.Scenarios.lib.module.js`: the scenarios' JavaScript initializer. It defines
  the two custom elements of BasicTestApp's global scripts (`custom-web-component-data-from-attribute`,
  `custom-web-component-performing-js-interop`) before Blazor starts. All three scripts honor it with no host code:
  `blazor.web.js` reads it from the `Blazor-Web-Initializers` comment that the server emits, `blazor.webassembly.js`
  from the boot config's `libraryInitializers`, and `blazor.webview.js` from `_framework/blazor.modules.json`, which the
  SDK generates for the WebView host. It exports `beforeWebStart` (blazor.web.js) and `beforeStart` (the others);
  `blazor.web.js` ignores an initializer with only classic callbacks, with a warning. README "Adding a scenario" got a
  bullet for it. The whole suite in 5 configurations still passes with it (Validation).

**Determinism techniques:**

- Rendered flags: tests wait for `#options-state` / `#custom-keydown-flags` after a toggle; EventFlags' toggle buttons
  already render their state in the same batch as the flag. Without the wait: 13/40 failures (above).
- Fences for "the event wasn't dispatched": a later event with a visible effect, since Blazor dispatches events in the
  order the browser fires them and the app handles them in order. A click on `#button-without-onclick` (logs "parent
  onclick") in NonBubblingEvent ×2, PreventDefaultWorksOnTarget, PreventDefault_WorksOnAncestorElement; a focus fence in
  StopPropagation, whose click fence is inside the element that stops propagation; the toggle in
  `OnClick_WithStopPropagationEnabled_DoesNotPropagateToParent`; legacy's own fence in
  InteractiveElementWithDisabledAttribute. `ClearLogAsync` waits for the empty log, which also fences an earlier toggle.
- No fence needed where the order makes an exact match impossible: in
  `CanAliasBrowserEvent_StopPropagationIndependentOfNativeEvent`, a wrongly dispatched variant would precede the last
  expected line.
- `defaultPrevented` at a window listener for submit and wheel (above); then `scrollTop` is exactly 0.
- Synchronous browser default actions read right after the action: focus on mousedown (EventFlags), the revert of a
  checkbox whose click was canceled, the character of a keydown that was canceled.
- Scrolling: `WaitForFunctionAsync("div => div.scrollTop >= 200")`.
- `EventDuringBatchRendering_CanTriggerDOMEvents`: waits for each change line before the next keystroke (the input lost
  focus and moved, so each keystroke is End + key on the element handle). Typing without the waits failed in WebView
  ("value a" missing: the second key arrived before the reversal), the #31195 race; Server didn't reproduce it in that
  run.
- Delays: EventPreventDefault `Task.Delay(250)` → `Task.Yield()`; LaggyTyping keeps `Thread.Sleep(100)`.

**Flakiness:** nothing intermittent: 2 full matrices and 5 extra runs of the group on server-global-prerender,
server-perpage-noprerender, auto-firstvisit-global-noprerender, auto-firstvisit-perpage-prerender and webview (1,625
test runs) passed.

**Validation:**

- Clean build (0 warnings, 0 errors).
- Group matrix, run 1 and final run: passed 1170, failed 0, skipped 65. static: 0/0/65; each of server ×4,
  webassembly ×4, auto ×8, standalone, webview: 65/0/0. 7.2 min with 6 in parallel; WebAssembly configurations take
  ~215 s (3.3 s per test), Server ~35 s.
- Flakiness runs: 5 × 5 configurations, 1,625 passed.
- Smoke: 31/31.
- Whole suite in static, server-global-prerender, auto-firstvisit-perpage-prerender, webview and standalone (for the
  JavaScript initializer): 868 passed, 4 failed, 588 skipped; the failures are the known ones
  (`CanAddAndRemoveEventHandlersDynamically` ×3, #69459; RedirectionTest's #66118 row in static).
- Red checks (temporary mutations, run in server-global-prerender, webassembly-global-noprerender and webview, then
  restored and verified by hash):
  - Form 1 without `@onsubmit`: `PreventDefault_AppliesToFormOnSubmitHandlers` fails (the page navigates).
  - Parent `@onfocus` → `@onfocusin` (bubbles): both NonBubblingEvent tests fail at their fence.
  - Intermediate element's `stopPropagation` fixed to false: `StopPropagation("intermediate")` fails at the focus
    fence ("target onclick, parent onclick, target onfocus"); the target row passes.
  - Checkbox `preventDefault` false: `PreventDefaultWorksOnTarget` fails.
  - EventFlags: wheel `preventDefault` false → the wheel test fails at `defaultPrevented`; mousedown `preventDefault`
    false → both DoesNotFocus rows fail; `stopPropagation` false → the stopPropagation test fails at the fence.
  - Custom keydown flags fixed to false: `PreventDefaultOnNativeEvent` (value "ab") and
    `StopPropagationIndependentOfNativeEvent` fail.
  - `#disabled-button` enabled: both button rows fail at the legacy fence.
  - Web.JS: `BrowserRenderer.insertElement` inserting the element before applying its attributes (rebuilt Web.JS and
    the suite): `RenderAttributesBeforeConnectedCallBack` fails ("failed") in server-global-prerender,
    webassembly-global-noprerender, standalone and webview, which also shows that the initializer defines the element
    before Blazor creates it in every host. Restored, Web.JS rebuilt, `git diff` clean, the test passes again.
- Not red-checked: the Playwright input tests (focus, mouse, pointer, drag, touch, dialog, clipboard/progress/error),
  whose expected text can only appear when the event is handled.

## G3: Binding

**Migrated** (71 of 71 legacy methods, 71 cases; 0 skipped; 0 failing). `BindTest` has `[RequiresInteractivity]`, so the
tests run in the 18 interactive configurations.

- BindTest (71) + ServerBindTest (rerun on Server) → `BindTest`, 71 methods, legacy names. The Server subclass is the
  matrix. Repeated shapes go through private helpers (for example `CanBindNullableTextboxAsync`,
  `CanBindTextboxWithInvalidValueAsync`, `CanBindDateFieldPreservedWhenClearedAsync`), not data rows, so each legacy
  method keeps its own test.
- Step mapping:
  - Selenium `Clear()` fires change (WebDriver's clear focuses, empties, and blurs) → `FillAsync("")` + Tab. Typing a
    value and `\t` (with or without `Ctrl+A`) → `FillAsync(value)` + Tab (`ChangeAsync` helper).
  - Typing that appends to the re-rendered value ("0" + "42" → "042", "0.01" + "2A") → `FocusAsync` + End + keyboard,
    after waiting for the re-render (G2's caret finding).
  - The nullable tests' `Clear()` on an empty field changed nothing (no change event); dropped.
  - `ApplyInputValue` (script sets the value and dispatches `change`) → `FillAsync`, which does the same for
    date/time/month/datetime-local fields. It needs the browser's normalized value and throws "Malformed value"
    otherwise: legacy `2000-01-02T04:05:00` → `2000-01-02T04:05`, the value the app received in legacy too.
  - Legacy parsed dates and compared them (server and client formatted differently). Now the culture is pinned and the
    tests expect the exact text (any kind of space, as GlobalizationTest), and the fields' exact normalized values
    (`1985-03-04T00:00`, `0001-01-01T08:05` for TimeOnly in datetime-local). A DateTimeOffset that the app parsed without
    an offset gets the app's local offset: any offset is accepted (legacy compared `.DateTime`).
  - `SelectElement.SelectedOption.Text` → `Expect(select.Locator("option:checked")).ToHaveTextAsync(...)`.
- `[ScenarioCulture("en-US")]` on the class: the values that the tests type (`01/02/2000`) and the displayed formats
  assume en-US. Legacy used the machine's culture on the server and the browser's in WebAssembly. One app instance per
  configuration for the class.
- Kept as in legacy: `CanBindTextboxNullableDateTimeOffsetWithFormat` uses `#textbox-nullable-datetimeoffset` (no
  format), apparently a copy-paste; the scenario's `#textbox-nullable-datetimeoffset-format` stays untested.
- Legacy `CanBindTextboxGenericGuid` says that clearing doesn't update the value "because it's not convertable". The
  binder sets `default` for an empty string (`EmptyStringHandling.SetDefault`), which is `Guid.Empty`, the initial value,
  so the step can't tell the two apart. Ported as is, with a fence (below).

**Scenarios:** `Binding/BindCasesComponent.razor` (`/binding/bind-cases`) and `Binding/BindGenericComponent.razor`;
`BindMethods.cs` (a tooling workaround) not ported. One edit: a fence (`#bind-fence` button, `#bind-fence-count`).

**Skipped:** none.

**Failing (framework bugs):** none.

**Library API friction and proposals:**

- Waiting until the app has handled an event (G1/G2 proposal): new evidence. G3 needed a fence in 3 tests: typing
  without committing must not update the value (`CanBindTextbox_InitiallyBlank`, `CanBindTextArea_InitiallyBlank`), and
  a change that leaves the value unchanged (`CanBindTextboxGenericGuid`). With `@bind:event="oninput"` (and a Guid
  setter that changes the value) mutated in and the fence removed, the tests still passed in 4 of 40 runs (WebView
  twice for typing, Server twice for the Guid); with the fence, 0 of 6. New: the fence itself can disturb what it
  guards. A real click on a fence button blurs the field and fires `change`, so the test must use
  `DispatchEventAsync("click")`. `IPage.WaitForBlazorEventsHandledAsync()` needs no interaction, so it avoids this.
  Most other "nothing changed" checks in G3 have a natural positive signal (below), so the need here is smaller than in
  G2.
- Committing a field's value: three implementations in the suite now: KeyTest and GlobalizationTest
  (`FillAsync` + `DispatchEventAsync("change")`, no blur), BindTest (`FillAsync` + Tab, a real blur). Playwright's
  `FillAsync` fires only `input` for text/number/textarea, but `input` and `change` for date-like inputs; Selenium's
  `Clear()` fired `change`. Proposal: an extension in Components.Testing, `Task ILocator.ChangeValueAsync(string value,
  LocatorFillOptions? options = null)`: fills, then blurs the field (`change` the way a user commits) unless the input
  type already committed (date-like). Variants: (a) suite helper per class (today); (b) shared suite helper in
  `Infrastructure`; (c) library extension. Recommendation: (b) now, (c) if G4 (InputText/InputNumber/InputDate) needs it
  as much.
- Exact-text matching with ICU spaces: `ToHaveTextAsync(string)` normalizes whitespace, `ToHaveValueAsync(string)` doesn't,
  and en-US times contain U+202F. BindTest copies GlobalizationTest's any-space regex (`Text`, `WithAnyOffset`).
  Proposal: move them to a shared suite helper (`Infrastructure/TextPatterns`). Small suite change; not done to keep
  GlobalizationTest untouched.
- Culture: tests whose input or expected text is culture-specific should pin it. Proposal: `[assembly:
  ScenarioCulture("en-US")]` so no test depends on the machine or browser culture (GlobalizationTest's class attribute
  overrides it). Same number of app instances. Needs a check that WebAssembly loads the en-US data in every host
  (`applicationCulture`), which GlobalizationTest already covers.
- Framework behavior worth knowing (not a bug): a field bound without `@bind` (manual `value=` + `@onchange`, like
  BindGenericComponent) isn't re-rendered to the bound value after a change that leaves the value unchanged:
  `RenderTreeUpdater.UpdateToMatchClientState` only patches attributes that `SetUpdatesAttributeName` marks, which only
  `@bind` emits. So a field's restore is a usable signal only with `@bind`.

**Infrastructure changes:** none in the library or the hosts. Scenario port only.

**Determinism techniques:**

- Positive signal for "the value was preserved/reverted": after a change that the binder rejects (non-nullable
  date cleared, invalid text), the framework patches the client's value into the previous render tree
  (`EventFieldInfo`), so the re-render writes the old value back into the field. The tests wait for the field to show
  it again, and the displayed value and mirror render in the same batch. About 30 "preserved when cleared" and
  "invalid value reverted" steps use it.
- Fence: `DispatchEventAsync("click")` on `#bind-fence` (no focus change), then `#bind-fence-count` is "1"; events are
  handled in order, so earlier input/change events have rendered.
- Every interaction waits for the previous render first (for example "0" in the field before typing "42"), so a late
  render can't overwrite typed text (G1's SVG race).
- Clock: time fields bound to DateTime keep today's date, and values parsed without a year get the current year, from
  the app's clock; the test computes `DateTime.Today` too. A run across midnight (or New Year) could fail; legacy had
  the same. No legacy sleeps in BindTest.

**Flakiness:** nothing intermittent: 2 full matrices, 5 extra runs on server-global-prerender,
server-perpage-noprerender, auto-firstvisit-global-noprerender, auto-firstvisit-perpage-prerender and webview (1,775
test runs) passed.

**Validation:**

- Clean build (0 warnings, 0 errors).
- Group matrix, run 1 and final run: passed 1278, failed 0, skipped 71. static: 0/0/71; each of server ×4,
  webassembly ×4, auto ×8, standalone, webview: 71/0/0. 8.6 min with 6 in parallel; WebAssembly configurations take
  ~250 s (3.5 s per test), Server ~48 s.
- Flakiness runs: 5 × 5 configurations, 1,775 passed.
- Smoke: 31/31.
- Red checks (temporary scenario mutations, run in server-global-prerender, webassembly-global-noprerender and webview,
  then restored and verified by hash); each failed exactly its test, at the expected assertion, in all three:
  - `@bind:event="oninput"` on `#textbox-initially-blank`: `CanBindTextbox_InitiallyBlank` fails after the fence
    ("Changed value").
  - Guid setter that turns `Guid.Empty` into another Guid: `CanBindTextboxGenericGuid` fails after the fence.
  - Invalid-input decimal bound as `string`: `CanBindTextbox_Decimal_InvalidInput` fails at the revert ("0.012A").
  - `DateTime?` for the time field's DateTime: `CanBindTimeTextboxDateTime` fails at the restore ("").
  - `step="1"` on the default-step TimeOnly field: `CanBindTimeDefaultStepTextboxTimeOnly` fails ("08:05:30").
  - The same first two mutations with the fences removed: 4 of 40 runs passed (above).

## G4: Interactive forms

**Migrated** (60 of 60 legacy methods, 61 cases; 0 skipped; 0 failing). Every class has `[RequiresInteractivity]`, so
the tests run in the 18 interactive configurations.

- FormsTest (44 methods, 45 cases) + ServerFormsTest (rerun on Server) → `FormsTest`, 44 methods (45 cases), legacy
  names. The Server subclass is the matrix. Mutating-setter tests that only differ by field share a private helper.
- FormsInputDateTest (7) → `FormsInputDateTest`, 7 methods, including
  `InputDateInteractsWithEditContext_TimeInput_Step`, which legacy skipped for #38471 (closed, not planned): it passes
  now in every configuration, with or without waits between keystrokes. Legacy ran the class on WebAssembly only
  (flaky on Server, #35018/#34884); it now runs everywhere (see Determinism).
- AsyncFormValidationTestBase (9) + WebAssemblyAsyncFormValidationTest + ServerAsyncFormValidationTest (they only chose
  the renderer) → `AsyncFormValidationTest`, 9 methods, legacy names.
- Step mapping:
  - `SendKeys("text\t")` → `ChangeValueAsync(whole value)` (fill + blur; new suite helper, below). Selenium appended to
    the field's text, so tests enter the value the field had then (`"123"` + `"e100"` → `"123e100"`). `Clear()` (+ tab)
    → `ChangeValueAsync("")`.
  - `SelectElement.SelectByIndex/ByValue` on multiple selects (one change per option) → one `SelectOptionAsync` with
    the whole selection. Unasserted intermediate selections are dropped; where two selections follow each other, the
    test waits for the first one's render.
  - Legacy sorted message texts and dropped empty ones. Playwright's `ToHaveTextAsync(string[])` is ordered, so the
    tests expect the DOM order (fields in the order they first got a message:
    `EditFormWorksWithDataAnnotationsValidator` expects "You must accept the terms", "Please choose a username"), and
    filter visible messages (see findings).
  - `CanHaveModelLevelValidationErrors`: `FillAsync` + a real click on submit, whose blur commits the value (legacy
    relied on the same blur; its `Clear()` change in between isn't asserted and is dropped).
  - `CannotSubmitEditFormSynchronouslyAfterItWasRemoved`: legacy clicked Remove (the handler slept 1 s on the server),
    then Submit, and on WebAssembly passed by catching `NoSuchElementException`. Now one `Page.EvaluateAsync` clicks
    both in the same browser task, so the page dispatches both events before any render; the test asserts per renderer
    whether Submit was still there (WebAssembly: no, the first click rendered synchronously; Server and WebView: yes),
    then passes a fence and checks that `#last-callback` never appeared. Server and WebView skip the submit: handler
    IDs stay registered until the client acks the batch, and the event targets a disposed component.
  - `NavigateOnSubmitWorks`: the force-load target is the `nav` scenario (was BasicTestApp's root); the test checks
    `RunAndWaitForBlazorNavigationAsync` → `FullPageLoad` and the target's content.
  - `InputRadioGroupWithoutNameInteractsWithEditContext` ("retained as their values change"): `ElementHandle`s plus
    `isConnected` at the end (G1's technique). `InputSelectIgnoresMultipleAttribute`: the `multiple` JS property, and
    it waits for `#selected-ticket-class` before counting selected options (legacy counted right after selecting).
  - The async DataAnnotations tests also check which validation path the component uses (`#validation-path`:
    "Validator" or "MEV"); legacy couldn't tell them apart.

**Scenarios:** `Forms/` (`/forms/<name>`): SimpleValidation, TypicalValidation (+ CustomFieldCssClassProvider),
ValidationComponentDI, NotifyPropertyChangedValidation, DisplayName (+ `FormsResources.resx` with the neutral
ProductName and a public `TestResources` wrapper; no fr resources), InputRadioParentImplementsIHandleEvent (`?n=`),
InputRange, InputsWithMutatingSetters (+ InputWithCustomValueParser), InputsWithoutEditForm, ModelLevelValidation,
SelectVariants (+ MyOption) and NavigateOnSubmit (both at BasicTestApp's root before), AsyncValidation,
DataAnnotationsValidator, DataAnnotationsValidatableInfo (+ AsyncDataAnnotationsForm, the models, AsyncValidationGate).
`EventFence.razor` at the RCL root (shared). Edits:

- `<EventFence />` in SimpleValidation, TypicalValidation and InputRadioParentImplementsIHandleEvent.
- SimpleValidation: `Thread.Sleep(1000)` in RemoveForm removed (the test dispatches both events in one task instead).
- TypicalValidation `TriggerAsyncValidationError`: `Task.Delay(500)` → `Task.Yield()`, and the message is added on the
  dispatcher (`InvokeAsync`); legacy added it to the (not thread-safe) store from the thread pool, which the delay hid.
- AsyncValidationGate: scoped instead of singleton (legacy: "E2E parallelization is disabled, so a single instance per
  app is safe"); tests share apps and run in parallel here. Each circuit, WebAssembly app and web view page gets one.
- AsyncValidationComponent: the field validator validates the value it started with (it read `_model.Username` after
  the gate, so a superseded validation saw the new value and the supersession test passed without cancellation; see
  red checks), and renders `#settled-field-validations` (incremented in a `finally`, with a render).
- AsyncDataAnnotationsForm: `#validation-path` from `ValidationOptions.TryGetValidatableTypeInfo(Model.GetType())`.
- MEV path: the validation source generator runs in the scenarios RCL and intercepts `services.AddValidation()` in
  `AddScenarioServices`, so every host registers the generated resolver. Legacy needed a resolver bridge
  (`AsyncValidationResolver`) because the TestServer couldn't generate one for BasicTestApp's types; dropped.

**Skipped:** none.

**Failing (framework bugs):** none. Findings:

- Likely framework bug (no test fails on it): ValidationMessage and ValidationSummary choose their markup with
  `AssignedRenderMode is not null` (interactive) vs null (static SSR client-side validation, #66441/#67324).
  Standalone WebAssembly and WebView apps are interactive but have no assigned render mode, so they get the static SSR
  markup: an empty `<div class="validation-message" data-valmsg-for data-valmsg-replace hidden>` per ValidationMessage
  without messages, and an always-present summary `<ul class="validation-errors validation-summary-valid" hidden
  data-valmsg-summary>`. #67324 says "Interactive render modes emit exactly the .NET 10 output", and it changed legacy
  FormsTest's message accessor to drop empty texts, which hides this. InputBase's static-only `RenderedFieldRegistry`
  registration keys on the same check. Evidence: in the first run, 21 FormsTest/FormsInputDateTest tests failed in
  WebView only (`['', 'The RenewalDate field must be a date.']`; the email field's placeholder counted as a message).
  The tests now check the messages the user sees (`Filter(new() { Visible = true })`), like legacy. No matching issue
  found. Proposal: key on `RendererInfo.IsInteractive`, and add a test that interactive renderers emit no
  `data-valmsg-*` attributes.
- For G10: AsyncValidationGate is now registered on the Blazor Web App server too, so a static SSR form with these
  models would wait for it forever (`WaitForGateOrYieldAsync`). AsyncValidationStaticSsrTest uses the same models in
  legacy; G10 must not resolve the gate during static rendering, or use its own models.

**Library API friction and proposals:**

- Waiting until the app has handled an event (G1–G3 proposal): strongest evidence so far. Without a wait after each
  keystroke, `InputDateInteractsWithEditContext_DateTimeLocalInput_Step` failed 5 of 5 runs in each of
  server-global-prerender, server-perpage-noprerender, auto-firstvisit-global-noprerender and webview (value
  `0970-11-11T11:42:06` instead of `1970-11-11T11:42:16`: a render that sets the field's value restarts the part being
  typed), and passed on WebAssembly. That is the legacy Server flakiness (#35018, #34884) that restricted the class to
  WebAssembly, now deterministic. With a fence after every keystroke: 0 failures in all runs. FormsInputDateTest passes
  about 210 fences per run, and 4 FormsTest tests use fences for absence checks.
  `IPage.WaitForBlazorEventsHandledAsync()` would replace all of them. Limitation to record: work that continues after
  its event handler (async validators that a gate releases, timers) still needs a scenario signal
  (`#settled-field-validations` here); the page-level wait only covers dispatched events.
- Shared fence, G1's variant (a) generalized: `EventFence.razor` (RCL root) + `page.PassEventFenceAsync()` (suite
  `Infrastructure/EventFenceExtensions`): reads the count, dispatches a click (no focus change), waits for count + 1.
  Later groups drop it into a scenario instead of writing their own (G3's `#bind-fence` not rewritten). README bullet.
- Committing a field's value: suite helper `Infrastructure/FormFieldExtensions.ChangeValueAsync(this ILocator field,
  string value)` = `FillAsync` + `BlurAsync`; 43 call sites in G4. Checked with a change listener: a date field fires
  one `change` (Playwright's own), a text field fires `change` on the blur, and re-entering the same text fires none, as
  for a user. Blur rather than Tab: it doesn't depend on tab order or move the focus into another field. Recommendation:
  move it to the library as `Task ChangeValueAsync(this ILocator field, string value, LocatorFillOptions? options =
  null)` (G3's proposal); G1–G3's ad-hoc variants then migrate to it.
- Browser locale: `BrowserNewContextOptions.Locale` doesn't change Chromium's date/time field layout. Probe with a
  de-DE context: `navigator.language` was de-DE, but typing 02/03/2000 gave `2000-02-03` and 01 02 P gave `13:02`
  (month first, 12-hour: the browser process's locale). The legacy values are symmetric (01/01, 11/11) and give the
  same values with 24-hour times, so the tests only assume a month- or day-first layout; a year-first browser locale
  would break them, as in legacy. Proposal: pin the browser's locale at launch (`--lang=en-US` in the Playwright launch
  options of the runsettings), since it's per browser process, not per test. Not done.
- Hidden markup in lists: `ILocator.Filter(new() { Visible = true })` (Playwright 1.51+) replaces Selenium's empty-text
  filtering. Playwright has no unordered list assertion; legacy sorted texts.

**Infrastructure changes** (suite only; no library changes):

- `BlazorE2E.Scenarios.csproj`: the validation source generator as an analyzer, and `InterceptorsNamespaces` with
  `Microsoft.Extensions.Validation.Generated`. Without the `AddValidation` call the RCL doesn't build (ASP0038:
  `[ValidatableType]` has no effect without it).
- `AddScenarioServices`: `AddValidation()` (intercepted), scoped `AsyncValidationGate`, transient
  `ValidationComponentDI.SaladChef`. Every host gets them; the whole suite in 5 configurations still passes.
- `EventFence.razor`, `Infrastructure/EventFenceExtensions.cs`, `Infrastructure/FormFieldExtensions.cs`; README
  "Adding a scenario" bullet for the fence and scoped per-test services.

**Determinism techniques:**

- Per-keystroke fence for the date/time fields (above). Legacy `SetDate` (click, ArrowLeft ×3, keys) and `ClearDate`
  (click, Ctrl+A, Delete, Tab) are kept; Selenium `Clear()` on a date field → `ClearAsync` + `BlurAsync` (Selenium's
  clear blurs; without the blur the focus stayed in the last part and the next keystrokes went there).
- Fences for absence: "editing doesn't validate" (legacy `Task.Delay(500)`), the removed form's submit (legacy
  `Task.Delay(1000)`), an InputNumber change that leaves the field invalid (no visible change), and the radio states
  after a click in the IHandleEvent case (the browser checks the radio itself, so only the fence shows the app's
  render).
- Positive signals elsewhere: the field's class (`modified valid` ↔ `modified invalid`), the summary's messages (same
  render as the field's ValidationMessage), `#username-pending` disappearing (the framework documents that the outcome
  is visible when pending clears), `#settled-field-validations`, the submission log.
- Gates: AsyncValidationComponent's own TaskCompletionSource buttons (legacy), the scoped AsyncValidationGate.
- Delays replaced: scenario `Thread.Sleep(1000)` (removed) and `Task.Delay(500)` (→ `Task.Yield()` + dispatcher); test
  `Task.Delay(500)` and `Task.Delay(1000)` (→ fences).

**Flakiness:** nothing intermittent: 2 full matrices and 5 extra runs of the group on server-global-prerender,
server-perpage-noprerender, auto-firstvisit-global-noprerender, auto-firstvisit-perpage-prerender and webview (1,525
test runs) passed. Legacy's Server flakiness is deterministic without the fences (above).

**Validation:**

- Clean build (0 warnings, 0 errors).
- First runs (3–4 configurations) found the WebView placeholders, the message order, and the date `Clear` focus.
- Group matrix, run 1 and final run: passed 1098, failed 0, skipped 61. static: 0/0/61; each of server ×4,
  webassembly ×4, auto ×8, standalone, webview: 61/0/0. 7.8 min with 6 in parallel; WebAssembly configurations take
  ~230 s (3.8 s per test), Server ~43 s.
- Flakiness runs: 5 × 5 configurations, 1,525 passed.
- Smoke: 31/31.
- Whole suite in static, server-global-prerender, auto-firstvisit-perpage-prerender, webview and standalone (for the
  RCL generator and services): 1396 passed, 4 failed, 720 skipped; the failures are the known ones
  (`CanAddAndRemoveEventHandlersDynamically` ×3, #69459; RedirectionTest's #66118 row in static).
- Red checks (temporary mutations, run in server-global-prerender, webassembly-global-noprerender and webview, then
  restored and verified by hash):
  - `[ValidatableType]` removed from MevPathModel: both MEV tests fail at `#validation-path` ("Validator"). Removing
    the `AddValidation` call instead breaks the build (ASP0038).
  - Field validator ignoring its cancellation token: `AsyncFieldValidation_ReeditWhilePending_SupersedesPriorValidation`
    passed with the legacy validator (it read the model's current value), and fails ("Username is taken" shown) after
    the scenario edit, in all three.
  - Submit clicked before Remove (test mutation): `CannotSubmitEditFormSynchronouslyAfterItWasRemoved` fails (Server,
    WebView: `#last-callback` after the fence; WebAssembly: the per-renderer assertion).
  - SimpleValidation's checkbox validating on change (`@bind:after` ValidateAsync):
    `EditFormWorksWithDataAnnotationsValidator` fails after the fence.
  - No per-keystroke fences: 20 of 175 date-test runs failed (above; also run in server-perpage-noprerender and
    auto-firstvisit-global-noprerender).
  - de-DE context locale: the date tests still pass (the probe above explains why).

## G5: Head, sections, error UI

**Migrated** (22 of 22 legacy methods, 23 cases; 0 skipped; 0 failing). Same class and method names.

- HeadModificationTest 5/5, `[RequiresGlobalInteractivity]` (new condition): global Server, WebAssembly and Auto (8),
  standalone, WebView. Not with `PerPage`: the Web App renders `HeadOutlet` with the global render mode only, so an
  interactive page can't change the head (prerendering still puts its title in the static head).
  - "Changing a PageTitle/HeadContent that isn't the most recent one has no effect" → `<EventFence />` in the scenario;
    the section outlet renders in the same batch as the change.
  - `CanFallBackToDefaultTitle`: the hosts now share a default title ("Blazor E2E scenarios"; legacy "Basic test app").
  - `HeadContentGetsAppendedToEndOfHead`: legacy `head.lastChild === meta` → the last *element*, ignoring
    `<link rel="prefetch">`. The Web App renders HeadOutlet where App.razor puts it, followed by a whitespace text node
    (only `head::after` appends); with Auto on a first visit, blazor.web.js appends prefetch links for the background
    WebAssembly download after the head content. Both made the legacy assertion fail.
- HeadModificationPrerenderingTest 1/1, `[RequiresServerSideRendering]` + `[RequiresGlobalInteractivity]`: the 4 global
  prerendered configurations. Legacy's `DeferredComponentContentStartup` (Razor Pages host, `autostart=false`, a "load
  boot script" button) → `NavigateToScenarioAsync(url, assertServerRenderedOutput)`, which holds the Blazor script. The
  SVG `<title>` that must survive was static in legacy's layout; the hosts have no static body content in Blazor's
  region, so the test inserts it into `body` while the script is held. Playwright's text assertions ignore the head
  (`ToHaveTextAsync` on `head > title` gave ''), so the test uses `ToHaveTitleAsync` and counts.
- SectionsWithCascadingParametersTest 7/7, SectionsWithErrorBoundaryTest 6/6, `[RequiresInteractivity]`.
  `ComponentThatThrowsException` throws `InvalidOperationException` with its own message (legacy `new Exception()`), for
  a specific `[AllowErrors]`: error boundaries log to the browser console, or with WebView to the app's log.
- ErrorNotificationTest 2/2 + ServerErrorNotificationTest (rerun) → ErrorNotificationTest, `[RequiresInteractivity]`.
  Legacy names are swapped (`_Dismiss` reloads, `_Reload` dismisses); kept and commented. Legacy checked "no button"
  after the reload (BasicTestApp's root page); now `RunAndWaitForBlazorNavigationAsync` → `FullPageLoad`, same URL,
  error UI hidden again, the button back. The browser error is awaited; the circuit's server error is `[AllowErrors]`.
- StartupErrorNotificationTest 1/1 (2 rows), `[RequiresWebAssembly]` (new condition): WebAssembly (4), Auto returning
  visit (4), standalone; legacy ran standalone only. `Page.GotoAsync` (the page never becomes ready), then the error UI
  and the console error.

**Scenarios:** `Head/HeadModification` (`/head/head-modification`, + EventFence), `Sections/SectionsWithCascadingParameters`,
`Sections/SectionsWithErrorBoundary` (+ children), `ErrorNotification/ErrorComponent` (`/error-notification/error`),
`ErrorNotification/StartupErrors`.

**Skipped:** none.

**Failing (framework bugs):** none.

**Findings:**

- The error UI lived in ScenarioLayout, which Blazor renders, so it didn't exist when the app fails to start (standalone,
  global interactivity without prerendering). Moved to the hosts. The Blazor Web App template has the same shape (error
  UI in MainLayout); by the same reasoning, a global WebAssembly app without prerendering shows no error UI when `Main`
  throws (not verified on the template).
- blazor.web.js calls `showErrorNotification` for a failing `Main` in the Blazor Web App too (`callEntryPoint` is
  shared), so the test runs in the Web App's WebAssembly configurations.

**Library API friction and proposals:**

- `[AppConfiguration]` can't reach WebAssembly code, so making `Main` fail needed a query string that the WebAssembly
  hosts read (`?startup-error=sync|async`, `StartupErrors.ThrowIfRequestedAsync`). Proposal: a per-test option for the
  WebAssembly runtime, `[WebAssemblyEnvironmentVariable("NAME", "value")]`, which the library applies through the start
  options it already controls (`webAssembly.configureRuntime` → `dotnet.withEnvironmentVariable`; `configureRuntime` for
  blazor.webassembly.js), read with `Environment.GetEnvironmentVariable`. Variants: query strings in scenarios (today;
  per page, visible in URLs); `[BlazorStartOption]` values read by a JS initializer (JSON only, needs script).
  Recommendation: the attribute, if G17 (WebAssembly configuration and environment) needs the same.
- `WaitForFunctionAsync` fails with only "Timeout 30000ms exceeded"; finding why `HeadContentGetsAppendedToEndOfHead`
  failed took a temporary dump of the head. Proposal: `Task ExpectFunctionAsync(this IPage page, string predicate,
  string? describeOnFailure = null)` that evaluates `describeOnFailure` (for example the head's children) once on
  timeout and puts it in the message. Recommendation: add it when another group needs a JS predicate wait.
- Playwright ignores `<head>` content in text assertions and has no head-aware assertion except `ToHaveTitleAsync`.
  Guidance, not an API change.

**Infrastructure changes** (suite only; no library changes):

- Hosts: `#blazor-error-ui` moved from ScenarioLayout to App.razor (after Routes) and to the standalone and WebView
  `index.html`; it exists before Blazor starts.
- Hosts: a common default title, after HeadOutlet in App.razor (so a page title that the server renders wins: the
  document uses its first `<title>`), and in the standalone and WebView `index.html`.
- WebView host: HeadOutlet as a root component (`head::after`), like a native host's `RootComponents`.
- WebAssembly hosts (standalone app, Web App client): `StartupErrors.ThrowIfRequestedAsync` before `RunAsync`.
- Conditions `RequiresGlobalInteractivityAttribute`, `RequiresWebAssemblyAttribute`; README.

**Determinism techniques:**

- EventFence for the "no effect" checks (title, description).
- HeadModificationPrerenderingTest: once interactive, HeadOutlet reads and removes the host's static title (its default
  title), so `head > title` count 1 is the signal that this ran before the test checks the SVG title. Legacy checked
  right away, possibly before.
- Reload: `RunAndWaitForBlazorNavigationAsync` reports `FullPageLoad`.
- No legacy sleeps; legacy's 10 s waits for the error UI → web-first assertions.

**Flakiness:** none in G5 (see G6 for the runs, which covered both groups).

**Validation:** see G6 (both groups ran together). Red checks (temporary mutations, run in server-global-prerender,
webassembly-global-prerender/noprerender, standalone and webview, restored and verified by hash):

- `<PageTitle @key="titleEntry.Content">` (re-attached on change): `MostRecentlyAttachedPageTitleTakesPriority` fails after
  the fence ("Updated title 1") in all five.
- SVG inserted into the head instead of the body: `CanModifyHeadDuringAndAfterPrerendering` fails at the SVG title
  (HeadOutlet removed it), so the check runs after the removal.
- `StartupErrors` not throwing for "async": the `True` row fails (error UI "none"), the `False` row passes.

## G6: JS interop and JS roots

**Migrated** (26 of 27 legacy methods as tests, 43 cases; 1 skipped; 0 failing; legacy Server/WebAssembly subclasses are
the matrix). Same class and method names unless noted.

- InteropTest 1/1 + ServerInteropTest (rerun with detailed errors) → `InteropTest.CanInvokeInteropMethods`,
  `[RequiresInteractivity]`, now also WebView. Sync expectations only when the page runs on WebAssembly. Reads the ~100
  values in one evaluation after `#done-with-interop` (same render) and reports every mismatch.
- InteropValueTypesTest 4/4, JsonSerializationTest 1/1 (all 19 configurations: the page renders in `OnInitialized`).
- ServerInteropTestDefaultExceptionsBehavior 1/1: `[RequiresCircuit]` + `[AppConfiguration("DetailedErrors", "false")]`
  (the hosts run in Development, which turns detailed errors on). Expects assembly `BlazorE2E.Scenarios`.
- ServerInteropTestJsInvocationsTimeoutsBehavior 1/1: every interactive configuration (cancellation and late completions
  are JSRuntime code shared by all renderers). Legacy: the JS promise resolved after 5 s and the test slept 10 s. Now
  the promise resolves only when the page clicks `#complete-js-call` (the module enables it while a call is pending);
  the component's 1 s `CancellationTokenSource` stays, and the cancellation is the event the test waits for.
- JSRootComponentsTest 10/10 (13 cases), `[RequiresInteractivity]`, `[ScenarioCulture("en-US")]` (values formatted with
  the app's culture), plus the server-registration flag (below). ServerJSRootComponentsTest (rerun + 1) →
  ServerJSRootComponentsTest 1/1, `[RequiresCircuit]`, `[AppConfiguration("CircuitOptions:RootComponents:MaxJSRootComponents", "5")]`.
  - Waits for "Added component in …" after each add; legacy clicked on, and Remove right after Add can run before
    `addedComponents.push` (TypeError).
  - Shadow DOM: Playwright's CSS locators pierce open shadow roots; one evaluation checks the component is inside it.
  - `CanSupplyAndInvokeFunctionParameters`: "the removed callback no-ops" → fence: the component's own increment after
    the click (a callback would have called JS before that render).
  - `CannotExceedTheConfiguredNumberOfJSComponents`: the 7th add is an unhandled rejection in the scenario's script;
    `BrowserConsole.WaitForErrorAsync("Cannot add further JS root components because the configured limit of 5 has been
    reached.")` is the event the test waits for (legacy ignored the console).
  - `CannotUpdateParametersOnNonJSRootComponent`: calls `SetRootComponentParameters` for component 0 through the
    renderer's interop object, which only `Blazor._internal.attachWebRendererInterop` exposes. The scenarios' initializer
    wraps it only with `?capture-renderer-interop`. Framework internals in scenario code (not in the test): it simulates
    a client calling a method the public API doesn't. Asserts the framework's message ("Root component with ID '0' was
    not added by JavaScript.") instead of legacy's unchanged parameter: no host root component shows a parameter.
- CustomElementsTest 3/3, `[RequiresInteractivity]`, `[ScenarioCulture("en-US")]`, server-registration flag.
- JsInitializersTest 2/2 + ServerJsInitializersTest (subclass for blazor.server.js) → JsInitializersTest.
  `InitializersWork` runs in all 19 configurations with expectations per script: blazor.webassembly.js (legacy list),
  blazor.webview.js (classic callbacks only), blazor.web.js (Web callbacks plus those of the page's runtime). No host
  uses blazor.server.js, so the subclass's expectations (classic callbacks too) map to blazor.web.js's Server
  configurations, which ignore classic-only initializers. `CanLoadJsModulePackagesFromLibrary`: `[RequiresInteractivity]`.
- BlazorWebJsInitializersTest 2 of 3 (2 theories × 8 rows = 16 cases), `[RequiresMixedRenderModes]`. Classic rows via
  `[BlazorStartOption("enableClassicInitializers", true)]`. `InitializersRunsModernCallbacksByDefaultWhenPresent`,
  quarantined in legacy (#68856), passes in every run here. Dropped: legacy's check that dotnet.js came from
  `WasmMinimal` (TestServer plumbing). The "streaming" child now has `[StreamRendering]`; legacy's comment says it
  streams, but it didn't.

**Scenarios:** `Interop/` (InteropComponent `/interop` + `.razor.js`, InteropValueTypesComponent, JsonSerializationCases,
LongRunningInterop + `.razor.js`, the .NET interop types), `JSRootComponents/` (`/js-root-components` + `.razor.js`,
DynamicallyAddedRootComponent, JavaScriptRootComponentParameterTypes), `CustomElements/` (`/custom-elements` +
`.razor.js`, CustomElementParameterTypes), `JSInitializers/` (`/js-initializers`, `/js-initializers/initializers` +
children). Edits:

- Legacy global scripts (`jsinteroptests.js`, the inline script of JavaScriptRootComponents, `customElementTests.js`) →
  collocated modules. InteropComponent calls JS by global name (`jsInteropTests.testObject.num`, `returnPrimitiveAsync`,
  `IJSRuntime.GetValueAsync/InvokeConstructorAsync` paths), which is part of what it tests, so its module defines the same
  globals on import. JSInvokable assembly name `BasicTestApp` → `BlazorE2E.Scenarios`.
- JavaScriptRootComponents: buttons wired by the module and disabled until it's ready (legacy raced: the .NET object
  reference was set from `OnAfterRenderAsync` without a signal).
- ComponentFromPackage (G1): restored the JS module message that G1 dropped, from `OnAfterRenderAsync` (prerendering
  can't call JS).

**Skipped:**

- `BlazorWebJsInitializersTest.ServerInitializerActivatedAfterEnhancedNavigationFromStaticPage`: auto-pause. It needs
  `<ConfigureBrowser>` with `AddAutoPause` (package Microsoft.AspNetCore.Components.Server.AutoPause, not in the shared
  framework) in App.razor, per request, a server-interactive target page, and a simulated hidden page. Belongs with G14's
  AutoPause tests. Proposal: when G14 ports them, the Web App reads `Scenarios:AutoPause:HiddenDelayMs` (set with
  `[AppConfiguration]`) and renders `<ConfigureBrowser>`; variant: legacy's query string read by App.razor.
  Recommendation: configuration (a per-test app instance; no per-request host logic).

**Failing (framework bugs):** none.

**Findings:**

- JS root components and custom elements can be enabled by only one runtime per page: `enableJSRootComponents` throws
  "Dynamic root components have already been enabled." when a second renderer type with registered components attaches
  (a code comment calls it unsupported). Registering them on both the server and the client broke the mixed render mode
  scenarios, so with Auto the Web App registers them on the server only for tests that set
  `Scenarios:RegisterJSComponentsOnServer`. An Auto app can't use JS components on pages that also start the other
  runtime; worth documenting.
- With Auto on a first visit, blazor.web.js calls the `beforeWebAssemblyStart` callbacks when it starts the background
  download, but not `afterWebAssemblyStarted` (the runtime doesn't start). Initializers that assume the runtime starts
  after `beforeWebAssemblyStart` are wrong there. Docs-level; `InitializersWork` encodes it.
- blazor.webview.js calls only classic initializer callbacks (`beforeStart`, `afterStarted`); modern-only initializers
  are ignored without a warning. blazor.web.js warns about every classic-only initializer on every page, so the
  classic test initializer adds a warning to each Web App test's console (harmless; not an error).
- After adding a project reference, a `--no-restore` build succeeded but the hosts' boot configuration lacked the new
  package's JS initializer (`registerBlazorCustomElement` "is not a function" in WebAssembly and Server, while WebView
  worked). Restore after reference changes.

**Library API friction and proposals:**

- `Page.EvaluateAsync<Dictionary<string, string>>` didn't round-trip the keys of a JS object (KeyNotFoundException for
  "VoidParameterlessAsync"); arrays work. Guidance.
- Circuit options per test: the Web App binds `CircuitOptions` to configuration, so `[AppConfiguration("CircuitOptions:…")]`
  covers them (`MaxJSRootComponents` here; `JSInteropDefaultCallTimeout`, `DisconnectedCircuitRetentionPeriod` for G14).
  A host convention rather than a library API (the library doesn't know the server package). Recommendation: keep it in
  the hosts, documented in the README (done).
- Per-test WebAssembly options: same need as G5 (`[WebAssemblyEnvironmentVariable]` proposal).

**Infrastructure changes** (suite only; no library changes):

- Scenarios: reference to Microsoft.AspNetCore.Components.CustomElements (not in the shared framework);
  `ScenarioJSComponentConfigurationExtensions.RegisterScenarioJSComponents` (two JS root components, one custom element),
  called by every host: Web App server (Server mode, or Auto with the flag), Web App client, standalone app, WebView
  (through a `JSComponentConfigurationStore` shared by the pages' managers).
- Web App: `Configure<CircuitOptions>(configuration.GetSection("CircuitOptions"))`.
- Scenarios' JS initializer: defines `myJsRootComponentInitializers` (always: Blazor looks up the registered JS
  initializer when it enables JS components, in every test); captures the renderer's interop with
  `?capture-renderer-interop`; marks `#initializer-start/end` with `?initializers`. New `afterStarted`/`afterWebStarted`
  exports.
- Three more initializers in the RCL (`wwwroot/js-initializers/{classic,classic-and-modern,modern}/BlazorE2E.Scenarios.lib.module.js`;
  the SDK takes every `**/{PackageId}.lib.module.js`) and the Web App's own `wwwroot/BlazorE2E.WebApp.lib.module.js`.
  They record callbacks only in a page's `#initializers-content`, or create it with `?initializers`.
- README: conditions, circuit options, JS components registration, opt-in initializer behavior, static error UI and title.

**Determinism techniques:**

- Timeout test: a gate for the JS promise (page button), the cancellation as the awaited event, and ordering: the page
  sends the late completion before it dispatches the next click, and the app handles them in order.
- JS delays (100 ms, and 3 s for the async exception) → `setTimeout(…, 0)`; no assertion depends on them.
- JS root components: "Added/Disposed/Updated …" messages before the next step, the module-ready gate, the increment
  fence, the console error of the rejected add.
- JS initializers: wait for each expected element, then the exact count. Residual: a callback that came after the count
  check would be missed (same in legacy); the "after" callbacks are the last ones each script calls.

**Flakiness:**

- G5 + G6: 3 extra runs in server-global-prerender, server-perpage-noprerender, auto-firstvisit-global-noprerender,
  auto-firstvisit-global-prerender and webview (738 test runs): all passed.
- Whole suite in 6 configurations at once: `AutoRenderModeTest.AutoRenderMode_UsesBlazorWebAssembly_WhenAddingWebAssemblyComponentAfterServerWasPreviouslyUsed`
  and `…_WhenAutoAndWebAssemblyComponentsAreAddedAtTheSameTime` (not in G5/G6) failed in auto-firstvisit-global-prerender:
  the WebAssembly runtime started 5 s after the page loaded, and `ExpectInteractiveCounterAsync` waits with Playwright's
  5 s default. That configuration alone, the whole suite: only the known #69459 failure. Proposal: wait with
  `locator.WaitForInteractiveAsync()` (readiness-based, 30 s) there. Not changed (other group).

**Validation:**

- Clean build (0 warnings, 0 errors), after a restore for the new project reference.
- G5 + G6 matrix (66 cases per configuration), first and final run: passed 826, failed 0, skipped 428. static: 2/0/64
  (JsonSerializationTest, InitializersWork); global prerender (Server, WebAssembly, Auto returning visit): 48 each; global
  no prerender: 47 each; per page: 42 each; auto-firstvisit-global-prerender: 64 (with the 16 mixed render mode cases);
  standalone 47; webview 45. 5.8 min with 6 in parallel.
- Smoke: 31/31.
- Whole suite in static, server-global-prerender, auto-firstvisit-perpage-prerender, auto-firstvisit-global-prerender,
  webview and standalone (for the host changes): 2015 passed, 7 failed, 918 skipped. Failures: the known ones
  (`CanAddAndRemoveEventHandlersDynamically` ×4, #69459; RedirectionTest's #66118 row in static) and the two
  AutoRenderModeTest load failures above; auto-firstvisit-global-prerender alone: 437 passed, 1 failed (#69459), 52
  skipped.
- Red checks (temporary mutations, same configurations as G5, restored and verified by hash), each failing its test at
  the expected assertion:
  - LongRunningInterop without the `CancellationTokenSource`: fails at `#done-with-interop` (the call never ends), so
    the cancellation is what ends it.
  - `removeCallbackParameters` setting a new callback: `CanSupplyAndInvokeFunctionParameters` fails after the fence
    ("… (id=99, buttons=0)").
  - Without `MaxJSRootComponents`: `CannotExceedTheConfiguredNumberOfJSComponents` fails at the console wait, so the
    configuration reaches `CircuitOptions`.
  - Without `DetailedErrors=false`: `DotNetExceptionDetailsAreNotLoggedByDefault` shows the full exception.

## G7: Routing

**Counts.** The inventory's 94 methods (100 cases) missed 4 `public virtual` methods of RoutingTest; the group has 98
legacy methods (107 cases): RoutingTest 87 (96), FocusOnNavigateTest 9, NavigationLockPrerenderingTest 2. Migrated 96,
skipped 2, failing 0; 105 new cases. Per-page routing coverage is deferred (user decision, below).

**Decision: per-page routing coverage deferred (the user chose this).** RoutingTest and NavigationLockPrerenderingTest
have `[ExcludesPerPageInteractivity]` (new condition): they run with static rendering, global interactivity, standalone
and WebView, not with per-page interactivity. The Selenium suite never ran them with per-page interactivity, and with it
the suite's interactive root is the `ScenarioPage` wrapper, not the page (a shape only the test app has). A proper
approach for per-page routing tests comes later. Follow-up design options:

- (a) Route values through the `ScenarioPage` wrapper (current). Per-page interactivity exists only in the test app's
  shape: navigating to another page gives the same root new parameters; a real app replaces the root.
- (b) Pages that declare their own render mode, through a custom `RenderModeAttribute` subclass that returns the run's
  per-page mode (for example `[ScenarioRenderMode]`, reading `AppRenderMode`), so each page is its own interactive root
  as in a real app and the router renders pages directly. Needs the attribute in the RCL (WebAssembly and WebView must
  ignore it or get null) and a replacement for `ScenarioPage`'s readiness marker.
- (c) A nested router under a catch-all page (rejected for the main design, below).
- Recommendation: (b); it would also give other groups' per-page tests the real shape.

**Routing design (suite infrastructure).** BasicTestApp mounted its own router (`TestRouter`) at the base URI; here the
hosts' router (`Routes`) routes the ported RouterTest pages, with route parameters.

- Variant 1 (chosen, = option (a)): `Routes` passes `routeData.RouteValues` to `ScenarioPage` with `@attributes`;
  `ScenarioPage` captures them (`CaptureUnmatchedValues`) and renders a `RouteView` with a rebuilt `RouteData`. Each route
  value is a root component parameter of its own, which the framework serializes with its type (int, long, double,
  float, decimal, string), so it crosses a render mode boundary typed; a dictionary parameter wouldn't. The `RouteView`
  also applies the page's `@layout`.
- Variant 2 (rejected, = option (c)): a nested router under a catch-all scenario page, with the RouterTest pages kept out
  of the top-level route table (another assembly, or no `@page`). A router that renders on the server takes the
  endpoint's route data (`IRoutingStateProvider`), so a nested one renders the outer page again; two interactive routers
  both handle every navigation (interception, scrolling, focus); the pages couldn't keep `@page`; with per-page
  interactivity the nested router would live in one interactive root, so tests would never see enhanced navigation.
- Variant 3 (rejected): query strings instead of route parameters (the old README rule): defeats route templates,
  constraints, optional and catch-all parameters, which RoutingTest tests. Variant 4: a separate router host, like
  BasicTestApp: a new hosting model for one group.
- Consequences for the suite: scenario pages can take route parameters (README); the router has a `NotFoundPage`
  (`NotFound.razor`, `/not-found`), and the Web App re-executes unhandled requests there (`UseStatusCodePagesWithReExecute`,
  like the template; the browser logs the document's 404); `FocusOnNavigate` focuses `[data-focus-on-navigate]` after
  each navigation in every test; `OnNavigateAsync`/`Navigating` are opt-in (`OnNavigateScenario`), because a
  `Navigating` fragment makes the router replace the page's components during every navigation; a page's layout is
  inside `ScenarioPage`; `RouterStatus` (below).
- Red check: `ScenarioPage` ignoring the route values: the 7 route-parameter cases fail in every configuration tried
  (static, server global, webassembly global, webview, and per-page before the decision).

**Migrated:**

- RoutingTest 85 of 87 → `RoutingTest`, 83 methods (94 cases), legacy names; ServerRoutingTest (rerun) is the matrix.
  The two PreventDefault facts became rows of the `PreventDefault_CanBlockNavigation` theory (6 rows). Class:
  `[ExcludesPerPageInteractivity]`. Methods: 40 without a condition (links, arriving at URLs, query strings, scrolling,
  NavLink matching; also static), 35 `[RequiresInteractivity]` (programmatic navigation, NavigationManager,
  NavigationLock, hash-matching NavLinks: the fragment doesn't reach the server), 8 `[RequiresGlobalInteractivity]`
  (history entry state 2, OnNavigateAsync 5, `FocusOnNavigation_SetsFocusToMatchingElement`; kept for when per-page
  coverage returns).
  - Pages under `/router-test` keep BasicTestApp's routes and casing; `Links` got the prefix. `SetUrlViaPushState` +
    `MountTestComponent<TestRouter>` → `NavigateToScenarioAsync(url)`; in-app navigation → `Blazor.navigateTo` (public JS
    API). The standalone and WebView hosts answer dotted paths (`Default.html`, `-2.33333`) with 404, like their
    templates, so `ArriveAtAsync` loads the app and navigates within it there.
  - Every followed link and programmatic navigation asserts `BlazorNavigation.Kind`: `SameDocument` with an interactive
    router, `Enhanced` with static rendering, `FullPageLoad` for forced loads, back after a static file, reloads. Legacy
    inferred "no reload" from component state.
  - `CanArriveAtFallbackPageFromBadURI`: the NotFoundPage; the Web App's 404 is awaited in the console.
    `CanArriveAtPageWithSpecialURL` also checks the page's text (legacy: only the error UI).
  - NavigationLock: `NavigationLock_CanBlockExternalNavigation` checks the `beforeunload` dialog and dismisses it (legacy
    wrapped `Blazor._internal.NavigationLock` to count locks). The exception tests assert per renderer: Server and
    WebView show the error UI, WebAssembly logs and continues (legacy asserted that the always-present element existed).
  - `Refresh_FullyReloadsTheCurrentPage`: the Web App refreshes with enhanced navigation, standalone and WebView load
    the page again.
  - OnNavigate: legacy `TestRouterWithOnNavigate` → the app router's `OnNavigateAsync`, which `OnNavigateCases` enables for
    its circuit/app/web view (scoped `OnNavigateScenario`); `OnNavigateStatus` renders the log and buttons next to the
    router. `OnNavigate_CanRenderUIForSyncExceptions` throws before returning a task (legacy threw asynchronously).
  - `WithLazyAssembly` doesn't load a lazy assembly (WebAssemblyLazyLoadTest, G19); RoutingTest only needs the page.
- FocusOnNavigateTest 9/9: 8 `[RequiresStaticRendering]` (legacy ran a statically rendered app), 1
  `[RequiresMixedRenderModes]` (interactive Server component on a static page). Pages are `[ExcludeFromInteractiveRouting]`
  under `/focus-on-navigate`.
- NavigationLockPrerenderingTest 2/2: `[RequiresInteractivity]`, `[ExcludesPerPageInteractivity]`. Legacy's
  `LockedNavigationStartup` (Razor Pages host, boot script loaded by a button) → `NavigateToScenarioAsync` with
  `assertServerRenderedOutput` (the prerendered count); the page shows `#navigation-locked` once its lock applies.
  `InternalNavigationIsLockedAfterPrerendering` is stronger than legacy (see Determinism).

**Skipped:**

- `RoutingToComponentOutsideMainAppDoesNotWork`, `RoutingToComponentOutsideMainAppWorksWithAdditionalAssemblySpecified`:
  need a routable component in a second assembly, and a router with and without it in `AdditionalAssemblies`
  (`TestRouterWithAdditionalAssembly`). The suite has one router, whose `AppAssembly` is the scenarios RCL; a nested
  router can't work (variant 2). Variants: (a) a small RCL with one page, referenced by the scenarios; "DoesNotWork" then
  works with the app's router as is; "Works" needs `AdditionalAssemblies` on the router and `AddAdditionalAssemblies` on
  the Web App's endpoints, switched per test by app configuration, which WebAssembly code can't read (G5's
  `[WebAssemblyEnvironmentVariable]` proposal), so it would run on the server only; (b) a dedicated host.
  Recommendation: (a), the first test now, the second once a per-test WebAssembly option exists.

**Failing (framework bugs):** none in the configurations the classes run in.

**Open questions with per-page interactivity (deferred, not classified).** Before the decision, these failed
deterministically in every run with per-page interactivity and passed everywhere else. They were investigated in the
suite's wrapper shape. A temporary probe (not kept: InteractiveServer pages that declare their own render mode,
statically routed with `[ExcludeFromInteractiveRouting]`, run in server-global-prerender, server-perpage-prerender and
server-perpage-noprerender) reproduced all three, but they haven't been checked with WebAssembly or Auto pages that
declare their own render mode, or with a committed test. To settle when per-page coverage returns (option (b)).

- `PreventDefault_CanBlockNavigation` "internal" rows (8 per-page configurations): "The click on the link navigated,
  although it was canceled." A temporary probe wrapping `Event.prototype.preventDefault` and `history.pushState` showed
  the order: a document listener (enhanced navigation's `onDocumentClick` → `handleClickForNavigationInterception`) sees
  an uncanceled click, cancels it itself and pushes `/router-test/Other` (one `enhancednavigationstart`); then the
  interactive renderer's EventDelegator applies `@onclick:preventDefault`. blazor.web.js adds the enhanced navigation
  listener when it starts, before the EventDelegator's. With global interactivity only the EventDelegator cancels the
  click and nothing navigates. Looks like open dotnet/aspnetcore#52514. `defaultPrevented` at the window is true either
  way; only the URL tells them apart.
- `CanNavigateBetweenDifferentPagesWithQueryStrings` (8 per-page configurations): "Cannot parse the value
  '8b7ae9ee-...' as type 'System.Int64' for 'l'" (and "'50' as type 'System.Guid'" the other way).
  `performEnhancedPageLoad` calls `notifyEnhancedNavigationListeners` before it fetches the page; `NavigationManager.ts`
  forwards it to the interactive runtimes as a location change, and `SupplyParameterFromQueryValueProvider` re-renders the
  page that the link leaves with the next page's query. A probe holding the destination's response (`Page.RouteAsync`)
  saw the error while the response was held and the old page shown. Server: the circuit fails; WebAssembly: logged
  exceptions. #52483 (closed) fixed the interactive-router case.
- `AnchorWithHrefContainingHashAnotherPage_*`, `NavigationManagerNavigateToAnotherUrlWithHash_*` (per-page without
  prerendering, 4 configurations; in the wrapper shape also server-perpage-prerender): `#test2` not scrolled into view.
  Enhanced navigation scrolls to the fragment when it has applied the response (end of `performEnhancedPageLoad`); an
  interactive root without prerendered content renders the element later, and nothing scrolls then (the interactive
  router does, via `IScrollToLocationHash`). In the wrapper shape, a retained `ScenarioPage` discarded the new page's
  prerendered HTML; a `@key` by page type (tried, removed with the decision) made the prerendered case pass.

**Findings:**

- Readiness gap: an interactive router enables navigation interception in its after-render callback for its first
  render, so possibly after `WaitForBlazorReadyAsync` returns (Server: after the client acknowledges the batch). A
  navigation in between goes through enhanced navigation (Blazor Web App) or a document load. Seen twice in one matrix
  run: `CanGoBackFromNotAComponent` (auto-firstvisit-global-noprerender: `Enhanced` instead of `SameDocument`) and
  `OnNavigate_CanRenderUIForSyncExceptions` (auto-firstvisit-global-prerender: `Blazor.navigateTo` made an enhanced
  navigation, the circuit failed, then the response's DOM merge hid the error UI again). Fixed in the suite with
  `RouterStatus`; proposal below.
- `NavigationOptions.HistoryEntryState` is dropped without an interactive router: `navigateToCore` calls
  `performProgrammaticEnhancedNavigation(uri, replace)`, which pushes `null` state. Not documented on the property; the two
  state tests are `[RequiresGlobalInteractivity]`. Worth a docs note.
- After a circuit fails with a render batch in flight, the client's acknowledgment reaches the closed circuit; the server
  answers "Circuit has been shut down due to error." and aborts the connection, so the browser logs it only if it arrives
  first (server log at Debug: "Call to 'OnRenderCompleted' received after the circuit was shut down", every run). The
  OnNavigate exception tests allow it. The NavigationLock exception tests have no late acknowledgment (checked).
- Red checks: restoring a mutated file by copying a backup (`Copy-Item` keeps the backup's timestamp) leaves MSBuild's
  incremental build with the mutated binaries. A matrix run after such a restore failed exactly like the red check. Touch
  restored files (or write their content) before building. Probably also why a previous run of this group looked
  partly fixed.

**Library API friction and proposals:**

- Interactive router readiness (above). Proposal: `Task WaitForInteractiveRouterAsync(this IPage page, TimeSpan? timeout
  = null)`, which waits until a renderer of the page has enabled navigation interception (the library can observe
  `enableNavigationInterception`); the test knows whether its page has an interactive router. Variants: (a) a scenario
  marker (now: `RouterStatus` + a wait in `NavigateToScenarioAsync`); (b) the method; (c) readiness waits for it, which it
  can't without knowing that a router will come. Recommendation: (b), and mention the gap in the readiness docs.
  Caveat on the current marker: `RouterStatus` calls `EnableNavigationInterceptionAsync` itself. The call is idempotent,
  but it means the scenarios enable interception even if the router stopped doing so, which could hide a router
  regression. (b) should only observe.
- `RunAndWaitForBlazorNavigationAsync` returns the first navigation: a link that the interactive router can't route
  (`NotAComponent.html`) first changes the URL in the document, then the router forces a load, so the helper can report
  `SameDocument` for what ends as a document load; the test asserts the static file's content instead. Proposal: an
  option to report the navigation that settles, `RunAndWaitForBlazorNavigationAsync(action, new() { WaitForSettled =
  true })`. Low priority.
- Canceled clicks (G2's `RecordBrowserEventsAsync` proposal): PreventDefault reads `defaultPrevented` at a window
  listener, plus the URL right after the click, since enhanced navigation cancels the clicks it handles too.
- `beforeunload` dialogs: the navigation script blocks until the dialog is handled, so tests subscribe `Page.Dialog` with a
  `TaskCompletionSource` before starting it (2 places). Guidance.

**Infrastructure changes** (suite only; no library changes):

- Router (`Routes`): route values to `ScenarioPage`, `NotFoundPage`, `FocusOnNavigate`, opt-in
  `OnNavigateAsync`/`Navigating`, `OnNavigateStatus`, `RouterStatus`. `ScenarioPage`: `CaptureUnmatchedValues` +
  `RouteView`.
- `RouterStatus.razor`: `#e2e-router[data-state]` is `static`, `pending` until the interactive router intercepts
  navigations (it calls `EnableNavigationInterceptionAsync` itself after its first render, after the router's own call),
  then `ready`. `ScenarioTest.NavigateToScenarioAsync` waits until it isn't `pending`.
- Condition `ExcludesPerPageInteractivityAttribute` (`ConditionMode.Exclude`: Web App, interactive, `PerPage`).
- Web App: `UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true)`.
- `AddScenarioServices`: scoped `OnNavigateScenario`. Scenarios' JS initializer: `custom-link-with-shadow-root`.
- README: router, route parameters, `RouterStatus`, the new condition, RouterTest route naming.

**Determinism techniques:**

- OnNavigate: legacy `Task.Delay(2000)` → a `TaskCompletionSource` the test completes (`#complete-navigation`); the
  canceled callback records "Canceled" (legacy: "didn't log"); the never-completing one waits on
  `Task.Delay(Timeout.Infinite, token)`, which only the cancellation ends.
- Navigation locks: hidden `navigation-lock-ready` inputs that JavaScript sets after the NavigationLock's own calls
  (`Task.Yield` ordering), now also for external navigation (legacy wrapped internals); `#navigation-locked` and
  `#navigation-interception-enabled` on pages that enable interception in `OnAfterRenderAsync`.
- `InternalNavigationIsLockedAfterPrerendering`: a second click as a fence; the app handles it after the first, so the
  URL then shows whether the first navigation went on. Red check: without `PreventNavigation`, the previous version
  passed (the count shows before the navigation); this one fails in every interactive configuration tried.
- `NavigationToSamePathDoesNotScrollToTheTop`: the page's location-changed count.
- PreventDefault: `defaultPrevented` at the window, the URL read right after the click, the counter as a fence.
- Scrolling: `WaitForFunctionAsync` on `scrollY` / `getBoundingClientRect().top`, `ToBeInViewportAsync`.
- FocusOnNavigate: the stream's end is a server lock (`LockedStreamingControl`; legacy: a static TCS); "focused before
  load" focuses the element while `GoToWithBlazorScriptHeldAsync` holds blazor.web.js (legacy: a host-page script).
- Router readiness: `RouterStatus` (above).

**Flakiness:**

- `OnNavigate_CanRenderUIForExceptions` failed once (server-global-prerender, under load): the "Circuit has been shut
  down" race above. 12 isolated runs of both exception tests passed; 4 runs waiting for the message timed out each time
  while the server logged the late acknowledgment each time. Fixed with `[AllowErrors(CircuitShutDownMessage)]`.
- The router readiness gap: 2 failures in one matrix run; fixed with `RouterStatus`; none since.
- Environment: during this group's runs, Windows reported a network state change every 1–2 minutes (NetworkProfile
  event 4004). Chromium aborts in-flight requests (`net::ERR_NETWORK_CHANGED`, "Failed to fetch dynamically imported
  module"), which hits WebAssembly configurations (many resource downloads per test): 5–15 scattered failures per matrix
  run, different each time, each naming that error or a readiness timeout that lists it. Each was rerun alone in its
  configuration and passed.

**Validation:**

- Clean build (0 warnings, 0 errors).
- Group matrix, final (after the decision): passed 1013, failed 2, skipped 980; the 2 failures were
  `net::ERR_NETWORK_CHANGED` (webassembly-global-prerender, auto-returningvisit-global-prerender) and passed when rerun
  alone in their configurations. static: 54/0/51; each global configuration (Server ×2, WebAssembly ×2, Auto ×4),
  standalone and webview: 96/0/9 (auto-firstvisit-global-prerender 97/0/8, with the mixed render modes test); each of the
  8 per-page configurations: 0/0/105 (excluded). 7.1 min with 5 in parallel.
- Before the decision, two full matrices (19 configurations) and part of a third: the same results everywhere else,
  plus exactly the 40 per-page cases above (open questions), plus scattered network failures that passed on rerun.
- Smoke: 31/31 (three runs, the last after the decision).
- Whole suite, final code: server-perpage-noprerender, auto-firstvisit-perpage-prerender, server-global-prerender:
  1242 passed, 3 failed, 540 skipped; the failures are `CanAddAndRemoveEventHandlersDynamically` (#69459). Before the
  decision (with the `@key`), static, server-global-prerender, server-perpage-noprerender, webview,
  auto-firstvisit-perpage-prerender: 1993 passed, 14 failed (#69459 ×4, `NavigationException_InAsyncContext_…` (False)
  in static, and the 9 per-page G7 cases now excluded), 968 skipped.
- No library changes, so no library test runs.
- Red checks (temporary mutations; restored, verified by hash and touched before rebuilding):
  - `ScenarioPage` ignoring the route values: the 7 route-parameter cases fail in static, server-global-prerender,
    webassembly-global-noprerender and webview (and per-page).
  - PreventDefaultCases without the target's `preventDefault`: both "target" rows fail in server-global-prerender,
    webassembly-global-noprerender and webview: the internal row at the URL (the router cancels the clicks it handles,
    so `defaultPrevented` alone wouldn't show it), the external row because the page left ("Execution context was
    destroyed"); the ancestor and descendant rows pass.
  - OnNavigateScenario ignoring the cancellation token: `OnNavigate_CanCancelCallback` fails in the same three.
  - LockNavigationOnPageLoad without `PreventNavigation`: the previous `InternalNavigationIsLockedAfterPrerendering`
    passed in 4 of 5 configurations; the strengthened one fails in all 6 interactive configurations tried (at the second
    click when the router replaced the page, or at the URL).
  - Test mutation, `FocusIsPreserved_AfterInitialPageLoad_WhenAnyElementHasFocus` without focusing the element: fails.
  - Diagnosis of the OnNavigate flake: `[ServerLogLevel]` Debug on `ComponentHub` showed the late `OnRenderCompleted`.

## G13: Virtualization (deferred)

Deferred by the user's decision, to be looked at later: VirtualizationTest, VirtualizationCspTest and
VirtualizationRenderModesTest (176 methods, 413 cases). Not migrated in this exploration; listed in the skipped-test
inventory.

## G8: SSR and enhanced navigation

Done in the main session, not by a sub-agent (user decision from G8 on). Committed in parts.

### Part 1: EnhancedNavigationTest

**Migrated:** `EnhancedNavigationTest` → `EnhancedNavigationTest`, 35 of 37 legacy methods (51 of 63 cases), as 26
methods. Merged into data rows: the five "disabled/re-enabled hierarchically" and SVG methods
(`EnhancedNavCanBeDisabledOrReenabledHierarchically`), the three scroll-to-hash-without-fetching methods
(`CanScrollToHashWithoutFetchingThePage`), and `NavigateToCanFallBackOnFullPageReload` with
`RefreshWithForceReloadDoesFullPageReload` (`ProgrammaticReloadPerformsFullPageLoad`).
- Static pages run with `[RequiresStaticRendering]` (16 cases). Pages with Server or WebAssembly components of their own
  run with `[RequiresMixedRenderModes]` (35 cases): the pages have `[ExcludeFromInteractiveRouting]`, so the router
  renders statically and Blazor navigates between them with enhanced navigation, like the legacy test app.
- Scenarios in `EnhancedNav/` (routes `/enhanced-nav/...`), with the legacy layout. Route parameters work since G7.
- Endpoints in the Web App for the non-Blazor responses (404 with and without content, plain text, non-Blazor HTML, the
  request headers). The 404 without content disables the status code page that G7 added, which would otherwise render
  the router's not-found page.

**Skipped:** `EnhancedNavigationScrollBehavesSameAsBrowserOnNavigation` and
`...OnBackwardsForwardsAction` (6 rows each). Not a design problem, but a port of the legacy `ScrollOverrideScope`
instrumentation (it patches the page's scrolling to detect a scroll before the DOM update) plus scroll restoration
checks; the legacy version also retries with `Thread.Sleep`. Needs: an in-page recorder of scroll changes relative to
the DOM update (the `MutationObserver` technique of `StreamingWithInteractivityTest`), and `enhancedload` as the end of
each navigation. Time-boxed out of this exploration; a follow-up.

**Finding: enhanced navigation doesn't remove what scripts add to static content after Blazor starts.**
- `ElementsWithoutDataPermanentAttribute_DoNotHavePreservedContent` first failed: after an enhanced refresh, text that
  the scenarios' JS initializer had added to a static `<div>` was still there. A `MutationObserver` on `<body>` saw no
  change at all during the refresh, although `enhancedload` fired and the server response had the empty `<div>`.
- The legacy page sets the same text with an inline `<script>` while the browser parses the page, and the legacy test
  passes (re-run here). Setting it from an inline script made the new test pass; setting it from `beforeWebStart` didn't.
- Likely cause (not confirmed in code): the page has an interactive root component, so Blazor turns its static
  surroundings into logical elements when it starts, and DOM merging diffs their logical children, a snapshot that
  doesn't include nodes that scripts add later. So DOM merging neither removes nor updates them.
- The same applied to the `data-permanent` checks: with the preserved text added after start, removing `data-permanent`
  didn't fail the test (a vacuous pass). The page now adds all of it in an inline script, and the red check fails.
- Impact: apps whose scripts change static content next to interactive components can see stale content after
  enhanced navigation. Worth an issue after confirming in `DomSync.ts`/`LogicalElements.ts`. Not filed.

**Library API friction and proposals:**
- `RunAndWaitForBlazorNavigationAsync` replaced every legacy staleness check, including `NavigationManager.Refresh()`,
  history `Back()`, and same-document hash links (`SameDocument`). It's the most useful API in this part.
- `enhancedload` is the positive signal for "Blazor has applied the enhanced update", but tests can't observe it without
  page script. Proposal: `BlazorNavigation` could expose how many document updates it saw, or
  `page.WaitForEnhancedLoadAsync()`; the library's readiness script can observe `enhancedload`. Here a scenario counter
  (`window.totalEnhancedLoadCount`) serves as the fence for "the listener that the page removed wasn't called".
- Navigating to a non-Blazor page (`EnhancedNavNotUsedForNonBlazorDestinations`) can't use
  `RunAndWaitForBlazorNavigationAsync`, since the new page has no Blazor; the test waits for the heading. Proposal: a
  navigation kind or option for "left Blazor" (`BlazorNavigationKind.NonBlazorPage`?), so tests don't hand-roll it.
- 404 responses log "Failed to load resource" console errors, which the tests now wait for with
  `BrowserConsole.WaitForErrorAsync`. Fine as is.

**Infrastructure changes:** Web App endpoints (above); `IStatusCodePagesFeature` opt-out on one endpoint; the scenarios'
JS initializer counts `enhancedload` on the preserve-content page (`?preserve-content`); stylesheets with SRI hashes in
`wwwroot/enhanced-nav/`, one line without a line break so the hashes don't depend on how the checkout stores line
endings. No library changes.

**Determinism techniques:**
- Legacy `Browser.Navigate().Refresh()` "until #50424 is fixed" and the staleness checks → load the page directly, and
  check the navigation kind.
- Legacy streaming page held by a global channel → `LockedStreamingControl` (end lock); the heading's element handle
  shows the same element while the response still streams.
- `ScrollsToHashWithContentAddedAsynchronously`: legacy asserted `scrollY == 0` right after the click, racing a 1 s delay;
  now the end lock holds the target element, so `scrollY == 0` is checked while it can't exist.
- `LocationChangingEventGetsInvokedOnEnhancedNavigationOnlyForRuntimeThatInvokedNavigation`: the other runtime's
  `LocationChanged` count reaching 1 is the fence before asserting its `LocationChanging` count stayed 0.
- Legacy suppression of enhanced navigation through session storage → `[BlazorStartOption("ssr.disableDomPreservation", true)]`.

**Validation:** static and mixed configurations, 51 passed, 0 failed, three runs in a row. Red checks: removing
`data-enhance-nav="false"` from the SVG fails exactly that row (Enhanced instead of FullPageLoad); removing
`data-permanent` fails `ElementsWithDataPermanentAttribute_HavePreservedContent` (after the fix above).

### Part 2: streaming, sections with streaming, rendering, multibyte names, resource collection

**Migrated** (static unless noted):
- `StreamingRenderingTest` (rest): `CanAddScriptElementsDynamically` (2 rows, with and without DOM preservation through
  `[BlazorStartOption]` instead of the legacy session-storage suppression), `HandlesOverlappingStreamingBatches`,
  `CanStreamDirectlyIntoSectionContentConnectedToNonStreamingOutlet`, `WorksWithVeryBriefStreamingDelays` → the existing
  `StreamingRenderingTest`. `CanPerformEnhancedNavigation_AfterStreamingUpdate_WithInteractiveComponentInLayout` → the
  existing `StreamingWithInteractivityTest` (mixed render modes). The class's earlier migrations cover the rest.
- `SectionsWithStreamingRenderingTest` (1) → new class, items held by item locks instead of the legacy static channel.
- `RenderingTest`: `CanRenderLargeComponentsWithServerRenderMode` (mixed; now also checks that the interactive renderer
  rendered each component, which the legacy test didn't), `CanUseHttpContextRequestAndResponse` (the page lives in the
  Web App, since the scenarios also run in WebAssembly and WebView), `RendersEndStateOfComponentsOnSSRPage` (asserted on the
  server-rendered HTML), `PostRequestRendersEndStateOfComponentsOnSSRPage`.
- `MultibyteComponentTypeNameTest` (2 rows, mixed).
- `ResourceCollectionTest`: `StaticRendering_CanUseFingerprintedResources` and `..._InteractiveModes` (2 rows, mixed),
  against the Web App's own CSS bundle and an `Index.mjs` in its `wwwroot`.

**Skipped:**
- `RenderingTest.RenderBatchQueuedAfterRedirectionIsNotProcessed` (6 rows): HTTP-level; its `AsyncComponent` schedules a
  render after `Task.Delay(0|1)` and the rows rely on that timing. Deterministic design (not built): the component waits
  on a server lock instead, the test releases it after the 302/200 arrives, the component logs before calling
  `StateHasChanged`, and the test waits for that log entry (`ServerLog.WaitForEntryAsync`) as the fence before
  `ServerLog.AssertNoUnexpectedErrorsAsync()`. Moderate; follow-up.
- `ErrorHandlingTest.RendersExceptionFromComponent`: needs an app variant with `UseExceptionHandler` (an
  `[AppConfiguration]` switch in the Web App would do), and its claim is an absence ("doesn't become interactive after
  `Blazor.start`") that the legacy test checks with `Task.Delay(3000)`. No positive fence found: `Blazor.start()` resolving
  isn't causally after a circuit would activate the component. Proposal: a library wait for "Blazor has nothing left to
  activate" (the readiness script knows pending descriptors), which would be the fence.
- `ResourceCollectionTest.StaticRendering_ImportsFingerprintedAutoPauseInitializer`: needs the auto-pause package; with G14.

**Library API friction:**
- HTTP-level tests use `Page.APIRequest`, which carries the routing and test-session headers, so server locks work for
  them. But it buffers the whole response, so a test can't control how fast it reads (the legacy overlapping-batches test
  throttled reads). Proposal: `App.CreateHttpClient()` (an `HttpClient` routed to the app with the test's session), for
  streaming reads and backpressure. Gap D14 in the pilot's gap analysis.
- Pages that stream don't fire `load` until the response ends, so tests navigate with `WaitUntil = Commit` and wait for
  a lock (5 more places). The pilot already proposed a helper; this adds evidence.

**Infrastructure changes:** scenarios under `Streaming/`, `Rendering/`, `ResourceCollection/`; a page in the Web App
(`Components/Pages/AccessHttpContext.razor`), which its router renders from the endpoint even though it isn't in the
router's assembly; `wwwroot/Index.mjs` in the Web App.

**Determinism:** legacy `Task.Delay(250|1000|200)` in the streaming pages and the static channel → the end or item
locks; `CanStreamDirectlyIntoSectionContent...` now also checks the content before the stream continues.

**Validation:** static and mixed, all new tests pass. Red check: making the section content non-streaming fails
`StreamingRenderingForSectionOutletContentIsDeterminedByMatchingSectionContent`.

### Part 3: NoInteractivityTest (rest) and UnifiedRoutingTests

**Migrated:**
- `NoInteractivityTest` (static): `NavigationManagerCanRefreshSSRPageWhenInteractivityNotPresent` (page in the Web App,
  since it shows the request method), `ProgrammaticNavigationToNotExistingPath_ReExecutesTo404` (2 rows + the
  `_AfterAsyncOperation_` method as a third row), `LinkNavigationToNotExistingPath_ReExecutesTo404` (2),
  `BrowserNavigationToNotExistingPath_ReExecutesTo404` (its streaming row only differed by the legacy app's own
  re-execution page), `StatusCodePagesWithReExecution`. They assert G7's not-found page, which the Web App re-executes
  every unhandled request to, plus the 404 status and the URL that the browser asked for.
- `UnifiedRoutingTests`: 9 of 15 rows, as one data-driven method, where the server prerenders and the app then becomes
  interactive (`[RequiresServerSideRendering]`, `[RequiresInteractivity]`, and `[ExcludesPerPageInteractivity]` like the
  other routing tests). The server-rendered value is asserted while the Blazor script is held (`NavigateToScenarioAsync`'s
  second argument), which replaces the legacy `suppress-autostart` + "call Blazor.start" button.

**Skipped:**
- `UnifiedRoutingTests`, the 6 rows under the `/🙂` path base: needs a path base for the app (gap A2).
- `NoInteractivityTest.CanUseServerAuthenticationStateByDefault`: authentication; with G16.
- `NoInteractivityTest`, the not-found matrix: 14 methods, 39 cases (`NotFoundSetOnInitialization_*`,
  `NotFoundSetOnFormSubmit_*`, and the two `BrowserNavigationToNotExistingPath_WithOnNavigateAsync_*`). They vary the app
  per case: with or without re-execution middleware, with or without the router's `NotFoundPage`, Blazor's router or a
  custom router, the app setting `NotFoundEventArgs.Path`, an `AuthorizeRouteView` not-found page, and `OnNavigateAsync`
  in SSR. The legacy app picks all of these per request, from query strings and a `/reexecution` path prefix. Our hosts
  have one router for all tests (G7), with re-execution and a `NotFoundPage` always on. This is a design decision:
  - (a) App configuration per case (`[AppConfiguration("NotFound:Router", "Custom")]`, `NotFound:ReExecution`,
    `NotFound:Page`), which the Web App's `App.razor` and middleware read. Each combination is its own app instance
    (about 8), so it costs app starts but no per-request switches in the shared router.
  - (b) A second host app for the not-found scenarios, with its own `App.razor` and routers.
  - (c) Per-request switches like the legacy app (query strings in `Routes`/`App.razor`, middleware by path prefix).
  - Recommendation: (a). It's the suite's existing per-test option mechanism, it keeps the shared router simple, and it
    makes the "app has no re-execution" cases real. (c) would make every test's router depend on the URL.
- Also noted: G7 turned on re-execution for every request of the Web App. Tests that expected the browser's default 404
  page (rows without re-execution) can't pass in this app as it is; option (a) would restore that case.

**Determinism:** the legacy re-execution tests had no timing issues. The 404 status is a console error in Chromium, which
the tests now wait for (`BrowserConsole.WaitForErrorAsync`).

**Validation (all of G8):** the G8 classes in all 19 configurations: 122 passed, 2 failed, both with
`net::ERR_NETWORK_CHANGED` from the machine; the two configurations passed on rerun (56 passed). Smoke 31/31.

### G8 summary

- Migrated: EnhancedNavigationTest 35/37 methods; StreamingRenderingTest +5 (all 12 now covered);
  SectionsWithStreamingRenderingTest 1/1; RenderingTest 4/5; MultibyteComponentTypeNameTest 1/1; ResourceCollectionTest
  2/3; NoInteractivityTest +6 (7/24 with the pilot's); UnifiedRoutingTests 7/7 methods, 9/15 rows.
- Skipped: 2 scroll theories (instrumentation port), `RenderBatchQueuedAfterRedirectionIsNotProcessed`,
  `ErrorHandlingTest` (no positive fence), the auto-pause resource test (G14), the auth test (G16), the not-found matrix
  (14 methods; design decision above), the path-base rows (A2).
- Failing: none.
- Top findings: enhanced navigation doesn't remove script-added content after Blazor starts (possible framework bug);
  `RunAndWaitForBlazorNavigationAsync` replaces all legacy staleness checks; per-test app shapes (not-found matrix) are the
  next design question for the suite's single router.

## G9: Render modes and state

Done in the main session. Committed in parts.

### Part 1: legacy InteractivityTest (rest)

**Migrated** (all `[RequiresMixedRenderModes]`, components with their own render modes on static pages):
- To `InteractiveRootComponentTest` (the pilot's class for the streaming-interactivity page): 
  `DynamicallyAddedSsrComponent_CanBecomeInteractive_AfterEnhancedNavigation` (4),
  `MultipleDynamicallyAddedSsrComponents_...` (3), `DynamicallyAddedSsrComponents_CanBecomeInteractive_AfterStreamingRenderingCompletes`
  and `..._AfterInitialPageLoadCompletes` (one method, 6 rows), `InteractiveRootComponents_CanReceiveSsrParameterUpdates_*`
  (2 methods → 6 rows), `InteractiveRootComponents_GetReinitialized_WhenNoKeyIsProvided_*` (2 → 6 rows),
  `InteractiveRootComponents_CanGetDisposed_FromStreamingRenderingUpdate` (3),
  `DynamicallyAddedSsrComponents_CanGetRemoved_BeforeStreamingRenderingCompletes` (3),
  `Circuit_ShutsDown_WhenAllBlazorServerComponentsGetRemoved`.
- New `PersistentStateTest`: the Server and WebAssembly variants of the state persistence tests (14 cases: plain and
  declarative, services state, all render modes at once, first-render only, multiple and multiple-root), and
  `NavigationManagerCanRefreshSSRPageWhenServerInteractivityEnabled`. The Auto variants were the pilot's.
- New `InteractiveComponentsTest`: type-level and call-site render modes, including the C# union parameter tests
  (18 cases from 7 legacy methods).

**Skipped:**
- `ReconnectionHandler_DoesNotRun_AfterIntentionallyShuttingDownTheCircuit`: an absence ("no reconnection attempt") that
  the legacy test checks with `Task.Delay(5000)`. No positive fence: a reconnection attempt starts on a timer, and nothing
  observable happens when it doesn't. Proposal: the library's circuit helper could expose Blazor's reconnection state
  (it already detects the reconnection classes), so a test could assert "no reconnection is scheduled" right after the
  intentional shutdown. Needs framework knowledge of whether a reconnection is pending; not available publicly.
- `CanRenderInteractiveWebAssemblyComponentFromRazorClassLibraryThatIsNotExplicitlyReferenced`: needs an RCL that the
  WebAssembly client doesn't reference, a build variant (gap A4).
- `CacheView_CacheHit_RendersInteractiveComponent` (2 rows): with the cache view tests (G15).

**Findings:**
- The streaming-interactivity page sends updates to the open response from another tab (`target="_blank"` links).
  `Page.RunAndWaitForPopupAsync` plus the tab's "Updated state" response works well, but each update is a round trip
  that the test must then observe on the page. The legacy test clicked "update" links repeatedly without waiting, which
  can send the same (stale) state twice; the new test waits for the link's next state after each update.
- The legacy "not interactive while streaming" intermediate checks (a click that must not increment) are absence checks
  without a fence. The new tests keep the observable state (`False`, or nothing rendered) and rely on the pilot's
  `StreamingWithInteractivityTest` for the fenced "doesn't activate early" claim.
- The page's streaming state is a static channel (from the pilot): fine sequentially, not safe for parallel tests.
  Candidate for server locks like the streaming pages.

**Validation:** mixed render modes configuration: InteractiveRootComponentTest 38, PersistentStateTest (+Auto) 24,
InteractiveComponentsTest 18, all passed.

### Part 2: remaining InteractivityTest, GlobalInteractivityTest, RenderFragmentSerializationTest, InteractiveHostRendermodeTest

**Migrated:**
- `InteractiveRootComponentTest` + `InteractiveServerRootComponents_CanBecomeInteractive_WithoutInterferingWithOtherCircuits`
  (a second tab with `Context.NewPageAsync()`; the second tab's own circuit handling a click is the fence before
  asserting its streamed counter is still not interactive).
- New `InteractiveNotFoundTest`: `NavigatesWithInteractivityByRequestRedirection` (2, mixed; the SSR navigate-to pages now
  have `[ExcludeFromInteractiveRouting]`, so they stay static in interactive apps like the legacy app's pages),
  `ProgrammaticNavigationToNotExistingPathReExecutesTo404` and `LinkNavigationToNotExistingPathReExecutesTo404` (one
  method, 4 rows), `BrowserNavigationToNotExistingPathReExecutesTo404_Interactive` with
  `PersistedState_IsEmitted_OnReExecutedPage` (global interactivity with prerendering: the re-executed not-found page
  becomes interactive and restores its prerendered state). The not-found page got a counter and a persisted-state
  component for this. Legacy `BrowserNavigationToNotExistingPathReExecutesTo404` (2 rows) maps to NoInteractivityTest's.
- New `GlobalInteractivityTest`: navigation between static and interactive pages and back (3; the "static via URL" page
  becomes a second static-by-attribute page, since this app has no URL rule), `CanRenderNotFoundInteractive` (the custom
  not-found page rows), `CanRenderNotFoundPage_SSR` (2, with `CanSetNotFoundStatus` as the 404 check),
  `HeadRequestReturnsSuccessWithNoBody`. They run in every configuration that applies (global interactivity, prerendering),
  not only global WebAssembly like the legacy app.
- New `RenderFragmentSerializationTest` (7 methods, 14 cases) and `InteractiveHostRendermodeTest` (4).

**Skipped:**
- `InteractivityTest.InteractiveServerRootComponent_CanAccessCircuitContext`: with the circuit context tests (G14).
- `GlobalInteractivityTest`: `CanRenderNotFoundInteractive` without a custom page (2), `CanRenderNotFoundIfNotFoundPageTypeNotProvided_SSR`
  (2), `CanRenderNotFoundPage_Interactive` and `DoesNotReExecuteIf404WasHandled_Interactive` (4), `StatusCodePagesWithReExecution`
  (covered in NoInteractivityTest): they need app variants without a `NotFoundPage` or with interactive not-found triggers
  inside static pages; same design question as G8's not-found matrix.
- `StatePersistenceTest` (6 methods, 34 cases): **not migrated in this pass (effort, no blocker)**. Each row navigates
  through a page without components, starts Blazor manually, uses a per-row streaming ID, and for Auto blocks and then
  unblocks WebAssembly downloads and reloads to check both runtimes. Mapping: manual start → `[BlazorStartOption]`/
  `StartBlazorAsync`; streaming IDs → server locks; Auto runtime switching → `WebAssemblyDownloadLock` and
  `PrepareAutoRenderModeVisitAsync`. All exist; it's a careful port of ~500 lines.
- `SaveStateTest` (3): components prerendered from an MVC/Razor Pages host (`AspNetSiteServerFixture`), gap A1.

**Library API friction:**
- Tests need "the interactive renderer has rendered this component" often; scenario components show `RendererInfo` for
  it. That works, but every scenario repeats it. `locator.WaitForInteractiveAsync()` covers waiting; a way to read which
  renderer rendered an element (`locator.GetRendererAsync()`?) would replace the per-scenario markers. Low priority.
- Multi-tab tests work naturally with `Context.NewPageAsync()`; the console and server log cover every page of the context.

**Validation:** InteractiveRootComponentTest, PersistentStateTest, InteractiveComponentsTest, RenderFragmentSerializationTest,
InteractiveHostRendermodeTest in the mixed configuration; GlobalInteractivityTest in 7 configurations; InteractiveNotFoundTest,
NoInteractivityTest and RoutingTest (the not-found page changed) in 6 configurations: all passed except one
`net::ERR_NETWORK_CHANGED`.

## G10: SSR forms and validation

Done in the main session.

**Migrated** (all [RequiresStaticRendering]):
- `FormWithParentBindingContextTest`: 29 of 73 methods (42 cases), **converted by a script** (`convert-forms.py` in the
  session files): each legacy method becomes an MSTest method that calls a hand-ported `DispatchToFormCoreAsync`; its
  Selenium waits map to Playwright assertions; `SuppressEnhancedNavigation` maps to
  `[BlazorStartOption("ssr.disableDomPreservation", ...)]` (with `FromParameter` for the theory rows). The helper checks
  "enhanced or not" with `performance.timeOrigin` instead of element staleness, 500s through the console and server log,
  and 400s through the console.
- 66 of the legacy test app's form pages, copied by a script into the Web App (`Components/Pages/Forms`), since they use
  server-only services (`IHttpContextAccessor`, antiforgery, `HttpContext`). The Web App now has nullable
  *annotations* (like the scenarios) and `AddHttpContextAccessor`, and a never-ending endpoint for
  `CanPostRedirectGet_OnGoingRequest` (it waits on `RequestAborted`, not a timer).
- `FormWithNoBackForwardCacheTest` (2): Playwright's Chromium doesn't use the back/forward cache, so it needs nothing
  special.
- `ClientValidationTest`: 9 of 11. The streaming case's page used `Task.Delay(100)` to put the form in a streamed
  update; it now waits for the streaming end lock, and the test checks the form isn't there before it releases it (the
  legacy test passed even if the form came in the initial response).

**Skipped:**
- `FormWithParentBindingContextTest`, **44 methods deferred (mechanical, no blocker)**: their legacy bodies use per-test
  callbacks (`AssertErrors`, `UpdateFormAction`), raw element queries, temp files, or `GetExpectedActionValue`,
  which the conversion script doesn't handle. A second pass needs the helper's callbacks as `Func<Task>` and hand edits:
  DataAnnotationsWorkForForms, DataContractAttributesWorkForForms, MultipleParametersMultipleFormsDoNotConflict, MultipleParametersMultipleFormsBindsToCorrectForm, CanBindMultipleParametersToTheDefaultForm, CanChangeFormParameterNames, CanDisplayErrorsFromMultipleParametersToTheDefaultForm, CanHandleBindingErrorsBindParameterToTheDefaultForm, CanBindComplexTypeToDefaultForm, CanBreakFormIntoMultipleComponents, CanBreakFormIntoMultipleComponentsDisplaysErrorsCorrectly, CanDisplayBindingErrorsComplexTypeToDefaultForm, CanBindDictionaryToDefaultForm, CanDisplayBindingErrorsDictionaryToDefaultForm, CanBindCollectionsToDefaultForm, CanDisplayBindingErrorsCollectionsToDefaultForm, CanHandleBindingErrorsBindParameterToNamedForm, FormWithNullableDateTime, CanPostFormsWithStreamingRenderingAsync, CanModifyTheHttpResponseDuringEventHandling, CanUsePlainForm, CanHandleFormPostNonStreamingRenderingAsyncHandler, HandleErrorsOutsideErrorBoundary_OnInitialRender, HandleErrorsOutsideErrorBoundary_SynchronouslyInSubmitEvent, HandleErrorsOutsideErrorBoundary_AsynchronouslyInSubmitEvent, HandleErrorsInsideErrorBoundary_OnInitialRender, HandleErrorsInsideErrorBoundary_SynchronouslyInSubmitEvent, HandleErrorsInsideErrorBoundary_AsynchronouslyInSubmitEvent, CanPostRedirectGet_Synchronous, CanPostRedirectGet_Asynchronous, CanMutateDataSuppliedFromForm, PostingCollectionsThatExceedTheLimitFails, PostingMaxRecursionDepthExceedTheLimitFails, PostingFormWithErrorsDoesNotExceedMaximumErrors, CanBindToFormWithFiles, EditFormRecursiveBinding, RadioButtonGetsResetAfterSubmittingEnhancedForm, SubmitButtonFormactionAttributeOverridesEnhancedFormAction, FormNotEnhancedWhenMethodEqualsDialog, FormNotEnhancedWhenFormmethodEqualsDialog, FormNotEnhancedWhenTargetIsNotEqualSelf, FormNotEnhancedWhenFormtargetIsNotEqualSelf, EnhancedFormThatCallsNavigationManagerRefreshDoesNotPushHistoryEntry, EnhancedFormThatCallsNavigationManagerRefreshDoesNotPushHistoryEntry_Streaming.
- `CanUseAntiforgeryTokenInWasm`, `CanUseAntiforgeryTokenWithServerInteractivity`, `AntiforgeryTests` (2),
  `AddValidationIntegrationTest` (1), `ClientValidationTest.InteractiveRenderMode_EmitsNoCarrier`: forms inside
  interactive components on static pages. They belong in the scenarios with `[RequiresMixedRenderModes]`; the pages
  use the legacy `TestContentPackage` components. Not ported in this pass.
- `ClientValidationTest.LocalizedValidation_RoundTripsAcrossCultureSwitches` and `AsyncValidationStaticSsrTest` (2):
  their pages use BasicTestApp's localized validation models and resources. Portable; not ported in this pass.
- `NamedFormNoParentBindingContextTest` (1): needs a different root component for the app
  (`NamedFormContextNoFormContextApp`), an app variant.

**Findings:**
- **A layout in its own folder's `_Imports.razor` renders itself forever.** Copying the legacy pages put
  `FormsLayout` next to an `_Imports.razor` with `@layout FormsLayout`, so the layout was its own layout: every page
  hung with one core busy and no log entry, and the test only saw navigation timeouts. Found by running the app directly
  and measuring CPU. A framework guard (or analyzer) for a layout whose layout is itself would have saved time; the
  library could also report "the server is busy on this request" in navigation timeouts (the server log showed the
  request started but never finished).
- **Development vs Production.** The library always runs apps in Development, so 400 responses carry the framework's
  explanation (`"The POST request does not specify which form is being submitted..."`) where the legacy app sent none
  and enhanced navigation showed `"Error: 400"`. The tests now check the 400 in the console and that the page was
  replaced. Gap A3 (a per-test environment option) would let tests check the Production shape.
- Script conversion works for data-driven legacy tests with one helper: 29 methods in minutes, with a few post-fixes
  (strict-mode locators where the legacy pages repeat IDs, `.First`; line endings; an option set through a record
  property). It doesn't scale to tests with callbacks.

**Validation:** static configuration: FormWithParentBindingContextTest 42, FormWithNoBackForwardCacheTest 2,
ClientValidationTest 9: all passed. Smoke 31/31.

## G11: Media, files, storage

Done in the main session.

**Migrated** (`[RequiresInteractivity]` unless noted; scenarios in `Media/`, `InputFile/`):
- `ImageTest`: 9 of 11. `VideoTest`: 4 of 4. They now run in every interactive configuration; the legacy classes ran
  only with WebAssembly (no Server subclass). The scenarios reference `Microsoft.AspNetCore.Components.Media`.
- `FileDownloadTest`: 5 of 7, with **Playwright's download events instead of patching
  `Blazor._internal.BinaryMedia.downloadAsync`** (principle 2). `IDownload.SuggestedFilename` replaces the patched
  "last file name"; for "no download starts" (initial render, blank file name), a later real download is the fence: the
  app handles the clicks in order, and the test asserts it's the only download. Red check: giving the blank link a file
  name fails the test with "blank.txt, test.png".
- `InputFileTest`: 7 of 7, with `SetInputFilesAsync(FilePayload)` from memory instead of temporary files.
- `ProtectedBrowserStorageUsageTest`: 4 of 4 (as 2 methods × 2 rows), `[RequiresMixedRenderModes]`: the component uses
  server-only types, so it lives in the Web App with the Server render mode on a static page. A new tab is
  `Context.NewPageAsync()`.

**Skipped:**
- `ImageTest.Image_CompletesLoad_AfterArtificialDelay`, `ImageCache_PersistsAcrossPageReloads`,
  `FileDownloadTest.RapidClicks_CancelsFirstAndStartsSecond`, `ErrorDownload_SetsErrorState`: they patch
  `Blazor._internal.BinaryMedia` to delay, count or fail media loads. Proposal: hold the bytes on the .NET side instead,
  with a scenario `Stream` that waits for a gate (a server lock for Server; a page button completing a
  `TaskCompletionSource` for WebAssembly/WebView), which makes "loading" observable without internals; failures via a
  stream that throws. For the cache test, `Page.RouteAsync`/`context.Tracing` can't see Cache Storage hits; the
  component could log "from cache" (it already logs `CacheHit` at Debug) and the test could read the server log for
  Server, but not for WebAssembly. Moderate; follow-up.
- `ProtectedBrowserStorageInjectionTest` (2): checks that injecting `ProtectedLocalStorage` throws on WebAssembly and not
  on Server; the component references server-only types, which the scenarios (also compiled for WebAssembly) can't.
  Needs a WebAssembly-side variant of the component; small follow-up.

**Failing (framework bug):** `ImageTest.InvalidMimeImage_SetsErrorState` on every Server-rendered configuration
(Server, Auto first visit) and WebView; passes on WebAssembly.
- `blazor.web.js` sets `data-state="error"` on the `<img>` when the browser can't decode the blob. The component doesn't
  know: its render after the stream completes has no `data-state`. When that render arrives after the error event (Server
  and WebView, because of the round trip), it removes the attribute. With WebAssembly the render comes first.
- The legacy test ran only with WebAssembly. A first port was flaky on Server (the outcome is a race); the test now waits
  until the browser has rejected the image (`complete` and `naturalWidth == 0`) and for another render of the component
  (loading another image) as a fence, then reads the attribute: 3/3 failures on Server/WebView/Auto, 3/3 passes on
  WebAssembly, and the same in the full G11 matrix.
- Probable fix: the media JS reports the decode error to .NET (or the component renders `data-state` from a JS-reported
  state) instead of setting the attribute behind the renderer's back. No existing issue found by title; not filed.

**Library API friction:**
- Selenium's `GetAttribute("naturalWidth")` returned properties; Playwright's `GetAttributeAsync` doesn't. Tests use
  `EvaluateAsync` for DOM properties. Fine, but worth a migration-guide note.
- Legacy test components repeat element IDs (two `#exception-message`, two `#send` in G10); Playwright's strict mode
  rejects them. Tests use `.First`, matching Selenium's first-match behavior. A migration-guide note.
- `Page.Download` and `SetInputFilesAsync` cover files natively; no library API needed.

**Validation:** the G11 classes in all 19 configurations: 445 passed, 9 failed (the bug above), 97 skipped.

## G12: QuickGrid

Done in the main session.

**Migrated:** all 43 methods (45 cases).
- `QuickGridTest` (14), `[RequiresInteractivity]`. The BasicTestApp components got routes (`quickgrid/sample`,
  `quickgrid/filter`, `quickgrid/virtualize[/{TestConfiguration}]`); the mount parameter `"no-provider-render"` is now a
  route parameter. `CanCloseColumnOptionsByBlurring` clicked an element of BasicTestApp's host page; it now clicks the
  scenario's heading.
- `QuickGridInteractiveTest` (9, 10 cases), `[RequiresInteractivity]`: the legacy page was Server-only
  (`@rendermode InteractiveServer` on a TestServer page); the copy has no render mode and now runs in every interactive
  configuration (WebAssembly, Auto, standalone, WebView too).
- `QuickGridInteractiveCompatTest` (7, 8 cases): the legacy fixture passed `--DisableUrlDrivenNavigation=true`, which
  made the test server set an AppContext switch through reflection. Now
  `[AppContextSwitch("Microsoft.AspNetCore.Components.QuickGrid.EnableUrlBasedQuickGridNavigationAndSorting", false)]`
  with `[RequiresCircuit]`: the library sets switches only in the app's .NET process, so it can't reach WebAssembly
  code (same as the legacy test, which ran only with Server).
- `QuickGridNoInteractivityTest` (13), `[RequiresStaticRendering]`, against the same `/quickgrid` page.
- Three of the four classes were converted with a generic Selenium → Playwright script (`convert-generic.py`, a
  generalization of G10's script); it converted 19 of 43 methods, and the rest (element-scoped finds, `Keys.Enter`,
  `SwitchTo().ActiveElement()`, `ComputedAccessibleLabel`, `getComputedStyle`) were done by hand with
  `ToHaveAccessibleNameAsync`, `ToBeFocusedAsync`, `ToHaveCSSAsync`.

**Determinism:**
- `Filter*DoesNotCauseExtraRefresh` asserted "the provider ran 2 times", which passes if an extra refresh comes later.
  Fence: click the same button again and expect 3; the renderer handles that click after any refresh the first one
  caused. Red check: a deferred extra `RefreshDataAsync` in the page fails the test.
- `ItemsProviderCalledOnceWithVirtualize`: the test waits for the virtualized rows before it reads the count (the
  provider's `StateHasChanged` render comes before them). Weaker than a fence; no user action to fence with.
- `SortByTypeMismatchVirtualizedShowsClearError` has `[AllowErrors("Column 'Summary' expects item type")]`: the
  `ErrorBoundary` logs the exception that the test causes as a console error with WebAssembly.

**Findings:**
- **Adding a project reference to the scenarios needs a restore.** The hosts get the scenarios' transitive references
  (here QuickGrid's `QuickGrid.razor.js` and scoped CSS) from `project.assets.json`; after `--no-restore` builds, the
  hosts' static web assets endpoints silently missed QuickGrid's assets, and every interactive test failed with a 404
  for `_content/Microsoft.AspNetCore.Components.QuickGrid/QuickGrid.razor.js` (and `cursor: auto` for a scoped style).
  The library's error report made it obvious. Worth a README note for the suite: restore after changing references.
- **Possible redundant QuickGrid refresh on URL-driven paging.** With the default URL-based paging, one "next page" click
  on `quickgrid/filter` calls the items provider twice (count 1 → 3) on Server and WebAssembly. Probably the navigation
  re-renders the page and `OnParametersSetAsync` refreshes once and the `PaginationState` subscription refreshes again.
  Not covered by any legacy test; not investigated further or filed.
- `ProvideVirtualizedItems` debounces with `Task.Delay(100)`; virtualized tests wait on rows, so this only adds time.

**Validation:** QuickGrid classes in all 19 configurations: 502 passed, 346 skipped (configuration conditions), 7
failed with `net::ERR_NETWORK_CHANGED` (this machine's network noise); rerunning those 4 configurations: every test
passed in each configuration across the two runs (the rerun had 3 other noise failures).

## G14: Circuits

Done in the main session.

**Already covered before this group:** `CircuitGracefulTerminationTests` (6) → `CircuitGracefulTerminationTest`;
`EndpointsServerReconnectionTest` (5) → `CircuitReconnectionTest`. G9's deferred
`InteractivityTest.InteractiveServerRootComponent_CanAccessCircuitContext` is covered by `CircuitContextTest` below
(the Server configurations make the scenario an interactive Server root).

**Migrated** (34 methods; all `[RequiresCircuit]` unless noted; scenarios in `Circuits/`):
- `CircuitTests` (3, 9 cases): `circuit/reliability` (the lifecycle-throwing components), `circuit/navigation-failure`.
- `CircuitContextTest` (2): the circuit-context probe is an interface in the scenarios (`ICircuitContextProbe`) that the
  Web App implements as a `CircuitHandler`; the "mounted later" case is an interactive navigation from another page; the
  JS→.NET call uses a collocated JS module instead of a global script.
- `ServerNestedOptionsTest` (1): `[BlazorStartOption("circuit.reconnectionOptions.retryIntervalMilliseconds", 5000)]`.
  The Selenium page passed a *function* for the interval, which start options from a test can't express (see API
  proposals).
- `ServerReconnectionTest` (3) + `ServerReconnectionCustomUITest` (2) → `ServerReconnectionTest` (5), with the library's
  `DisconnectCircuitAsync`/`GetReconnectionUI` instead of `Blazor._internal.forceCloseConnection`. The custom UI is the
  Blazor Web App template's `ReconnectModal`, which `App.razor` renders for `?custom-reconnect-ui`.
- `ServerReconnectionWithoutStateTest` (2), `ServerResumeTests` (4), `ServerResumeWithExpiredStateTest` (1):
  `[RequiresPrerendering]` (new condition: the "5" that the tests expect comes from prerendering), circuit options with
  `[AppConfiguration("CircuitOptions:...")]`. The legacy CustomUI subclasses are a `useCustomReconnectionUI` data row.
  The page reloads are checked with `RunAndWaitForBlazorNavigationAsync` (`FullPageLoad`).
- `ServerTriggeredPauseTest` (11) + `H2_CustomUIServerTriggeredPauseTest` (1) → `ServerTriggeredPauseTest` (12): the
  server pause is an interface in the scenarios (`IServerCircuitPause`) implemented by a scoped `CircuitHandler` in the
  Web App; the page's buttons do the multi-step JavaScript (click + pause in one turn, `Blazor.pauseCircuit()` +
  server pause, `Blazor.resumeCircuit()` while paused) that the Selenium tests injected with `DotNet.invokeMethodAsync`.
- `AutoPauseTests` (3) and `AutoPauseEnhancedNavigationTests` (1, 2 rows; `[RequiresMixedRenderModes]`, Web App pages
  `auto-pause/*`): the Web App references `Microsoft.AspNetCore.Components.Server.AutoPause` and renders
  `<ConfigureBrowser>` for `?auto-pause-delay-ms`; the scenarios' JS initializer records the circuit's pausing handler
  calls (`window.autoPauseEvents`); a suite helper emulates the tab's visibility (`PageVisibilityExtensions`), as the
  Selenium base class did.

**Skipped:**
- `AutoPauseDeferralTests` (53 methods, 62 cases): "the pause stays deferred while X is in flight" is checked by
  watching for an observation window (`Thread.Sleep` loops, `PauseDelayMs * 5`), plus ~10 dedicated pages, an HTTP gate
  endpoint, service workers, and JS hooks. Porting needs a deterministic design for "deferred": either a positive
  signal from the auto-pause manager (it has no logging; a debug log or an event like "pause deferred by N handlers"
  would do), or Playwright's Clock API (see below) to run the page's time past the delay while the operation is gated.
  Large; deferred.
- `ServerTransportsTest` (6) and `WebSocketCompressionTests` (3 methods × 5 configurations): they configure the server
  endpoint per test (`MapBlazorHub` transports, `ServerComponentsEndpointOptions.DisableWebSocketCompression`,
  `ContentSecurityFrameAncestorsPolicy`, `ConfigureWebSocketAcceptContext`) and start Blazor with function-valued
  options (`configureSignalR`, a WebSocket that throws). The suite has no per-test hook for endpoint options (they
  aren't services) or for function-valued start options. Proposals below.
- ~~The `HybridCacheServerResumeTests` variant~~: done in G15, once the Web App referenced HybridCache: a
  `useHybridCache` data row of `ServerResumeTests` with `[HybridCacheStore]` (4 cases, passing).

**Framework findings:**
- **Secondary `ObjectDisposedException` after a sync `SetParametersAsync` exception** (deterministic, every Server
  configuration). When a child throws synchronously from `SetParametersAsync` while its parent renders, the circuit ends,
  and the in-progress diff then runs against the disposed renderer: the server logs a second "Unhandled exception in
  circuit" with `ObjectDisposedException` at `ArrayBuilder.GrowBuffer` ← `RenderTreeDiffBuilder.InsertNewFrame`. The
  Selenium test never read the server log. `CircuitTests.ComponentLifecycleMethodThrowsExceptionTerminatesTheCircuit
  ("setparameters-sync-throw")` stays failing. No existing issue found.
- **The paused UI offers "Resume" before the pause has finished.** `CircuitManager.pause()` shows the paused UI, then
  invokes `PauseCircuit`; `resume()` returns `false` while the pause is in progress, so a click on Resume in that window
  makes the reconnection UI reload the page and the state is lost. The tests hit it under load (resumes that reloaded,
  counts back to 0); the Selenium tests had the same race, hidden by Selenium's latency. It also made the expired-state
  test able to pass without the expiry. The tests now wait for the end of the pause (the client closes the connection:
  "Connection disconnected." at Information level). Probable fix: show the resume button only when the pause completes,
  or make `resume()` wait for the pause instead of failing.
- **Ungraceful disconnect → resume is racy** with `DisconnectedCircuitMaxRetained = 0`: the server persists the evicted
  circuit in the background, and a quick resume finds no state and reloads the page. Arguably by design (eviction is
  asynchronous); the tests wait for the circuit's `DisposeStarted` debug event (which follows the persistence) before
  they let the client reconnect. A test-visible "circuit persisted" event would be clearer.
- `ResumeWhilePausing_ResumeRejectedThenSucceedsAfterPause`'s name doesn't match the framework: `Blazor.resumeCircuit()`
  returns `false` during a pause rather than waiting. The Selenium test passed only because it was slow; the port
  resumes after the pause and says so.
- In Development (which the library forces), a `LocationChanged` handler exception reaches the client as the detailed
  exception, without "Location change failed."; the test waits for `LocationChangeException` (gap A3 again).

**Infrastructure changes:**
- `App.razor`: `#blazor-error-ui` is hidden by `App.razor.css` instead of an inline style, so pages can test a strict
  `style-src 'self'` policy; `ReconnectModal` (from the template) for `?custom-reconnect-ui`; `ConfigureBrowser` with
  auto-pause for `?auto-pause-delay-ms`.
- `Program.cs`: `CircuitContextProbe` and `ServerCircuitPause` circuit handlers when the app runs Server components.
- Suite: `[RequiresPrerendering]`, `CircuitResumeExtensions` (disconnect/resume and pause/resume steps with their
  waits), `PageVisibilityExtensions`.
- **Restore after adding project references** (again, see G12): the Web App's new `Server.AutoPause` reference needed a
  restore for its JS initializer to reach the static web assets.

**Determinism techniques:**
- Waiting for the end of a pause through a console message (SignalR's "Connection disconnected.") and for server-side
  persistence through a debug server-log event (`DisposeStarted`), with `ServerLog.ClearAsync()`/`BrowserConsole.ClearAsync()`
  before each step so repeated waits see new entries.
- **Playwright's Clock API for "the timer doesn't fire"**: `HiddenTab_BecomesVisibleBeforeDelay_DoesNotPause` installs
  fake timers, pauses the page's clock, hides and shows the tab, runs the clock 1 s past the 200 ms delay, and then checks
  that no pause happened. Red check: without the "show", the run fires the pause and the test fails. The Selenium test
  clicked right away, before the delay, so it couldn't fail if the cancellation broke. This is the first absence check in
  the pilot that needs no fence; it works for page timers (not server timers).
- Writing JS results to `<html data-*>` instead of a component's element: the resumed circuit renders the component
  again and wiped them.
- Red checks: long retention period → `ReloadsPage_AfterClientPause_WithExpiredState` fails (no reload); clock fence
  above.

**Library API proposals:**
- **Per-test server endpoint options** (blocks `ServerTransportsTest`, `WebSocketCompressionTests`). Variants: (a) the
  hosts apply `IConfigureOptions<ServerComponentsEndpointOptions>` registered by `options.App.ConfigureServices(...)` when
  they map the endpoints (a host convention, no library change; small); (b) a library option
  `options.App.ConfigureServerEndpoint(static o => ...)` that the host must honor (needs a host contract); (c) app
  variants with `[AppConfiguration]` keys. Recommendation: (a), documented as a host convention.
- **Function-valued Blazor.start options** (`configureSignalR`, `retryIntervalMilliseconds` as a function, circuit
  handlers): `BlazorStartOption` only takes JSON values. Variant: `options.BlazorStart.Customize("module.js")`, a module
  whose `beforeWebStart(options)` the library loads; today the suite's JS initializer does it per query parameter
  (circuit pausing handlers).
- **Visibility emulation** (`Page.SetVisibilityAsync(hidden)`), and possibly a clock-based helper for "timer doesn't
  fire" checks. Playwright has no visibility emulation; the script is small but easy to get wrong.
- **Circuit pause/resume helpers**: `Page.PauseCircuitAsync()` that returns when the pause has finished (the library can
  observe the internal state), and `Page.ResumeCircuitAsync()`. The suite helpers needed the console as a side channel.
- `ServerLog.WaitForEventAsync` returns the first match since the last clear, so repeated steps need `ClearAsync()`
  first; a `WaitForNextEventAsync` (only entries after the call) would be less error-prone.

**Validation:** the G14 classes in the 8 circuit configurations: 276 passed, 8 failed (the `setparameters-sync-throw`
row, once per configuration), 60 skipped (conditions); auto-pause classes in 5 configurations: 17 passed.

## G15: Session, TempData, CacheView

Done in the main session. All 41 methods migrated (57 cases); one fails on a framework bug.

**Migrated** (`[RequiresStaticRendering]` unless noted; pages copied into the Web App's `Components/Pages/{TempData,
Session,StreamingSession,CacheView}` with `[ExcludeFromInteractiveRouting]`, since they use `HttpContext`-based
features):
- `TempDataCookieTest` (11) + `TempDataSessionStorageTest` (10) → `TempDataTest` (10 methods × provider data row,
  `[SessionTempData(FromParameter = "useSession")]`) and `TempDataStreamingTest` (1). The session rows check the
  cookies after each test, as the Selenium class did in `DisposeAsync`.
- `SupplyParameterFromSessionAttributeTest` (4).
- `SupplyParameterFromInteractiveTest` (2): `[RequiresInteractivity]`+`[RequiresServerSideRendering]`. The Selenium test
  checked "(empty)" with an empty session, which passes whether or not the attribute works. The port first stores a
  value, sees it in the prerendered HTML (`assertServerRenderedOutput`), and then checks that the interactive render
  doesn't get it.
- `StreamingSessionPersistenceTest` (4): the pages wait on the streaming end lock instead of `Task.Delay(100)`, so the
  writes deterministically come after the response has started.
- `CacheViewTestBase` (10, as `CacheViewMemoryCacheTest` and `CacheViewHybridCacheTest`) → `CacheViewTest` (10 ×
  store data row, `[HybridCacheStore(FromParameter = "useHybridCache")]`). HEAD requests use Playwright's
  `Page.APIRequest.HeadAsync` (the context's base URL and cookies), not an `HttpClient`.

**Framework findings:**
- **A streaming page that subscribes to the session after the response starts makes the request fail** (deterministic):
  on the first request, `SessionEstablishmentHelper` logs the intended warning ("Session state was not persisted ...
  the response has already started"), but `SessionCascadingValueSupplier.PersistAllValues()` then still calls
  `ISession.Set`, which throws "The session cannot be established after the response has started". The exception is
  unhandled, Kestrel resets the connection, and the browser loses the end of the response (`ERR_CONNECTION_RESET`;
  in one run the last chunk had arrived, in another it hadn't). The Selenium test read only the next page, so it
  passed. `StreamingSessionPersistenceTest.StreamingSSR_DeferredChildSubscription_DoesNotPersistSession_OnFirstRequest`
  stays failing. Related but closed: #69135.
- **[SupplyParameterFromSession]/[SupplyParameterFromTempData] differ by render mode when interactive**: with Server,
  the server's supplier sets the property to `null` (overwriting its initializer); with WebAssembly, nothing supplies
  it, so it keeps its initial value. The test accepts both ("not supplied"); minor, worth a look.

**Library API friction:**
- **One service override per app, last one wins silently.** `ServerStartOptions.ConfigureServices` stores a single
  method; a method attribute's override replaced by `ConfigureAppAsync`'s (or the class's by the method's) drops the
  other without an error. The suite hit it twice (the session TempData rows lost their provider; the streaming lock
  replaced the session provider). The "App options:" output line showed it, once looked for. Workaround: one combined
  static method per class. **Proposal:** make service overrides a list applied in order (assembly → class → method →
  `ConfigureAppAsync`), keyed by the list for app sharing; or at least throw when one level replaces another's
  override. Recommendation: the list; it matches `ConfigureTestServices` in WebApplicationFactory, which composes.
- **Custom `TestOptionAttribute`s work well**: `[SessionTempData]` and `[HybridCacheStore]` are 20 lines each with
  `FromParameter` support through the protected `GetValue`. A generic `[ServiceOverride(typeof(T), nameof(T.Method),
  FromParameter = ...)]` in the library would cover both.
- `Page.APIRequest` covers non-browser HTTP (HEAD, headers) with the context's cookies; no `App.CreateHttpClient` needed
  for these tests (compare the G8 proposal, which was about streaming responses).

**Infrastructure changes:** the Web App adds the session (`AddDistributedMemoryCache`, `AddSession`, `UseSession`) for
every test (no cookie unless a page uses it) and references `Microsoft.Extensions.Caching.Hybrid` for the HybridCache
rows (also used by G14's resume tests).

**Validation:** the G15 classes in all 19 configurations: 64 passed, 1 failed (the bug above), 904 skipped (conditions;
these are static-rendering tests).

## G16: Authentication (skipped)

All 27 methods (32 cases) skipped: `AuthTest` (17), `ServerAuthTest` (4, 7 cases), `ServerRenderedAuthenticationStateTest`
(3, 5 cases), `DefaultAuthenticationStateSerializationOptionsTest` (1), `RemoteAuthenticationTest` (2).

**Why:** every test depends on how the shared hosts sign a user in and carry the auth state across render modes, a
design decision for the suite rather than a migration step:
- the Selenium apps used an insecure fake sign-in (a `username` query parameter or a sign-in page that set a cookie, a
  middleware that turned it into a principal), and WebAssembly fetched the state from an `/api/User` endpoint;
- `AuthTest`'s router cases need an authorizing router (`AuthorizeRouteView` with `Authorizing`/`NotAuthorized`
  content) — in this suite that's the shared `ScenarioPage`, and every host (standalone, WebView) would then need an
  `AuthenticationStateProvider`;
- `ServerAuthTest` revalidates the state over a classic Server app's circuit, including long polling;
- `RemoteAuthenticationTest` needs an MSAL WebAssembly app (another hosting shape, see G18).

**Proposal** (variants):
- (a) **Suite convention**: the Web App gets a test-only sign-in endpoint (`/_test/sign-in?name=&roles=`, cookie
  scheme), `AddCascadingAuthenticationState`, and auth-state serialization to WebAssembly (`AddAuthenticationStateSerialization`
  / `AddAuthenticationStateDeserialization`); `ScenarioPage` renders `AuthorizeRouteView`; the standalone and WebView hosts
  register a fixed anonymous provider; auth tests use `[RequiresWebApp]`. Cheap, but always on for every test.
- (b) **Library API**: `[SignedInAs("name", Roles = "...")]` / `Page.SignInAsync(...)`, backed by a test authentication
  scheme that the library adds to the app process (like its other hooks), so tests don't depend on a host convention;
  the host still needs to serialize the state to WebAssembly.
- (c) A dedicated auth app variant (gap A1) for the router and revalidation cases.

Recommendation: (b) for sign-in plus (a)'s serialization and `AuthorizeRouteView`, decided together with the app-variant
question (A1). The 4 `ServerRenderedAuthenticationStateTest`/`DefaultAuthenticationStateSerializationOptionsTest`
methods and `AuthTest`'s 8 `AuthorizeView`/cascading-state methods become cheap once sign-in exists.

## G17: WebAssembly configuration, environment, localization

Done in the main session. Already covered: `GlobalizationTest` (`ServerGlobalizationTest`/`WebAssemblyGlobalizationTest`).

**Migrated** (16 methods):
- `EnvironmentViewTest` (3), every configuration: scenario `config/environment-view`. The library runs apps in
  Development, so the Production branch of the tests runs only where a host reports Production.
- `BrowserConfigurationTest` (3), `[RequiresMixedRenderModes]`: Web App pages `browser-configuration/*` with
  `<ConfigureBrowser>` (environment variables, environment name, application culture) and a scenario component rendered
  with WebAssembly; the JS culture override is `[BlazorStartOption("webAssembly.applicationCulture", "fr-CA")]`.
- `WebAssemblyLoggingTest` (3 of 4), `[RequiresWebAssembly]`: the default console logger's critical messages, read from
  the console (`BrowserConsole.WaitForErrorAsync`) instead of Selenium's log API.
- `WebAssemblyConfigureRuntimeTest` (2) + `WebAssemblyNestedOptionsTest` (1) → `WebAssemblyConfigureRuntimeTest` (3):
  the scenarios' JS initializer sets `webAssembly.configureRuntime` for `?configure-runtime`; `[RequiresWebApp]` (new
  condition) for those two; `BlazorRuntimeApiWorks` runs in every WebAssembly configuration and expects "Release" (the
  runtime's build, not the app's; the Selenium test happened to run a Release app).
- `ServerLocalizationTest` (1, 2 rows) + `WebAssemblyLocalizationTest.CanSetCultureAndReadLocalizedResources` (1, 2 rows)
  → `LocalizationTest` (2 rows, all 19 configurations): a resx with a generated class in the scenarios and
  `[ScenarioCulture]`. The Server test's culture picker (a cookie read by request localization) becomes the app
  culture; the per-request mechanism is untested here.

**Skipped:**
- `WebAssemblyLoggingTest.LogsUsingCustomLogger` and the "[Custom logger]" lines of the other three: BasicTestApp's
  WebAssembly `Program` registered a logger provider. **The library's service overrides run in the server process;
  there's no per-test hook for WebAssembly services.** Proposal: a WebAssembly-side counterpart (e.g., the client
  `Program` calls a library hook that reads overrides named in the boot configuration or environment variables, which
  `ConfigureBrowser`/browser options already carry), or a suite convention keyed by an environment variable.
- `WebAssemblyConfigurationTest` (3) and `WebAssemblyConfigurationHostedTest` (2, one already skipped in the Selenium
  suite): they need `appsettings.json`/`appsettings.{Environment}.json` in the WebAssembly app's `wwwroot` and
  Production vs Development environments; the library always runs Development (gap A3). Small once A3 is decided.
- `WebAssemblyEnvironmentTest` (1): a "Staging" environment from the host (gap A3).
- `WebAssemblyLocalizationTest.CanSetCultureAndDifferentiateBetweenCurrentAndUICulture` (2 rows): `[ScenarioCulture]` sets
  one culture; it would need a UI-culture parameter. Small.
- `LocalizationTest` / `LocalizationDisabledTest` (Selenium names; 2): `Components:UseCultureFromServer` with request
  localization and a culture cookie endpoint, observed before Blazor starts (`suppress-autostart`; the library's
  `GoToWithBlazorScriptHeldAsync` would do). Needs request localization in the Web App; small-medium.
- `ServerBrowserConfigurationTest` (13 methods, 18 cases): three server fixtures with different browser options (log
  level, DOM preservation, circuit inactivity timeout, reconnection), manual `Blazor.start`, and a patched
  `window.WebSocket`. Needs per-test browser options (a `ConfigureBrowser` hook like the endpoint-options proposal in
  G14) and transport interception (Playwright's `RouteWebSocketAsync` could replace the patch). Medium; deferred.

**Framework findings:**
- **`EnvironmentView` throws in Blazor Hybrid**: it injects `IHostEnvironment`, which the WebView host doesn't register
  ("There is no registered service of type 'Microsoft.Extensions.Hosting.IHostEnvironment'"). WebAssembly registers an
  adapter (`WebAssemblyHostEnvironmentAdapter`); WebView has none. `EnvironmentViewTest` stays failing on WebView (3).
- **JS initializers can't set `configureRuntime` with blazor.webassembly.js**: it calls the initializers in
  `withConfigLoaded`, after it has applied `options.configureRuntime`; blazor.web.js awaits the initializers first. An
  inconsistency (docs suggest initializers can customize the options); untested combinations recorded above.

**Infrastructure changes:** `[RequiresWebApp]`; the scenarios' JS initializer handles `configure-runtime` and exposes
`getRuntimeBuildConfiguration`; resx generation in the scenarios (`GenerateSource="false"` for culture files, since the
repo generates a class for every resx by default).

**Validation:** the G17 classes in all 19 configurations: 109 passed, 3 failed (EnvironmentView on WebView), 116 skipped;
`LocalizationTest` 38/38.

## G18: Hosting shapes and HTTP (skipped)

All 47 methods (50 cases) skipped. They need apps other than the suite's hosts:
- **Other hosting shapes** (gap A1/A2 — the library starts the suite's three hosts; another app needs its own host
  project, an `E2EApp` reference, and a test base class for it): `ClientSideHostingTest` (4; `MapFallbackToClientSideBlazor`
  overloads), `HostedInAspNetTest` (2), `HostedInAlternativeBasePathTest` (1), `MultipleHostedAppTest` (3),
  `StandaloneAppTest` (6; the StandaloneApp sample), `StandaloneAppTelemetryTest` (3; OTLP collector and service
  discovery), `WebAssemblyOutOfProcessRendererTest` (6), `RemoteAuthenticationTest` (G16).
- **Classic Razor Pages/MVC hosts** (component tag helper, `_Host.cshtml`): `ComponentWithParametersTest` (1),
  `MultipleRootComponentsTest` (2), `ClientRenderingMultpleComponentsTest` (1), `WebAssemblyPrerenderedTest` (1), the
  classic `PrerenderingTest` (6, 9 cases; the Web App's prerendering is covered by `PrerenderingTest` in this suite).
- **Cross-origin HTTP from WebAssembly**: `HttpClientTest` (7), `BinaryHttpClientTest` (1), `SignalRClientTest` (3).
  Medium, no blocking decision; deferred for time. Plan: a second instance of the Web App as the API origin
  (`StartAppAsync` with other options, as G8's external navigation does) with API endpoints, a SignalR hub and a CORS
  policy; the SignalR client package in the scenarios; scenario components that take the API origin from the URL.

**Proposal for A1 (other apps):** let `ContextTest<TApp>` target any `E2EApp`-referenced project and give standalone
WebAssembly apps a generic host (the suite's `StandaloneHost` does it for one app), so a hosting-shape test is a small
app project plus a test class.

## G19: Build variants (skipped)

All 16 methods (19 cases) skipped. They need published or specially built apps (gap A4: the library runs apps from the
build output; a published variant per test class would need a publish step and an app-variant option):
`WebAssemblyICUShardingTest` (5, 8 cases; sharded ICU), `WebAssemblyLazyLoadTest` (5; lazy-loaded assemblies),
`WebAssemblyTrimmingTest` (2; trimmed publish), `PerformanceTest` (2; the benchmarks app), `HotReloadTest` (1; a host
endpoint that applies a metadata update), `BootResourceCachingTest` (1; a dedicated host that logs resource requests —
portable to WebAssembly configurations with the server log or Playwright's request events, once the cache behavior in
Development is checked).

## Final matrix

The whole suite in all 19 configurations (`run-e2e-group.ps1`, 4 configurations in parallel, 71 minutes): **9,729
passed, 39 failed, 9,612 skipped** (configuration conditions; each configuration runs the 1,020 test cases that apply to it).

The 39 failures:
- **37 are logged framework bugs**, deterministic:
  - `CanAddAndRemoveEventHandlersDynamically` (#69459): 17, every interactive configuration except WebView.
  - `CircuitTests.ComponentLifecycleMethodThrowsExceptionTerminatesTheCircuit("setparameters-sync-throw")` (G14): 8, every
    configuration with a circuit.
  - `ImageTest.InvalidMimeImage_SetsErrorState` (G11): 7, Server (4), Auto first visit without prerendering (2), WebView.
    It passed in the two prerendering Auto first-visit configurations, so the outcome depends on timing there (the G11
    section's "deterministic" holds for Server and WebView).
  - `EnvironmentViewTest` (G17): 3, WebView.
  - `NavigationException_InAsyncContext_DoesNotBecomeUnobservedTaskException (False)`: 1, static (known before this branch).
  - `StreamingSessionPersistenceTest.StreamingSSR_DeferredChildSubscription_DoesNotPersistSession_OnFirstRequest` (G15): 1, static.
- **2 are flaky under load**; both passed 3/3 when rerun alone in the same configuration (Auto, first visit, global,
  prerender, the busiest one):
  - `AutoRenderModeTest.AutoRenderMode_UsesBlazorWebAssembly_WhenAddingWebAssemblyComponentAfterServerWasPreviouslyUsed`
    (a pilot test): the WebAssembly component's interactivity marker stayed "False" past the 5 s assertion timeout.
    WebAssembly boot under load exceeds Playwright's default timeout; a readiness wait (`WaitForBlazorReadyAsync` has 30 s)
    or `locator.WaitForInteractiveAsync()` instead of a text assertion would be robust.
  - `EnhancedNavigationTest.ProgrammaticReloadPerformsFullPageLoad("server","reload-with-navigate-to")` (G8): the library
    classified a forced reload as `SameDocument`. Possibly a race in `RunAndWaitForBlazorNavigationAsync`'s
    classification when a URL event arrives before the unload; worth investigating in the library (a TODO, below).

No `net::ERR_NETWORK_CHANGED` failures in this run.

## Consolidated summary

### Counts (legacy methods; approximate where a group's legacy classes overlap with the pilot's)

| Group | Migrated | Skipped / deferred | Failing (framework bugs) |
|---|---|---|---|
| Before this branch | ~90 | – | RedirectionTest/`NavigationException_InAsyncContext… (False)` (known) |
| G1 Component rendering | 77 (3 mapped) | 0 | 1 (`CanAddAndRemoveEventHandlersDynamically`, #69459) |
| G2 Events | 56 (1 mapped) | 0 | 0 |
| G3 Binding | 71 | 0 | 0 |
| G4 Interactive forms | 60 | 0 | 0 |
| G5 Head, sections, error UI | 22 | 0 | 0 |
| G6 JS interop and JS roots | 26 | 1 | 0 |
| G7 Routing | 96 | 2 (+ per-page routing coverage deferred, user decision) | 0 |
| G8 SSR and enhanced navigation | ~61 | ~20 (not-found matrix 14) | 0 |
| G9 Render modes and state | ~82 | ~16 (StatePersistenceTest 6) | 0 |
| G10 SSR forms and validation | 40 | ~50 (44 mechanical, FormWithParentBindingContextTest) | 0 |
| G11 Media, files, storage | 29 | 6 | 1 (`ImageTest.InvalidMimeImage_SetsErrorState`, Server/WebView/Auto) |
| G12 QuickGrid | 43 | 0 | 0 |
| G13 Virtualization | 0 | 176 (user decision) | – |
| G14 Circuits | 34 (+11 covered before) | 62 (AutoPauseDeferralTests 53) | 1 row (`…("setparameters-sync-throw")`) |
| G15 Session, TempData, CacheView | 41 | 0 | 1 (`StreamingSSR_DeferredChildSubscription_…`) |
| G16 Authentication | 0 | 27 | – |
| G17 WebAssembly configuration, environment, localization | 16 (+2 covered before) | 23 | 3 on WebView (`EnvironmentViewTest`) |
| G18 Hosting shapes and HTTP | 0 | 47 | – |
| G19 Build variants | 0 | 16 | – |
| **Total** | **~755 in this branch, ~845 with the pilot's** | **~446** (G13's 176 by user decision) | **8 tests (37 cases in the final matrix), all logged framework bugs; 2 more tests flaky under load** |

Of the ~446 skipped methods, ~270 need no design decision (G13 176 deferred by the user, G10's 44 mechanical forms, G14's
53 auto-pause deferral tests, StatePersistenceTest 6, the scroll theories, `HttpClientTest`/`SignalRClientTest`, several
small follow-ups). The rest wait on the design topics below.

### Design topics, ranked by impact

1. **App variants and other apps (A1/A2/A4).** The largest block of skips: per-test app shapes (G8's not-found matrix,
   G9's not-found variants, G10's named-form root, G16's auth router), other hosting shapes (G18, 47), path bases (G8),
   and build variants (G19, 16; RCL references in G9). Proposal: `ContextTest<TApp>` for any `E2EApp`-referenced
   project, a generic standalone WebAssembly host, and an app-variant option keyed into app sharing; build variants as
   separate app projects rather than per-test publish.
2. **Per-test configuration of the app's non-DI surfaces.** Service overrides cover DI only, and only in the server
   process. Missing: server endpoint options (G14 transports, compression), browser options per test (G17
   `ServerBrowserConfigurationTest`), WebAssembly-side services (G17 custom logger, G7 router assemblies), function-valued
   Blazor.start options (G14, G17). Proposals: a host convention that applies `IConfigureOptions<ServerComponentsEndpointOptions>`;
   a WebAssembly-side override hook carried by browser options/environment variables; `options.BlazorStart.Customize("module.js")`.
3. **Test authentication (G16, 27 + parts of G8/G9).** A library sign-in (`[SignedInAs]`, test auth scheme) plus a suite
   convention for auth-state serialization and `AuthorizeRouteView` in the shared `ScenarioPage`.
4. **Service overrides compose badly** (G15): one override per app, last wins silently. Make it a list.
5. **Environment (A3).** The library always runs Development: it changes error texts (G10, G14), blocks Production/Staging
   tests (G17), and hides Production-only behavior. An environment option (part of the app identity) is needed.
6. **Per-page interactivity coverage of routing** (G7, user decision): pages that declare their own render mode instead
   of the `ScenarioPage` wrapper.
7. **Observability helpers that replaced timing in this pilot** — worth making first-class library APIs: circuit
   pause/resume that returns at the end of the pause (G14), "wait for the next server-log event", visibility emulation,
   enhanced-load observation (G8), reconnection state (G9), a "nothing left to activate" readiness signal (G8).

### Library TODOs (concrete, from the group sections)

- Service overrides as an ordered list (G15); throw or log when an override replaces another.
- `ServerLog.WaitForNextEventAsync` / `BrowserConsole.WaitForNextMessageAsync` (entries after the call) (G14).
- Investigate `RunAndWaitForBlazorNavigationAsync` classifying a forced reload as `SameDocument` under load (final matrix).
- Wait for interactivity with the readiness timeout rather than Playwright's 5 s assertion timeout
  (`locator.WaitForInteractiveAsync()` where a test waits for a WebAssembly component) (final matrix).
- `Page.PauseCircuitAsync()` / `ResumeCircuitAsync()` that observe the end of the pause (G14).
- `Page.SetVisibilityAsync(hidden)` (G14 auto-pause; also G14's deferred deferral tests).
- `options.BlazorStart.Customize(module)` for function-valued start options (G14, G17).
- A generic `[ServiceOverride(typeof(T), nameof(T.Method), FromParameter = ...)]` attribute (G15).
- Environment option (A3) (G10, G14, G17).
- WebAssembly-side service overrides (G17, G7).
- Test sign-in (G16).
- App variants / other apps (A1/A2/A4) (G8, G9, G10, G16, G18, G19).
- From earlier groups: `WaitForBlazorEventsHandledAsync`, `ChangeValueAsync` in the library (G4), observe-only
  `WaitForInteractiveRouterAsync` (G7), enhanced-load observation (G8), `NonBlazorPage` navigation kind (G8), a renderer
  info locator (G9), reconnection state exposure (G9), gated media streams (G11).
- Docs/README: restore after changing project references (G12, G14); Playwright strict mode vs repeated legacy IDs;
  DOM properties need `EvaluateAsync`; the Clock API for "a page timer doesn't fire" checks.

### Framework bugs and findings (for issues)

- `CanAddAndRemoveEventHandlersDynamically` (#69459, known).
- `NavigationException_InAsyncContext… (False)` (known before this branch).
- Media: a JS-set `data-state="error"` on `<img>` is removed by the component's later render (G11).
- Enhanced navigation doesn't remove script-added content after Blazor starts (G8, possible bug).
- Secondary `ObjectDisposedException` after a sync `SetParametersAsync` exception ends a circuit (G14).
- The paused UI offers "Resume" before the pause has finished; a click then reloads the page (G14).
- A streaming page that subscribes to the session after the response starts makes the request fail (G15).
- `[SupplyParameterFromSession]`/`[SupplyParameterFromTempData]` behave differently when interactive on Server vs
  WebAssembly (G15, minor).
- `EnvironmentView` throws in Blazor Hybrid (no `IHostEnvironment`) (G17).
- JS initializers can't set `configureRuntime` with blazor.webassembly.js (G17).
- QuickGrid: one URL-driven page change calls the items provider twice (G12, possible redundant refresh).
- A layout that is its own layout (via `_Imports.razor`) hangs the request with no diagnostics (G10, DX).

### Skipped-test inventory

By group, with the reason and what unblocks it (details in each group's section):
- **G6** (1): `BlazorWebJsInitializersTest.ServerInitializerActivatedAfterEnhancedNavigationFromStaticPage` — auto-pause
  page; portable now that the Web App references auto-pause and renders `ConfigureBrowser` for `?auto-pause-delay-ms` (G14).
- **G7** (2): routing to components outside the main assembly — a second RCL (variant a).
- **G8** (~20): 2 scroll theories (instrumentation port); `RenderBatchQueuedAfterRedirectionIsNotProcessed` (server-lock
  redesign); `ErrorHandlingTest.RendersExceptionFromComponent` (no fence; app variant); auto-pause resource test (now
  portable); auth (G16); the not-found matrix, 14 (app variants); `/🙂` path-base rows (A2).
- **G9** (~16): reconnection-handler absence (no fence); RCL-not-referenced (A4); CacheView interactive hit (now portable
  with G15's pages); GlobalInteractivity not-found variants (app variants); `StatePersistenceTest` 6 (effort);
  `SaveStateTest` 3 (MVC host, A1).
- **G10** (~50): 44 `FormWithParentBindingContextTest` methods (mechanical second pass); interactive antiforgery and
  validation on static pages (6, mixed render modes); localized validation and `AsyncValidationStaticSsrTest` (3,
  portable); `NamedFormNoParentBindingContextTest` (app variant).
- **G11** (6): 4 tests that patch `Blazor._internal.BinaryMedia` (gated streams instead); `ProtectedBrowserStorageInjectionTest`
  2 (WebAssembly-side component).
- **G13** (176): Virtualization, deferred by the user.
- **G14** (62): `AutoPauseDeferralTests` 53 (time-window absence checks; signal or Clock API); `ServerTransportsTest` 6 and
  `WebSocketCompressionTests` 3 (endpoint options, function start options).
- **G16** (27): authentication (test sign-in design).
- **G17** (23): custom WebAssembly logger (WebAssembly-side overrides); `WebAssemblyConfiguration*` 5 and
  `WebAssemblyEnvironmentTest` (A3); UI-culture variant (small); `LocalizationTest`/`LocalizationDisabledTest` 2
  (request localization); `ServerBrowserConfigurationTest` 13 (per-test browser options, transport interception).
- **G18** (47): other hosting shapes (A1/A2), classic hosts, cross-origin HTTP/SignalR (portable, medium).
- **G19** (16): build variants (A4).

