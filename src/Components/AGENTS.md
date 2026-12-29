# Working on Issues in the Components Area

Entry point for ASP.NET Core Components workflow, design invariants, and task-specific guides.

Keep each Components guidance file well below 20 KB (aim for under 16 KB): agent file-read tools can require multiple reads for larger files.

## Goal

Build Components, choose the test layer that owns the behavior, and clean up sample changes without losing unrelated work.
Use the workflow to catch common Blazor regressions at the boundary where they occur.

## Working on issues

You MUST follow this workflow when investigating or reviewing behavioral issues, implementing behavioral fixes, or implementing new features in the Components area.
* Add the applicable workflow steps to your `todos` and follow them strictly.

The mandatory sample-validation and permanent-test workflow, including permanent automated regression coverage at the smallest faithful owning boundary, applies to production feature and bug-fix implementation. Design research, code review, comparative alternatives work, and explicitly throwaway prototypes must honor the requested scope. When feasible, use the Components sample projects and a browser to validate claims at a faithful boundary, but do not add unit or E2E tests solely to satisfy the implementation workflow. State honestly whether validation is source-level, DOM-level, or end-to-end.

- Follow the [validation workflow](VALIDATION.md) for investigations, implementation, sample selection, and authoring or running browser tests.
- Use the [build recipes](BUILD.md) for local setup and targeted builds, or the [relocation checklist](BUILD.md#structural-relocations) for pure source, project, or package moves.
- Check [Blazor Components guidance](../../docs/BlazorComponentsGuidance.md) for rendering, lifecycle, render-mode, JS interop, and hosting regressions to validate.
- For Server or Endpoints behavior, follow the [path-scoped instructions](../../.github/instructions/components.server.instructions.md).

## Design invariants

Apply these rules to framework code in this area. Before flagging code, check the current
analyzer, host-assembly boundary, and nearby pattern. Examples are anchors, not exhaustive
inventories.

### Render modes

- Framework components must be render-mode agnostic so they work when consumed from a Razor
  Class Library. The app chooses the render mode; framework components do not force one with
  `@rendermode`.
- Host-specific APIs and components may live in concrete host assemblies, but that set is
  deliberately small - adding to it needs a strong reason. Anything intended for broad app or
  library consumption needs a render-mode-agnostic abstraction.

### `HttpContext` and host services

- Do not use `IHttpContextAccessor` in framework components or services. Components receive
  `HttpContext` as a cascading parameter:

  ```csharp
  [CascadingParameter] public HttpContext? HttpContext { get; set; }
  ```

- Services accept `HttpContext` as a method parameter, never as a constructor dependency.
- Features consumed by class libraries use a render-mode-agnostic abstraction with an
  implementation and service registration for each supported host. Antiforgery is the
  reference pattern.

### Rendering and event dispatch

- Analyzer `BL0012` is authoritative for redundant `StateHasChanged()` calls in
  `OnInitialized[Async]`, `OnParametersSet[Async]`, and event-callback handlers. Calls from
  after-render logic, helper methods, or external callbacks may be required; check the
  analyzer's current scope before flagging them.
- Do not use `InvokeAsync` to re-enter a synchronization context that framework code is already
  on. Use it to marshal external callbacks onto the renderer's context.
  This rule covers `ComponentBase.InvokeAsync` only: `Dispatcher.InvokeAsync` in hosting
  infrastructure is the intended dispatch point, and `EventCallback.InvokeAsync` is an
  unrelated callback-invocation API.
- Do not implement `IHandleEvent` in new components. `ComponentBase` already provides automatic
  rendering after event handlers.

### Trimming and dependencies

- Handle reflection with trim/AOT annotations such as `[DynamicallyAccessedMembers]`,
  `[RequiresUnreferencedCode]`, and `[RequiresDynamicCode]`. Do not impose a blanket reflection
  ban or source-generated-serialization-only rule; JS interop itself uses annotated reflection.
- Do not add package dependencies to shipping Components projects by default. Any addition
  needs explicit justification against the nearby project pattern.

### Coordinating async work in tests

Prefer `TaskCompletionSource` to coordinate async work. Do not use `Task.Delay` or
`Thread.Sleep` to wait for state changes. Legitimate exceptions include real-browser polling,
duration assertions, analyzer fixture source text that is the input being analyzed, and
deliberate slow-work simulation.

## Implementation and validation

### Permanent regression test boundary

Before selecting a permanent test surface, record these five fields:

- **Behavior owner**: the subsystem that owns the behavior.
- **Production producer**: the real mechanism that creates the disputed preconditions.
- **Final observable**: the material result the regression test must assert.
- **Selected permanent surface**: the test suite that exercises that producer and observable.
- **Lower-boundary false-pass risk**: how a lower-level test could pass while the shipped behavior still fails.

Browser-owned user-visible behavior requires permanent coverage in the repository's real-browser suite that owns the production path. For Components-owned behavior, use C# Selenium under `src/Components/test/E2ETest`. When generated template content owns the behavior, use the existing Playwright tests under `src/ProjectTemplates/test/Templates.Blazor.Tests` instead of duplicating the scenario in Components E2E. This boundary includes claims that depend on real DOM measurement, layout and geometry, scrolling, browser observers (`ResizeObserver`, `IntersectionObserver`, and `MutationObserver`), browser scheduling or event ordering, browser-dependent JS interop, navigation, focus and selection, and browser-observed rendering or rehydration (such as DOM output or the prerender-to-interactive handoff in a real page). Extend existing test assets and classes when practical.

Do not add or retain Jest or `.test.ts` coverage in the production change as proof of the same browser scenario, whether described as primary, supplemental, faster, or more precise. When synthetic geometry, mocked observers or events, or direct state mutation or callback invocation stand in for that browser scenario's real producer, they are temporary diagnostic probes outside the production change and must be removed after the selected real-browser test supersedes them.

Permanent JavaScript or TypeScript unit tests remain appropriate when the JavaScript module's deterministic contract is the final observable and the harness faithfully supplies that contract's inputs. Examples include pure helpers, structural DOM or DOM-synchronization algorithms that operate on ordinary nodes, templates, or fragments and assert identity or document structure, manager callback or timer-state contracts, and validation-engine contracts. Such tests do not establish that real browser scheduling, layout, observers, or user-visible producer paths are reachable; a claim about those behaviors still requires Selenium. Managed or service behavior that is fully owned and observable below the browser, including RenderTree diffs and component or service state, remains at its faithful lower boundary (for example, a .NET unit test using `TestRenderer`).

If WebDriver cannot perform or observe one operation, keep the permanent C# Selenium scenario, name the exact WebDriver limitation, and use only the smallest existing JavaScript helper or `IJavaScriptExecutor` snippet for that step. Keep scenario orchestration and the final user-visible assertion in C#.

For regression fixes, require strict red/green evidence on the permanent test surface selected above: the identical assertion must fail for the expected reason without the fix and pass with it. Keep test scope proportional to the fix:

- Default to one focused regression test (or an additional assertion in an existing test, or a `[Theory]` only when every row exercises the regression and fails without the fix) rather than adding multiple standalone test methods for a localized bug fix.
- Add a nearest-opposite control assertion only when the fix narrows or flips a branch whose opposite path is not already covered by existing tests; when needed, put it as an assertion inside the same test (or a separate single case), not as a row in the regression `[Theory]` or a multi-test control matrix.
- When a real-browser E2E test is required by the boundary above, Jest alone is not sufficient regression proof; conversely, when a focused .NET unit test or `Web.JS` `.test.ts` test faithfully covers the owning contract, do not also add or request a Selenium E2E test.
- Do not add test-only optional parameters, fields, properties, or hooks to production types when the behavior can be exercised through existing entry points.

In Components Selenium tests, synchronize assertions with observable conditions through existing waits such as `Browser.True` and `Browser.Equal`, which poll with `WebDriverWait`, or with explicit test-controlled gates such as `TaskCompletionSource` when managed timing must be controlled. Do not use an arbitrary `Thread.Sleep` as the synchronization mechanism for the regression assertion. Existing bounded polling helpers may sleep between checks when they repeatedly observe the condition and enforce a timeout.

### Native AOT generic coverage

For Native AOT changes involving reflection or runtime construction or invocation of generic types, implement an AOT-compatible fallback that does not depend on dynamic code or a runtime-created generic instantiation. Exercise that fallback with an application-defined value type so the test requires its own closed generic instantiation; reference-type generic sharing can allow tests that use only types such as `string` or `object` to pass while the value-type case still fails. Register the value type in the test application's source-generated JSON context when it crosses a JSON boundary, and assert the final consumer-visible result.

### Cross-runtime design checkpoint

Before editing behavior that crosses Components renderers, runtimes, or DI scopes:

- Define the relevant behavior matrix: Server/WebAssembly/Auto, global/per-page interactivity, initial activation/enhanced navigation, prerendered/non-prerendered, and interactive `Router` present/absent. Mark intentionally excluded cells before implementation.
- Map the producing owner, consuming owner, DI lifetime and scope, assembly boundary, initial restore ordering, value-update ordering, render-mode destinations, and stale-state clearing.
- Request architecture review before product edits and final correctness review after targeted tests are green. Add another architecture review only when the implementation introduces a new boundary.

### JavaScript and .NET compatibility boundary

The JavaScript code in `src/Components/Web.JS` and the .NET code for Blazor Server and Blazor WebAssembly ship together and evolve in sync. Treat the protocol between them, including the circuit and interop message formats, the boot config, the JS initializers and the internal `Blazor._internal` surface, as an internal communication boundary rather than a public contract.

- A change may update the JavaScript and the .NET code together in the same commit. Do not add compatibility shims, version negotiation, or fallback code paths so that new JavaScript keeps working with .NET from a previous major version, or the other way around.
- Backwards compatibility across major versions (10.0 to 11.0, 11.0 to 12.0, and so on) is not required for this boundary. Assume the JavaScript and the .NET runtime always come from the same build.
- This exemption covers only the internal JS-to-.NET boundary. Public .NET APIs, documented JavaScript entry points such as `Blazor.start`, and the documented JS interop APIs that applications call keep their normal compatibility requirements and API review process.
- Within a servicing branch for a released major version, keep the boundary compatible unless the change is explicitly approved, because servicing updates are more constrained than a major version bump.

### Code clarity and durable knowledge

- Before adding a comment, make local behavior discoverable through precise names,
  named methods or variables, and smaller single-purpose responsibilities. A named
  method can improve clarity even when it does not reduce duplication.
- Rely on existing abstractions and extend them with the semantic operation or
  context needed by the caller rather than downcasting to a concrete implementation.
  Keep implementation-specific lifecycle and state handling behind the abstraction.
- Add a concise implementation comment only when a durable nonlocal reason cannot
  be expressed by structure alone, such as ordering across JavaScript and .NET
  callbacks, lifecycle ownership transfer, compatibility constraints, or a
  required negative guarantee. Do not narrate the call graph or restate the code.
- Do not use public XML documentation to explain internal implementation details,
  including control flow or lifecycle state. Limit it to consumer-observable behavior.

### JavaScript DOM lifecycle

- When behavior targets DOM that can be replaced during the prerender-to-interactive
  transition or enhanced navigation, bind it to the narrowest lifecycle owner that can
  survive the replacement or re-register afterward, and clean up when that owner is
  removed. This can be a component lifecycle, a custom element's
  `connectedCallback`/`disconnectedCallback`, or a stable scoped ancestor. Do not move
  element-specific listeners to `document` or `window` merely to survive replacement;
  reserve global listeners for behavior genuinely owned by the document or window.
