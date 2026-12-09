// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Each test loads the page, so it starts with no custom event registrations. Each action waits until Blazor has handled
// the events that it dispatched, so a registration or a flag is in place for the next action, and the log then shows
// everything that the action caused.
[UITest]
[RequiresInteractivity]
public partial class EventCustomArgsTest : ScenarioTest
{
    [TestMethod]
    public async Task UnregisteredCustomEventWorks()
    {
        // This reflects functionality in 5.0 and earlier, in which you could have custom events
        // registered with the Razor compiler but no way to register them with the runtime, so
        // you could only receive empty eventargs.
        await NavigateToScenarioAsync("events/event-custom-args");
        await ClickAsync("#trigger-testevent-directly");
        await ExpectLogAsync("Received testevent with args '{ MyProp=null }'");
    }

    [TestMethod]
    public async Task CanRegisterCustomEventAfterRender_WithNoCreateEventArgs()
    {
        await NavigateToScenarioAsync("events/event-custom-args");
        await ClickAsync("#register-testevent-with-no-createventargs");
        await ClickAsync("#trigger-testevent-directly");
        await ExpectLogAsync("Received testevent with args '{ MyProp=null }'");
    }

    [TestMethod]
    public async Task CanRegisterCustomEventAfterRender_WithCreateEventArgsReturningNull()
    {
        await NavigateToScenarioAsync("events/event-custom-args");
        await ClickAsync("#register-testevent-with-createventargs-that-returns-null");
        await ClickAsync("#trigger-testevent-directly");
        await ExpectLogAsync("Received testevent with args 'null'");
    }

    [TestMethod]
    public async Task CanRegisterCustomEventAfterRender_WithCreateEventArgsReturningData()
    {
        await NavigateToScenarioAsync("events/event-custom-args");
        await ClickAsync("#register-testevent-with-createventargs-that-supplies-args");
        await ClickAsync("#trigger-testevent-directly");
        await ExpectLogAsync("Received testevent with args '{ MyProp=Native event target ID=test-event-target-child }'");
    }

    [TestMethod]
    public async Task CanAliasBrowserEvent_WithCreateEventArgsReturningData()
    {
        await NavigateToScenarioAsync("events/event-custom-args");
        var input = Page.Locator("#test-event-target-child input");
        await ClickAsync("#register-custom-keydown");
        await TypeAsync(input, "ab");

        await ExpectLogAsync(
            "Received native keydown event",
            "You pressed: a",
            "Received native keydown event",
            "You pressed: b");

        await Expect(input).ToHaveValueAsync("ab");
    }

    [TestMethod]
    public async Task CanAliasBrowserEvent_PreventDefaultOnNativeEvent()
    {
        await NavigateToScenarioAsync("events/event-custom-args");
        var input = Page.Locator("#test-event-target-child input");
        await ClickAsync("#register-custom-keydown");
        await ClickAsync("#custom-keydown-prevent-default");
        await TypeAsync(input, "ab");

        await ExpectLogAsync(
            "Received native keydown event",
            "You pressed: a",
            "Received native keydown event",
            "You pressed: b");

        // Check it was actually preventDefault-ed. The browser inserts the characters, unless the keydown events were
        // canceled, before the key presses return.
        await Expect(input).ToHaveValueAsync("");
    }

    [TestMethod]
    public async Task CanAliasBrowserEvent_StopPropagationIndependentOfNativeEvent()
    {
        await NavigateToScenarioAsync("events/event-custom-args");
        var input = Page.Locator("#test-event-target-child input");
        await ClickAsync("#register-custom-keydown");
        await ClickAsync("#register-yet-another-keydown");
        await ClickAsync("#custom-keydown-stop-propagation");
        await TypeAsync(input, "ab");

        await ExpectLogAsync(
            // The native event still bubbles up to its listener on an ancestor, and
            // other aliased events still receive it, but the stopPropagation-ed
            // variant does not
            "Received native keydown event",
            "Yet another aliased event received: a",
            "Received native keydown event",
            "Yet another aliased event received: b");

        await Expect(input).ToHaveValueAsync("ab");
    }

    [TestMethod]
    public async Task CanHaveMultipleAliasesForASingleBrowserEvent()
    {
        await NavigateToScenarioAsync("events/event-custom-args");
        var input = Page.Locator("#test-event-target-child input");
        await ClickAsync("#register-custom-keydown");
        await ClickAsync("#register-yet-another-keydown");
        await TypeAsync(input, "ab");

        await ExpectLogAsync(
            "Received native keydown event",
            "You pressed: a",
            "Yet another aliased event received: a",
            "Received native keydown event",
            "You pressed: b",
            "Yet another aliased event received: b");

        await Expect(input).ToHaveValueAsync("ab");
    }

    [TestMethod]
    public async Task CanAliasBrowserEvent_WithoutAnyNativeListenerForBrowserEvent()
    {
        // Sets up a registration for a custom event name that's an alias for mouseover,
        // but there's no regular listener for mouseover in the application at this point
        await NavigateToScenarioAsync("events/event-custom-args");
        await ClickAsync("#register-custom-mouseover");

        await Page.RunAndWaitForBlazorEventsAsync(() => Page.Locator("#test-event-target-child").HoverAsync());

        // Nonetheless, the custom event is still received
        await Expect(Page.Locator("#test-log")).ToHaveValueAsync(new Regex("^Received custom mouseover event$", RegexOptions.Multiline));
    }

    [TestMethod]
    public async Task CanRegisterCustomEventAndSupplyComplexParams()
    {
        await NavigateToScenarioAsync("events/event-custom-args");

        // The buttons are enabled once the page has set them up, which Playwright waits for.
        await ClickAsync("#register-sendjsobject");
        await ClickAsync("#trigger-sendjsobject-event-directly");
        await ExpectLogAsync(
            "Received DotNetObject with property: This is correct",
            "Received byte array of length 7 and first entry 1",
            "Event with IJSObjectReference received: Hello!");
    }

    [TestMethod]
    public async Task ThrowsErrorWhenEventNameMatchesBrowserEventName()
    {
        await NavigateToScenarioAsync("events/event-custom-args");

        // Attempt to register a custom event with the same name as the browser event
        await ClickAsync("#register-invalid-same-name-event");

        // Verify that an error is thrown
        await Expect(Page.Locator("#same-name-event-error")).ToContainTextAsync("cannot have the same name as its browserEventName");
    }

    // The log has a line for each message that the app logged.
    private Task ExpectLogAsync(params string[] lines)
        => Expect(Page.Locator("#test-log")).ToHaveValueAsync(string.Concat(lines.Select(line => line + "\n")));

    private Task ClickAsync(string selector) => Page.RunAndWaitForBlazorEventsAsync(() => Page.Locator(selector).ClickAsync());

    private Task TypeAsync(ILocator input, string text) => Page.RunAndWaitForBlazorEventsAsync(() => input.PressSequentiallyAsync(text));
}
