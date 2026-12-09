// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Migrated from EventTest and its subclass ServerEventTest. The test configurations cover both renderers and the others.
[UITest]
[RequiresInteractivity]
public partial class EventTest : ScenarioTest
{
    [TestMethod]
    public async Task FocusEvents_CanTrigger()
    {
        await NavigateToScenarioAsync("events/focus-event");
        var output = Page.Locator("#output");
        await Expect(output).ToHaveTextAsync("");

        // Focus the target, verify onfocusin is fired
        await Page.Locator("#input").ClickAsync();
        await Expect(output).ToHaveTextAsync("focus,focusin,");

        // Focus something else, verify onfocusout is also fired
        await Page.Locator("#other").ClickAsync();
        await Expect(output).ToHaveTextAsync("focus,focusin,blur,focusout,");
    }

    [TestMethod]
    public async Task FocusEvents_CanReceiveBlurCausedByElementRemoval()
    {
        // Represents https://github.com/dotnet/aspnetcore/issues/26838
        await NavigateToScenarioAsync("events/focus-event");

        await Page.Locator("#button-that-disappears").ClickAsync();
        await Expect(Page.Locator("#button-received-focus-out")).ToHaveTextAsync("True");
    }

    [TestMethod]
    public async Task MouseOverAndMouseOut_CanTrigger()
    {
        await NavigateToScenarioAsync("events/mouse-event");
        var output = Page.Locator("#output");
        await Expect(output).ToHaveTextAsync("");

        // Mouse over the input and then back off
        await Page.Locator("#mouseover_input").HoverAsync();
        await Page.Locator("#mouseover_label").HoverAsync();
        await Expect(output).ToHaveTextAsync("mouseover,mouseout,");
    }

    // The Selenium test dispatched synthetic events from a script. Playwright's mouse input fires them reliably.
    [TestMethod]
    public async Task MouseEnterAndMouseLeave_CanTrigger()
    {
        await NavigateToScenarioAsync("events/mouse-event");
        var output = Page.Locator("#output");
        await Expect(output).ToHaveTextAsync("");

        // Mouse enter the input and then mouse leave
        await Page.Locator("#mouseenter_input").HoverAsync();
        await Page.Locator("#other").HoverAsync();
        await Expect(output).ToHaveTextAsync("mouseenter,mouseleave,");
    }

    // The Selenium test dispatched synthetic events from a script. Playwright's mouse input fires them reliably.
    [TestMethod]
    public async Task PointerEnterAndPointerLeave_CanTrigger()
    {
        await NavigateToScenarioAsync("events/mouse-event");
        var output = Page.Locator("#output");
        await Expect(output).ToHaveTextAsync("");

        // Pointer enter the input and then pointer leave
        await Page.Locator("#pointerenter_input").HoverAsync();
        await Page.Locator("#other").HoverAsync();
        await Expect(output).ToHaveTextAsync("pointerenter,pointerleave,");
    }

    [TestMethod]
    public async Task MouseMove_CanTrigger()
    {
        await NavigateToScenarioAsync("events/mouse-event");
        var output = Page.Locator("#output");
        await Expect(output).ToHaveTextAsync("");

        // Move a little bit
        var input = Page.Locator("#mousemove_input");
        await input.HoverAsync(new() { Position = new() { X = 1, Y = 1 } });
        await input.HoverAsync(new() { Position = new() { X = 10, Y = 10 } });
        await Expect(output).ToContainTextAsync("mousemove,");
    }

    [TestMethod]
    public async Task MouseDownAndMouseUp_CanTrigger()
    {
        await NavigateToScenarioAsync("events/mouse-event");
        var output = Page.Locator("#output");
        await Expect(output).ToHaveTextAsync("");

        await Page.Locator("#mousedown_input").HoverAsync();
        await Page.Mouse.DownAsync();
        await Expect(output).ToHaveTextAsync("mousedown,");

        await Page.Mouse.UpAsync();
        await Expect(output).ToHaveTextAsync("mousedown,mouseup,");
    }

    [TestMethod]
    public async Task Toggle_CanTrigger()
    {
        await NavigateToScenarioAsync("events/toggle-event");
        var output = Page.Locator("#output");
        await Expect(output).ToHaveTextAsync("");

        await Page.Locator("#details-toggle").ClickAsync();
        await Expect(output).ToHaveTextAsync("ontoggle,");
    }

    [TestMethod]
    public async Task Close_CanTrigger()
    {
        await NavigateToScenarioAsync("events/dialog-events");
        await Page.Locator("#show-dialog").ClickAsync();

        // The button shows the dialog synchronously.
        var output = Page.Locator("#output");
        await Expect(output).ToHaveTextAsync("");

        await Page.Locator("#dialog-close").ClickAsync();
        await Expect(output).ToHaveTextAsync("onclose,");
    }

    [TestMethod]
    public async Task Cancel_CanTrigger()
    {
        await NavigateToScenarioAsync("events/dialog-events");
        await Page.Locator("#show-dialog").ClickAsync();
        var output = Page.Locator("#output");
        await Expect(output).ToHaveTextAsync("");

        // Press escape to cancel. This fires both close and cancel, but MDN doesn't document in which order
        await Page.Locator("#my-dialog").PressAsync("Escape");
        await Expect(output).ToContainTextAsync("onclose,");
        await Expect(output).ToContainTextAsync("oncancel,");
    }

    [TestMethod]
    public async Task PointerDown_CanTrigger()
    {
        await NavigateToScenarioAsync("events/mouse-event");
        var output = Page.Locator("#output");
        await Expect(output).ToHaveTextAsync("");

        await Page.Locator("#pointerdown_input").HoverAsync();
        await Page.Mouse.DownAsync();
        await Expect(output).ToHaveTextAsync("pointerdown,");
    }

    // The Selenium test only checked that the drag started, because drop didn't fire reliably with Selenium. Playwright
    // completes the drag and drop.
    [TestMethod]
    public async Task DragDrop_CanTrigger()
    {
        await NavigateToScenarioAsync("events/mouse-event");
        var output = Page.Locator("#output");
        await Expect(output).ToHaveTextAsync("");

        await Page.Locator("#drag_input").DragToAsync(Page.Locator("#drop"));
        await Expect(output).ToHaveTextAsync("dragstart,drop,");
    }

    [TestMethod]
    public async Task TouchEvent_CanTrigger()
    {
        // Touch input needs a browser context with touch support.
        var context = await NewAppContextAsync(new() { HasTouch = true });
        var page = await context.NewPageAsync();
        await page.GotoAndWaitForBlazorReadyAsync("events/touch-event");
        var output = page.Locator("#output");
        await Expect(output).ToHaveTextAsync("");

        await page.Locator("#touch_input").TapAsync();
        await Expect(output).ToHaveTextAsync("touchstart,touchend,");
    }

    [TestMethod]
    public async Task PreventDefault_AppliesToFormOnSubmitHandlers()
    {
        await NavigateToScenarioAsync("events/event-prevent-default");

        // Records whether the submit event was canceled once it has reached the window, after Blazor's listener on the
        // document. The browser submits the form after the event unless it was canceled, so this shows that the page
        // won't navigate without waiting for a navigation that doesn't happen.
        var submit = await Page.EvaluateHandleAsync("""
            () => ({
                defaultPrevented: new Promise(resolve =>
                    window.addEventListener('submit', event => resolve(event.defaultPrevented), { once: true })),
            })
            """);
        await Page.Locator("#form-1-button").ClickAsync();

        Assert.IsTrue(await submit.EvaluateAsync<bool>("submit => submit.defaultPrevented"), "Blazor didn't cancel the submit event.");
        await Expect(Page.Locator("#event-handled")).ToHaveTextAsync("Event was handled");
    }

    [TestMethod]
    public async Task PreventDefault_DoNotApplyByDefault()
    {
        await NavigateToScenarioAsync("events/event-prevent-default");
        await Page.Locator("#form-2-button").ClickAsync();

        // The URL should change because the submit event is not prevented
        await Expect(Page).ToHaveURLAsync(new Regex("^about:blank"));
    }

    [TestMethod]
    public async Task InputEvent_RespondsOnKeystrokes()
    {
        await NavigateToScenarioAsync("events/input-event");
        var input = Page.Locator("input");
        var output = Page.Locator("#test-result");
        await Expect(output).ToHaveTextAsync("");

        await input.PressSequentiallyAsync("abcdefghijklmnopqrstuvwxyz");
        await Expect(output).ToHaveTextAsync("abcdefghijklmnopqrstuvwxyz");

        await input.PressAsync("Backspace");
        await Expect(output).ToHaveTextAsync("abcdefghijklmnopqrstuvwxy");
    }

    [TestMethod]
    public async Task InputEvent_RespondsOnKeystrokes_EvenIfUpdatesAreLaggy()
    {
        // This test doesn't mean much on WebAssembly - it just shows that even if the CPU is locked
        // up for a bit it doesn't cause typing to lose keystrokes. But when running server-side, this
        // shows that network latency doesn't cause keystrokes to be lost even if:
        // [1] By the time a keystroke event arrives, the event handler ID has since changed
        // [2] We have the situation described under "the problem" at https://github.com/dotnet/aspnetcore/issues/8204#issuecomment-493986702
        await NavigateToScenarioAsync("events/laggy-typing");
        var input = Page.Locator("input");
        var output = Page.Locator("#test-result");
        await Expect(output).ToHaveTextAsync("");

        await input.PressSequentiallyAsync("abcdefg");
        await Expect(output).ToHaveTextAsync("abcdefg");

        await input.PressSequentiallyAsync("hijklmn");
        await Expect(output).ToHaveTextAsync("abcdefghijklmn");
    }

    [TestMethod]
    public async Task NonInteractiveElementWithDisabledAttributeDoesRespondToMouseEvents()
    {
        await NavigateToScenarioAsync("events/event-disabling");
        var eventLog = Page.Locator("#event-log");
        await Expect(eventLog).ToHaveValueAsync("");

        await Page.Locator("#disabled-div").ClickAsync();
        await Expect(eventLog).ToHaveValueAsync("Got event on div");
    }

    [TestMethod]
    [DataRow("#disabled-button")]
    [DataRow("#disabled-button span")]
    [DataRow("#disabled-textarea")]
    public async Task InteractiveElementWithDisabledAttributeDoesNotRespondToMouseEvents(string elementSelector)
    {
        await NavigateToScenarioAsync("events/event-disabling");
        var eventLog = Page.Locator("#event-log");
        await Expect(eventLog).ToHaveValueAsync("");

        // Playwright clicks a disabled element only when forced. The forced click sends the same mouse input.
        await Page.Locator(elementSelector).ClickAsync(new() { Force = true });

        // It's no use observing that the log is still empty, since maybe the UI just hasn't updated yet
        // To be sure that the preceding action has no effect, we need to trigger a different action that does have an effect
        await Page.Locator("#enabled-button").ClickAsync();
        await Expect(eventLog).ToHaveValueAsync("Got event on enabled button");
    }

    // The Selenium suite quarantined the Server variant (https://github.com/dotnet/aspnetcore/issues/31195): it typed the
    // next character before the app had handled the previous one. This test waits for each change event first.
    [TestMethod]
    public async Task EventDuringBatchRendering_CanTriggerDOMEvents()
    {
        await NavigateToScenarioAsync("events/event-during-batch-rendering");
        var eventLog = Page.Locator("#event-log");

        // Each keystroke reverses the list, which moves the input of the first item and makes it lose focus while Blazor
        // renders the batch, so the browser fires its change event. The handle keeps that input wherever it moves.
        var input = await Page.Locator("#reversible-list input").First.ElementHandleAsync();
        var expectedLog = new List<string>();
        var value = "";
        foreach (var c in "abc")
        {
            // Pressing a key focuses the input, which puts the caret at its start. End moves it after the typed text.
            await input.PressAsync("End");
            await input.PressAsync(c.ToString());
            value += c;
            expectedLog.Add($"Change event on item First with value {value}");
            await Expect(eventLog).ToHaveTextAsync(string.Join("\n", expectedLog));
        }

        Assert.AreEqual("abc", await input.InputValueAsync());
    }

    [TestMethod]
    public async Task EventDuringBatchRendering_CannotTriggerJSInterop()
    {
        await NavigateToScenarioAsync("events/event-during-batch-rendering");
        var errorLog = Page.Locator("#web-component-error-log");

        await Page.Locator("#add-web-component").ClickAsync();

        // WebAssembly blocks calls to .NET while Blazor reads a render batch from the .NET heap. Server and WebView receive
        // their batches as messages, so the call reaches .NET, which doesn't find the method. The Selenium suite's server
        // didn't enable detailed errors, so it expected "There was an exception invoking
        // 'SomeMethodThatDoesntNeedToExistForThisTest' on assembly 'SomeAssembly'" instead of the exception.
        var expectedMessage = TestRoot.Configuration.PageRendererName == "WebAssembly"
            ? "Assertion failed - heap is currently locked"
            : "There is no loaded assembly with the name 'SomeAssembly'";
        await Expect(errorLog).ToContainTextAsync(expectedMessage);
    }

    [TestMethod]
    public async Task RenderAttributesBeforeConnectedCallBack()
    {
        // The scenarios' JavaScript initializer defines the custom element before Blazor starts, so its
        // connectedCallback runs when Blazor adds the element that it created to the document.
        await NavigateToScenarioAsync("events/render-attributes-before-connected-callback");

        await Expect(Page.Locator("custom-web-component-data-from-attribute")).ToContainTextAsync("success");
    }

    [TestMethod]
    public async Task PolymorphicEventHandlersReceiveCorrectArgsSubclass()
    {
        // This is to show that the type of event argument received corresponds to the declared event
        // name, and not to the argument type on the event handler delegate. Note that this is only
        // supported (for back-compat) for the built-in standard web event types. For custom events,
        // the eventargs deserialization type is determined purely by the delegate's parameters list.
        await NavigateToScenarioAsync("events/mouse-event");
        var elem = Page.Locator("#polymorphic_event_elem");

        // Output is initially empty
        var output = Page.Locator("#output");
        await Expect(output).ToHaveTextAsync("");

        // We can trigger a pointer event and receive a PointerEventArgs
        await elem.ClickAsync();
        await Expect(output).ToHaveTextAsync("Microsoft.AspNetCore.Components.Web.PointerEventArgs:mouse");

        // We can trigger a drag event and receive a DragEventArgs *on the same handler delegate*
        await Page.Locator("#clear_event_log").ClickAsync();
        await Expect(output).ToHaveTextAsync("");
        await elem.DragToAsync(Page.Locator("#other"));
        await Expect(output).ToHaveTextAsync("Microsoft.AspNetCore.Components.Web.DragEventArgs:1");
    }

    [TestMethod]
    public async Task ClipboardEvents_CanTrigger()
    {
        await NavigateToScenarioAsync("events/clipboard-progress-error-event");
        var output = Page.Locator("#output");
        await Expect(output).ToHaveTextAsync("");

        await Page.EvaluateAsync("""
            () => {
                const el = document.getElementById('clipboard-target');
                el.dispatchEvent(new ClipboardEvent('copy', { bubbles: true }));
                el.dispatchEvent(new ClipboardEvent('cut', { bubbles: true }));
                el.dispatchEvent(new ClipboardEvent('paste', { bubbles: true }));
            }
            """);

        await Expect(output).ToHaveTextAsync("copy,cut,paste,");
    }

    [TestMethod]
    public async Task ProgressEvents_CanTrigger()
    {
        await NavigateToScenarioAsync("events/clipboard-progress-error-event");
        var output = Page.Locator("#output");
        await Expect(output).ToHaveTextAsync("");

        await Page.EvaluateAsync("""
            () => {
                const el = document.getElementById('progress-target');
                el.dispatchEvent(new ProgressEvent('progress', { bubbles: true }));
                el.dispatchEvent(new ProgressEvent('loadstart', { bubbles: true }));
                el.dispatchEvent(new ProgressEvent('loadend', { bubbles: true }));
            }
            """);

        await Expect(output).ToHaveTextAsync("progress,loadstart,loadend,");
    }

    [TestMethod]
    public async Task ErrorEvent_CanTrigger()
    {
        await NavigateToScenarioAsync("events/clipboard-progress-error-event");
        var output = Page.Locator("#output");
        await Expect(output).ToHaveTextAsync("");

        await Page.EvaluateAsync("""
            () => {
                const el = document.getElementById('error-target');
                el.dispatchEvent(new ErrorEvent('error', { bubbles: true, message: 'test error' }));
            }
            """);

        await Expect(output).ToHaveTextAsync("error,");
    }
}
