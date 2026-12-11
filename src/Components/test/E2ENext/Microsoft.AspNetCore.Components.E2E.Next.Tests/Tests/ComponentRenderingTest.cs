// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Migrated from ComponentRenderingTestBase and its subclasses ComponentRenderingTest (WebAssembly) and
// ServerComponentRenderingTest (Server). The test configurations cover both renderers and the others.
[TestClass]
[RequiresInteractivity]
public partial class ComponentRenderingTest : ScenarioTest
{
    // Matches any value, so that assertions about it check whether an attribute is present.
    private static readonly Regex AnyValue = new(".*");

    [TestMethod]
    public async Task CanRenderTextOnlyComponent()
    {
        await NavigateToScenarioAsync("rendering/text-only");

        await Expect(Page.GetByText("Hello from TextOnlyComponent")).ToBeVisibleAsync();
    }

    // This verifies that we've correctly configured the Razor language version via MSBuild.
    // See #974
    [TestMethod]
    public async Task CanRenderComponentWithDataDash()
    {
        await NavigateToScenarioAsync("rendering/data-dash");

        var element = Page.Locator("#cool_beans");
        await Expect(element).ToHaveAttributeAsync("data-tab", "17");
        await Expect(element).ToHaveTextAsync("17");
    }

    [TestMethod]
    public async Task CanRenderComponentWithAttributes()
    {
        await NavigateToScenarioAsync("rendering/red-text");

        var styledElement = Page.Locator("h1");
        await Expect(styledElement).ToHaveTextAsync("Hello, world!");
        await Expect(styledElement).ToHaveAttributeAsync("style", "color: red;");
        await Expect(styledElement).ToHaveAttributeAsync("customattribute", "somevalue");
    }

    [TestMethod]
    public async Task CanTriggerEvents()
    {
        await NavigateToScenarioAsync("rendering/counter");
        var countDisplay = Page.Locator("p", new() { HasTextString = "Current count:" });
        await Expect(countDisplay).ToHaveTextAsync("Current count: 0");

        await Page.Locator("button").ClickAsync();

        await Expect(countDisplay).ToHaveTextAsync("Current count: 1");
    }

    [TestMethod]
    public async Task CanTriggerAsyncEventHandlers()
    {
        await NavigateToScenarioAsync("rendering/async-event-handler");
        var state = Page.Locator("#state");
        await Expect(state).ToHaveTextAsync("Stopped");

        // Clicking 'tick' changes the state, and starts a task
        await Page.Locator("#tick").ClickAsync();
        await Expect(state).ToHaveTextAsync("Started");

        // Clicking 'tock' completes the task, which updates the state
        await Page.Locator("#tock").ClickAsync();
        await Expect(state).ToHaveTextAsync("Stopped");
    }

    [TestMethod]
    public async Task CanTriggerKeyPressEvents()
    {
        await NavigateToScenarioAsync("rendering/key-press-event");
        var input = Page.Locator("input");
        var items = Page.Locator("li");
        await Expect(items).ToHaveCountAsync(0);

        // Typing adds element
        await input.PressAsync("a");
        await Expect(items).ToHaveTextAsync(["a"]);

        // Typing again adds another element
        await input.PressAsync("b");
        await Expect(items).ToHaveTextAsync(["a", "b"]);

        // Textbox contains typed text
        await Expect(input).ToHaveValueAsync("ab");
    }

    [TestMethod]
    public async Task CanAddAndRemoveEventHandlersDynamically()
    {
        await NavigateToScenarioAsync("rendering/counter");
        var countDisplay = Page.Locator("p", new() { HasTextString = "Current count:" });
        var incrementButton = Page.Locator("button");
        var toggleClickHandlerCheckbox = Page.Locator("[type=checkbox]");
        var listeningMessage = Page.Locator("#listening-message");

        // Initial count is zero; clicking button increments count
        await Expect(countDisplay).ToHaveTextAsync("Current count: 0");
        await incrementButton.ClickAsync();
        await Expect(countDisplay).ToHaveTextAsync("Current count: 1");

        // We can remove an event handler
        await toggleClickHandlerCheckbox.ClickAsync();
        await Expect(listeningMessage).ToHaveCountAsync(0);
        await Page.RunAndWaitForBlazorEventsAsync(() => incrementButton.ClickAsync());
        await Expect(countDisplay).ToHaveTextAsync("Current count: 1");

        // We can add an event handler
        await toggleClickHandlerCheckbox.ClickAsync();
        await Expect(listeningMessage).ToBeVisibleAsync();
        await incrementButton.ClickAsync();
        await Expect(countDisplay).ToHaveTextAsync("Current count: 2");

        // The button keeps an event handler without a delegate, so the app still dispatches the click without a
        // handler. Dispatching it throws a NullReferenceException where component tracing is enabled (Server and
        // WebAssembly), which the browser logs as an uncaught error, until
        // https://github.com/dotnet/aspnetcore/issues/69459 is fixed. The browser logs it before it applies the later
        // renders.
        await BrowserConsole.AssertNoUnexpectedErrorsAsync();
    }

    [TestMethod]
    public async Task CanRenderChildComponents()
    {
        await NavigateToScenarioAsync("rendering/parent-child");

        await Expect(Page.Locator("fieldset > legend")).ToHaveTextAsync("Parent component");
        var styledElement = Page.Locator("fieldset > h1");
        await Expect(styledElement).ToHaveTextAsync("Hello, world!");
        await Expect(styledElement).ToHaveAttributeAsync("style", "color: red;");
        await Expect(styledElement).ToHaveAttributeAsync("customattribute", "somevalue");
    }

    // Verifies we can render HTML content as a single block
    [TestMethod]
    public async Task CanRenderChildContent_StaticHtmlBlock()
    {
        await NavigateToScenarioAsync("rendering/html-block-child-content");

        await Expect(Page.Locator("#foo")).ToHaveJSPropertyAsync("innerHTML", "<p>Some-Static-Text</p>");
    }

    // Verifies we can rewite more complex HTML content into blocks
    [TestMethod]
    public async Task CanRenderChildContent_MixedHtmlBlock()
    {
        await NavigateToScenarioAsync("rendering/html-mixed-child-content");

        await Expect(Page.Locator("#one")).ToHaveJSPropertyAsync("innerHTML", "<p>Some-Static-Text</p>");
        await Expect(Page.Locator("#two")).ToHaveJSPropertyAsync("innerHTML", "<span>More-Static-Text</span>");
        await Expect(Page.Locator("#three")).ToHaveJSPropertyAsync("innerHTML", "Some-Dynamic-Text");
        await Expect(Page.Locator("#four")).ToHaveJSPropertyAsync("innerHTML", "But this is static");
    }

    // Verifies we can rewrite HTML blocks with encoded HTML
    [TestMethod]
    public async Task CanRenderChildContent_EncodedHtmlInBlock()
    {
        await NavigateToScenarioAsync("rendering/html-encoded-child-content");

        await Expect(Page.Locator("#one")).ToHaveJSPropertyAsync("innerHTML", "<p>Some-Static-Text</p>");
        await Expect(Page.Locator("#two")).ToHaveJSPropertyAsync("innerHTML", "&lt;span&gt;More-Static-Text&lt;/span&gt;");
        await Expect(Page.Locator("#three")).ToHaveJSPropertyAsync("innerHTML", "Some-Dynamic-Text");
        await Expect(Page.Locator("#four")).ToHaveJSPropertyAsync("innerHTML", "But this is static");
    }

    [TestMethod]
    public async Task CanTriggerEventsOnChildComponents()
    {
        // Counter is displayed as child component. Initial count is zero.
        await NavigateToScenarioAsync("rendering/counter-component-wrapper");
        var counterDisplay = Page.Locator("p", new() { HasTextString = "Current count:" });
        await Expect(counterDisplay).ToHaveTextAsync("Current count: 0");

        // Clicking increments count in child component
        await Page.Locator("button").ClickAsync();
        await Expect(counterDisplay).ToHaveTextAsync("Current count: 1");
    }

    [TestMethod]
    public async Task ChildComponentsRerenderWhenPropertiesChanged()
    {
        // Count value is displayed in child component with initial value zero
        await NavigateToScenarioAsync("rendering/counter-component-using-child");
        var wholeCounterElement = Page.Locator("p");
        var messageElementInChild = wholeCounterElement.Locator(".message");
        await Expect(wholeCounterElement).ToHaveTextAsync("Current count: 0");
        await Expect(messageElementInChild).ToHaveTextAsync("0");

        // Clicking increments count in child element
        await Page.Locator("button").ClickAsync();
        await Expect(messageElementInChild).ToHaveTextAsync("1");
    }

    [TestMethod]
    public async Task CanAddAndRemoveChildComponentsDynamically()
    {
        // Initially there are zero child components
        await NavigateToScenarioAsync("rendering/add-remove-child-components");
        var addButton = Page.Locator(".addChild");
        var removeButton = Page.Locator(".removeChild");
        var childComponentWrappers = Page.Locator("p");
        var childMessages = childComponentWrappers.Locator(".message");
        await Expect(childComponentWrappers).ToHaveCountAsync(0);

        // Click to add/remove some child components
        await addButton.ClickAsync();
        await Expect(childMessages).ToHaveTextAsync(["Child 1"]);

        await addButton.ClickAsync();
        await Expect(childMessages).ToHaveTextAsync(["Child 1", "Child 2"]);

        await removeButton.ClickAsync();
        await Expect(childMessages).ToHaveTextAsync(["Child 1"]);

        await addButton.ClickAsync();
        await Expect(childMessages).ToHaveTextAsync(["Child 1", "Child 3"]);
        await Expect(childComponentWrappers).ToHaveCountAsync(2);
    }

    [TestMethod]
    public async Task ChildComponentsNotifiedWhenPropertiesChanged()
    {
        // Child component receives notification that lets it compute a property before first render
        await NavigateToScenarioAsync("rendering/properties-changed-handler-parent");
        var suppliedValueElement = Page.Locator(".supplied");
        var computedValueElement = Page.Locator(".computed");
        await Expect(suppliedValueElement).ToHaveTextAsync("You supplied: 100");
        await Expect(computedValueElement).ToHaveTextAsync("I computed: 200");

        // When property changes, child is renotified before rerender
        await Page.Locator("button").ClickAsync();
        await Expect(suppliedValueElement).ToHaveTextAsync("You supplied: 101");
        await Expect(computedValueElement).ToHaveTextAsync("I computed: 202");
    }

    [TestMethod]
    public async Task CanRenderFragmentsWhilePreservingSurroundingElements()
    {
        // Initially, the region isn't shown
        await NavigateToScenarioAsync("rendering/render-fragment-toggler");
        var appElement = Page.Locator("#render-fragment-toggler");
        var fragmentElements = appElement.Locator("p[name=fragment-element]");
        await Expect(fragmentElements).ToHaveCountAsync(0);

        // The JS-side DOM builder handles regions correctly, placing elements
        // after the region after the corresponding elements
        await Expect(appElement.Locator(":scope > *:last-child")).ToHaveTextAsync("The end");

        // An element handle, unlike a locator, keeps referring to the same element, so clicking it again shows that
        // the button itself was preserved.
        var originalButton = await appElement.Locator("button").ElementHandleAsync();

        // When we click the button, the region is shown
        await originalButton.ClickAsync();
        await Expect(fragmentElements).ToHaveCountAsync(1);

        // The button itself was preserved, so we can click it again and see the effect
        await originalButton.ClickAsync();
        await Expect(fragmentElements).ToHaveCountAsync(0);
        Assert.IsTrue(await originalButton.EvaluateAsync<bool>("button => button.isConnected"));
    }

    [TestMethod]
    public async Task CanUseViewImportsHierarchically()
    {
        // The component is able to compile and output these type names only because
        // of the _Imports.razor files at the same and ancestor levels
        await NavigateToScenarioAsync("rendering/component-using-imports");

        await Expect(Page.Locator("p")).ToHaveTextAsync([
            typeof(Complex).FullName!,
            typeof(System.Configuration.Assemblies.AssemblyHashAlgorithm).FullName!,
        ]);
    }

    // The scenario library stands in for the external package: the host apps get its components and static content
    // like from a NuGet package.
    [TestMethod]
    public async Task CanUseComponentAndStaticContentFromExternalNuGetPackage()
    {
        await NavigateToScenarioAsync("rendering/external-content-package");
        string? promptMessage = null;
        Page.Dialog += async (_, dialog) =>
        {
            promptMessage = dialog.Message;
            await dialog.AcceptAsync("Some value from test");
        };

        // NuGet packages can use JS interop features to provide
        // .NET code access to browser APIs
        await Page.Locator("button").First.ClickAsync();
        await Expect(Page.Locator("strong")).ToHaveTextAsync("Some value from test");
        Assert.AreEqual("Hello!", promptMessage);

        // NuGet packages can also embed entire components (themselves
        // authored as Razor files), including static content. The CSS value
        // here is in a .css file, so if it's correct we know that static content
        // file was loaded.
        var specialStyleDiv = Page.Locator(".special-style");
        await Expect(specialStyleDiv).ToHaveCSSAsync("padding", "50px");

        // This style is isolated to the component and comes from the bundle that the host app generates, which
        // imports the package's bundle
        await Expect(specialStyleDiv).ToHaveCSSAsync("font-size", "20px");

        // The external components are fully functional, not just static HTML
        var externalComponentButton = specialStyleDiv.Locator("button");
        await Expect(externalComponentButton).ToHaveTextAsync("Click me");
        await externalComponentButton.ClickAsync();
        await Expect(externalComponentButton).ToHaveTextAsync("It works");
    }

    [TestMethod]
    public async Task LogicalElementInsertionWorksHierarchically()
    {
        await NavigateToScenarioAsync("rendering/logical-element-insertion-cases");

        // The scenario page has no element of its own, so check the text of the element that the page renders into.
        // The scenario markers are empty and the error UI is hidden, so they don't add to its visible text.
        var appElement = Page.Locator("#e2e-renderer").Locator("xpath=..");
        await Expect(appElement).ToHaveTextAsync("First Second Third", new() { UseInnerText = true });
    }

    [TestMethod]
    public async Task CanUseJsInteropToReferenceElements()
    {
        await NavigateToScenarioAsync("rendering/element-ref");
        var inputElement = Page.Locator("#capturedElement");
        var buttonElement = Page.Locator("button");
        await Expect(inputElement).ToHaveValueAsync("");

        await buttonElement.ClickAsync();
        await Expect(inputElement).ToHaveValueAsync("Clicks: 1");
        await buttonElement.ClickAsync();
        await Expect(inputElement).ToHaveValueAsync("Clicks: 2");
    }

    [TestMethod]
    public async Task CanUseFocusExtensionToFocusElement()
    {
        await Page.SetViewportSizeAsync(100, 300);
        await NavigateToScenarioAsync("rendering/element-focus");
        var input = Page.Locator("#focus-input");

        // y scroll position before click
        var pageYOffsetBefore = await GetPageYOffsetAsync();

        // Make sure the input element isn't focused when the test begins; we don't want
        // the test to pass just because the input started as the focused element
        await Expect(input).Not.ToBeFocusedAsync();

        // Click the button whose callback focuses the input element
        await Page.Locator("#focus-button").ClickAsync();

        // Verify that the input element is focused
        await Expect(input).ToBeFocusedAsync();

        // Focusing scrolls synchronously, so the page has scrolled by the time the input has the focus
        Assert.IsGreaterThan(pageYOffsetBefore, await GetPageYOffsetAsync());
    }

    [TestMethod]
    public async Task CanUseFocusExtensionToFocusSvgElement()
    {
        await Page.SetViewportSizeAsync(100, 300);
        await NavigateToScenarioAsync("rendering/svg-focus");
        var circle = Page.Locator("#focus-circle");

        // Make sure the circle isn't focused when the test begins; we don't want
        // the test to pass just because the circle started as the focused element
        await Expect(circle).Not.ToBeFocusedAsync();

        // Click the button whose callback focuses the SVG element
        await Page.Locator("#focus-button").ClickAsync();

        // Verify that the circle is focused
        await Expect(circle).ToBeFocusedAsync();
    }

    [TestMethod]
    public async Task CanUseFocusExtensionToFocusElementPreventScroll()
    {
        await Page.SetViewportSizeAsync(600, 600);
        await NavigateToScenarioAsync("rendering/element-focus");
        var input = Page.Locator("#focus-input");

        // Make sure the input element isn't focused when the test begins; we don't want
        // the test to pass just because the input started as the focused element
        await Expect(input).Not.ToBeFocusedAsync();

        // Click the button whose callback focuses the input element
        var pageYOffsetBefore = await GetPageYOffsetAsync();
        await Page.Locator("#focus-button-prevented").ClickAsync();

        // Verify that the input element is focused
        await Expect(input).ToBeFocusedAsync();

        // Focusing would scroll synchronously, so the page would have scrolled by the time the input has the focus
        Assert.AreEqual(pageYOffsetBefore, await GetPageYOffsetAsync());
    }

    // Represents https://github.com/dotnet/aspnetcore/issues/30070, plus a more complicated
    // variant where the initial rendering doesn't start from a JS interop call and hence
    // isn't automatically part of the WebAssemblyCallQueue.
    [TestMethod]
    [DataRow("focus-button-onafterrender-invoke")]
    [DataRow("focus-button-onafterrender-await")]
    public async Task CanFocusDuringOnAfterRenderAsyncWithFocusInEvent(string triggerButton)
    {
        await NavigateToScenarioAsync("rendering/element-focus");
        var didReceiveFocusLabel = Page.Locator("#focus-event-received");
        await Expect(didReceiveFocusLabel).ToHaveTextAsync("False");

        await Page.Locator($"#{triggerButton}").ClickAsync();
        await Expect(didReceiveFocusLabel).ToHaveTextAsync("True");
        await Expect(Page.Locator("#focus-input-onafterrender")).ToBeFocusedAsync();

        // As well as actually focusing and triggering the onfocusin event, we should not be seeing any errors
        await BrowserConsole.AssertNoUnexpectedErrorsAsync();
    }

    [TestMethod]
    public async Task CanCaptureReferencesToDynamicallyAddedElements()
    {
        await NavigateToScenarioAsync("rendering/element-ref");
        var buttonElement = Page.Locator("button");
        var checkbox = Page.Locator("input[type=checkbox]");
        var inputElement = Page.Locator("#capturedElement");

        // We're going to remove the input. But first, put in some contents
        // so we can observe it's not the same instance later
        await inputElement.FillAsync("some text");

        // Remove the captured element
        await checkbox.ClickAsync();
        await Expect(inputElement).ToHaveCountAsync(0);

        // Re-add it; observe it starts empty again
        await checkbox.ClickAsync();
        await Expect(inputElement).ToHaveValueAsync("");

        // See that the capture variable was automatically updated to reference the new instance
        await buttonElement.ClickAsync();
        await Expect(inputElement).ToHaveValueAsync("Clicks: 1");
    }

    [TestMethod]
    public async Task CanCaptureReferencesToDynamicallyAddedComponents()
    {
        await NavigateToScenarioAsync("rendering/component-ref");
        var incrementButton = Page.Locator("#child-component button");
        var currentCountText = Page.Locator("#child-component p:first-of-type");
        var resetButton = Page.Locator("#reset-child");
        var toggleChildCheckbox = Page.Locator("#toggle-child");

        // Verify the reference was captured initially
        await incrementButton.ClickAsync();
        await Expect(currentCountText).ToHaveTextAsync("Current count: 1");
        await resetButton.ClickAsync();
        await Expect(currentCountText).ToHaveTextAsync("Current count: 0");
        await incrementButton.ClickAsync();
        await Expect(currentCountText).ToHaveTextAsync("Current count: 1");

        // Remove and re-add a new instance of the child, checking the text was reset
        await toggleChildCheckbox.ClickAsync();
        await Expect(incrementButton).ToHaveCountAsync(0);
        await toggleChildCheckbox.ClickAsync();
        await Expect(currentCountText).ToHaveTextAsync("Current count: 0");

        // Verify we have a new working reference
        await incrementButton.ClickAsync();
        await Expect(currentCountText).ToHaveTextAsync("Current count: 1");
        await resetButton.ClickAsync();
        await Expect(currentCountText).ToHaveTextAsync("Current count: 0");
    }

    [TestMethod]
    public async Task CanUseJsInteropForRefElementsDuringOnAfterRender()
    {
        await NavigateToScenarioAsync("rendering/after-render-interop");

        await Expect(Page.Locator("input")).ToHaveValueAsync("Value set after render");
    }

    [TestMethod]
    public async Task CanRenderMarkupBlocks()
    {
        await NavigateToScenarioAsync("rendering/markup-block");

        // Static markup
        await Expect(Page.Locator("p span#attribute-example")).ToHaveTextAsync("attributes");

        // Dynamic markup (from a custom RenderFragment)
        var dynamicMarkupBlock = Page.Locator("#dynamic-markup-block");
        await Expect(dynamicMarkupBlock).ToHaveTextAsync("[Here is an example. We support multiple-top-level nodes.]");
        await Expect(dynamicMarkupBlock.Locator("strong#dynamic-element em")).ToHaveTextAsync("example");

        // Dynamic markup (from a MarkupString)
        await Expect(Page.Locator(".markup-string-value")).ToHaveTextAsync("This is a markup string.");
        await Expect(Page.Locator(".markup-string-value em")).ToHaveTextAsync("markup string");

        // Updating markup blocks
        await Page.Locator("button").First.ClickAsync();
        await Expect(dynamicMarkupBlock).ToHaveTextAsync("[The output was changed completely.]");
        await Expect(dynamicMarkupBlock.Locator("span em")).ToHaveTextAsync("changed");
    }

    [TestMethod]
    public Task CanRenderManyTopLevelMarkupNodesWithoutRepeatedSiblingScans()
        => AssertLargeMarkupRenderingAsync(wrapped: false);

    [TestMethod]
    public Task CanRenderManyWrappedMarkupNodesWithoutRepeatedSiblingScans()
        => AssertLargeMarkupRenderingAsync(wrapped: true);

    [TestMethod]
    public async Task CanClearMarkupAfterScriptsRemoveAndMoveNodes()
    {
        await NavigateToScenarioAsync("rendering/markup-block");
        var state = Page.Locator("#large-markup-state");

        await Page.Locator("#large-markup-orphans").ClickAsync();
        await Expect(state).ToHaveTextAsync("mutated");

        await Expect(Page.Locator("#large-markup > p")).ToHaveTextAsync(["middle", "last"]);
        await Expect(Page.Locator("#large-markup > script")).ToHaveCountAsync(2);
        await Expect(Page.Locator("#markup-relocation-target > *")).ToHaveCountAsync(0);

        await Page.Locator("#large-markup-clear").ClickAsync();
        await Expect(state).ToHaveTextAsync("empty");
        await Expect(Page.Locator("#large-markup > *")).ToHaveCountAsync(0);
    }

    private async Task AssertLargeMarkupRenderingAsync(bool wrapped)
    {
        const int nodeCount = 1000;
        await NavigateToScenarioAsync("rendering/markup-block");

        // Count synchronous DOM reads rather than relying on a timing threshold. Each test has its own page, so the
        // instrumentation doesn't need to be removed.
        await Page.EvaluateAsync("""
            () => {
                const descriptor = Object.getOwnPropertyDescriptor(Node.prototype, 'parentNode');
                window.__markupParentNodeReads = 0;
                Object.defineProperty(Node.prototype, 'parentNode', {
                    ...descriptor,
                    get() {
                        if (this.nodeName === 'P' && this.hasAttribute('data-markup-item')) {
                            window.__markupParentNodeReads++;
                        }
                        return descriptor.get.call(this);
                    }
                });
            }
            """);

        await Page.Locator(wrapped ? "#large-markup-wrapped" : "#large-markup-flat").ClickAsync();

        // The state changes in the same render batch as the markup, so the markup has been rendered once it shows.
        await Expect(Page.Locator("#large-markup-state")).ToHaveTextAsync(wrapped ? "wrapped" : "flat");

        var parentNodeReads = await Page.EvaluateAsync<long>("() => window.__markupParentNodeReads");
        Assert.IsInRange(0L, 10L * nodeCount, parentNodeReads);

        var paragraphSelector = wrapped ? "#large-markup > div > p" : "#large-markup > p";
        await Expect(Page.Locator(paragraphSelector)).ToHaveCountAsync(nodeCount);
        await Expect(Page.Locator("#large-markup")).ToHaveJSPropertyAsync(
            "textContent",
            string.Concat(Enumerable.Range(0, nodeCount).Select(index => $"{index};")));
    }

    [TestMethod]
    public async Task CanRenderRazorTemplates()
    {
        await NavigateToScenarioAsync("rendering/razor-templates");

        // code block template (component parameter)
        await Expect(Page.Locator("div#codeblocktemplate ol li")).ToHaveTextAsync(["#1 - a", "#2 - b", "#3 - c"]);
    }

    [TestMethod]
    public async Task CanRenderMultipleChildContent()
    {
        await NavigateToScenarioAsync("rendering/multiple-child-content");
        var table = Page.Locator("table");

        await Expect(table.Locator("thead th")).ToHaveTextAsync(["Col1", "Col2", "Col3"]);

        var footerCells = table.Locator("tfoot td");
        await Expect(footerCells).ToHaveCountAsync(0);

        await Page.Locator("#toggle").ClickAsync();

        await Expect(footerCells).ToHaveTextAsync(["The", "", "End"]);
    }

    [TestMethod]
    public async Task CanAcceptSimultaneousRenderRequests()
    {
        var expectedOutput = string.Concat(Enumerable.Repeat("😊", 100));

        await NavigateToScenarioAsync("rendering/concurrent-render-parent");

        await Expect(Page.Locator("#concurrent-render-output")).ToHaveTextAsync(expectedOutput);
    }

    [TestMethod]
    public async Task CanDispatchRenderToSyncContext()
    {
        await NavigateToScenarioAsync("rendering/dispatching");

        await Page.Locator("#run-with-dispatch").ClickAsync();

        await Expect(Page.Locator("#result")).ToHaveTextAsync("Success (completed synchronously)");
    }

    [TestMethod]
    public async Task CanDoubleDispatchRenderToSyncContext()
    {
        await NavigateToScenarioAsync("rendering/dispatching");

        await Page.Locator("#run-with-double-dispatch").ClickAsync();

        await Expect(Page.Locator("#result")).ToHaveTextAsync("Success (completed synchronously)");
    }

    // From ComponentRenderingTest, which ran it on WebAssembly only. The order needs a dispatcher that is idle when the
    // work arrives, which only single-threaded WebAssembly guarantees: on Server, the dispatcher can still be busy, and
    // queues the work.
    [TestMethod]
    [RequiresWebAssembly]
    public async Task CanDispatchAsyncWorkToSyncContext()
    {
        await NavigateToScenarioAsync("rendering/dispatching");

        await Page.Locator("#run-async-with-dispatch").ClickAsync();

        // this test assumes RendererSynchronizationContext optimization, which makes it synchronous execution.
        // with multi-threading runtime and WebAssemblyDispatcher `InvokeAsync` will be executed asynchronously ordering it differently.
        // See https://github.com/dotnet/aspnetcore/pull/52724#issuecomment-1895566632
        await Expect(Page.Locator("#result")).ToHaveTextAsync("First Second Third Fourth Fifth");
    }

    // From ServerComponentRenderingTest, which ran it on Server only. Server and WebView renderers only accept renders
    // on their dispatcher's synchronization context. The single-threaded WebAssembly runtime has no other thread, so
    // the render succeeds there.
    [TestMethod]
    public async Task ThrowsIfRenderIsRequestedOutsideSyncContext()
    {
        await NavigateToScenarioAsync("rendering/dispatching");

        await Page.Locator("#run-without-dispatch").ClickAsync();

        var result = Page.Locator("#result");
        if (TestRoot.Configuration.PageRendererName == "WebAssembly")
        {
            await Expect(result).ToHaveTextAsync("Success");
        }
        else
        {
            await Expect(result).ToContainTextAsync(
                $"{typeof(InvalidOperationException).FullName}: The current thread is not associated with the Dispatcher. Use InvokeAsync() to switch execution to the Dispatcher when triggering rendering or component state.");
        }
    }

    [TestMethod]
    public async Task CanUseAddMultipleAttributes()
    {
        await NavigateToScenarioAsync("rendering/duplicate-attributes");

        var element = Page.Locator("#duplicate-on-element > div");
        await Expect(element).ToHaveAttributeAsync("bool", ""); // attribute is present
        await Expect(element).ToHaveAttributeAsync("string", "middle-value");
        await Expect(element).ToHaveAttributeAsync("unmatched", "unmatched-value");

        element = Page.Locator("#duplicate-on-element-override > div");
        await Expect(element).Not.ToHaveAttributeAsync("bool", AnyValue); // attribute is not present
        await Expect(element).ToHaveAttributeAsync("string", "other-text");
        await Expect(element).ToHaveAttributeAsync("unmatched", "unmatched-value");
    }

    [TestMethod]
    public async Task CanPatchRenderTreeToMatchLatestDOMState()
    {
        await NavigateToScenarioAsync("rendering/moving-checkboxes");
        var incompleteItems = Page.Locator(".incomplete-items li");
        var completeItems = Page.Locator(".complete-items li");
        await Expect(incompleteItems).ToHaveCountAsync(2);

        // Mark first item as done; observe the remaining incomplete item appears unchecked
        // because the diff algorithm explicitly unchecks it. The item moves in the same render batch.
        await Page.Locator(".incomplete-items .item-isdone").First.ClickAsync();
        await Expect(incompleteItems).ToHaveCountAsync(1);
        await Expect(incompleteItems.Locator(".item-isdone")).Not.ToBeCheckedAsync();

        // Mark first done item as not done; observe the remaining complete item appears checked
        // because the diff algorithm explicitly re-checks it
        await Page.Locator(".complete-items .item-isdone").First.ClickAsync();
        await Expect(completeItems).ToHaveCountAsync(2);
        await Expect(completeItems.First.Locator(".item-isdone")).ToBeCheckedAsync();
    }

    [TestMethod]
    public async Task CanHandleClearedChild()
    {
        await NavigateToScenarioAsync("rendering/content-editable");
        var input = Page.Locator("#editable-div");

        // Like Selenium's Clear, which the original test used, remove all the content, including the nodes that Blazor
        // rendered, from the focused element
        await input.FocusAsync();
        await input.EvaluateAsync("element => element.textContent = ''");

        // Moving the focus away raises the blur event, whose handler renders the component again
        var events = await Page.RunAndWaitForBlazorEventsAsync(() => Page.Locator("#clickable").ClickAsync());
        CollectionAssert.AreEqual(new[] { "blur" }, events.ToArray());

        await BrowserConsole.AssertNoUnexpectedErrorsAsync();
        await Expect(input).ToHaveTextAsync("");
    }

    private Task<double> GetPageYOffsetAsync() => Page.EvaluateAsync<double>("() => window.pageYOffset");
}
