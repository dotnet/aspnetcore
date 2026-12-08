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
