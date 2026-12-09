// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Each action waits until Blazor has handled the events that it dispatched, so the log then shows everything that the
// action caused, including a check that an event had no effect, and a toggle's flags are on the page.
[UITest]
[RequiresInteractivity]
public partial class EventBubblingTest : ScenarioTest
{
    // Note that currently we only support custom events if they have bubble:true.
    // That's because the event delegator doesn't know which custom events bubble and which don't,
    // so it doesn't know whether to register a normal handler or a capturing one. If this becomes
    // a problem, we could consider registering both types of handler and just bailing out from
    // the one that doesn't match the 'bubbles' flag on the received event object.

    [TestMethod]
    public async Task BubblingStandardEvent_FiredOnElementWithHandler()
    {
        await NavigateToScenarioAsync("events/event-bubbling");
        await ClickAsync("#button-with-onclick");

        // Triggers event on target and ancestors with handler in upwards direction
        await ExpectLogAsync("target onclick", "parent onclick");
    }

    [TestMethod]
    public async Task BubblingStandardEvent_FiredOnElementWithoutHandler()
    {
        await NavigateToScenarioAsync("events/event-bubbling");
        await ClickAsync("#button-without-onclick");

        // Triggers event on ancestors with handler in upwards direction
        await ExpectLogAsync("parent onclick");
    }

    [TestMethod]
    public async Task BubblingCustomEvent_FiredOnElementWithHandler()
    {
        await NavigateToScenarioAsync("events/event-bubbling");
        await TriggerCustomBubblingEventAsync("element-with-onsneeze", "sneeze");

        // Triggers event on target and ancestors with handler in upwards direction
        await ExpectLogAsync("target onsneeze", "parent onsneeze");
    }

    [TestMethod]
    public async Task BubblingCustomEvent_FiredOnElementWithoutHandler()
    {
        await NavigateToScenarioAsync("events/event-bubbling");
        await TriggerCustomBubblingEventAsync("element-without-onsneeze", "sneeze");

        // Triggers event on ancestors with handler in upwards direction
        await ExpectLogAsync("parent onsneeze");
    }

    [TestMethod]
    public async Task NonBubblingEvent_FiredOnElementWithHandler()
    {
        await NavigateToScenarioAsync("events/event-bubbling");
        await ClickAsync("#input-with-onfocus");

        // Triggers event only on target, not other ancestors with event handler
        await ExpectLogAsync("target onfocus");
    }

    [TestMethod]
    public async Task NonBubblingEvent_FiredOnElementWithoutHandler()
    {
        await NavigateToScenarioAsync("events/event-bubbling");
        await ClickAsync("#input-without-onfocus");

        // Triggers no event
        await ExpectLogAsync();
    }

    [TestMethod]
    [DataRow("target")]
    [DataRow("intermediate")]
    public async Task StopPropagation(string whereToStopPropagation)
    {
        await NavigateToScenarioAsync("events/event-bubbling");
        var button = "#button-with-onclick";
        var stopPropagation = $"#{whereToStopPropagation}-stop-propagation";

        // If stopPropagation is off, we observe the event on the listener and all its ancestors
        await ClickAsync(button);
        await ExpectLogAsync("target onclick", "parent onclick");

        // If stopPropagation is on, the event doesn't reach the ancestor
        // Note that in the "intermediate element" case, the intermediate element does *not* itself
        // listen for this event, which shows that stopPropagation works independently of handling
        await ClearLogAsync();
        await ClickAsync(stopPropagation);
        await ClickAsync(button);
        await ExpectLogAsync("target onclick");

        // We can also toggle it back off
        await ClearLogAsync();
        await ClickAsync(stopPropagation);
        await ClickAsync(button);
        await ExpectLogAsync("target onclick", "parent onclick");
    }

    [TestMethod]
    public async Task PreventDefaultWorksOnTarget()
    {
        await NavigateToScenarioAsync("events/event-bubbling");

        // Clicking a checkbox without preventDefault produces both "click" and "change"
        // events, and it becomes checked
        await ClickAsync("#checkbox-with-preventDefault-false");
        await ExpectLogAsync("Checkbox click", "Checkbox change");
        await Expect(Page.Locator("#checkbox-with-preventDefault-false")).ToBeCheckedAsync();

        // Clicking a checkbox with preventDefault produces a "click" event, but no "change"
        // event, and it remains unchecked
        await ClearLogAsync();
        await ClickAsync("#checkbox-with-preventDefault-true");
        await ExpectLogAsync("Checkbox click");
        await Expect(Page.Locator("#checkbox-with-preventDefault-true")).Not.ToBeCheckedAsync();
    }

    [TestMethod]
    public async Task PreventDefault_WorksOnAncestorElement()
    {
        await NavigateToScenarioAsync("events/event-bubbling");
        var checkboxWithoutPreventDefault = Page.Locator("#checkbox-with-preventDefault-false");

        // Even though the checkbox we're clicking this case does *not* have preventDefault,
        // if its ancestor does, then we don't get the "change" event and it remains unchecked
        await ClickAsync("#ancestor-prevent-default");
        await ClickAsync("#checkbox-with-preventDefault-false");
        await ExpectLogAsync("Checkbox click");
        await Expect(checkboxWithoutPreventDefault).Not.ToBeCheckedAsync();

        // We can also toggle it back off dynamically
        await ClickAsync("#ancestor-prevent-default");
        await ClearLogAsync();
        await ClickAsync("#checkbox-with-preventDefault-false");
        await ExpectLogAsync("Checkbox click", "Checkbox change");
        await Expect(checkboxWithoutPreventDefault).ToBeCheckedAsync();
    }

    [TestMethod]
    public async Task PreventDefaultCanBlockKeystrokes()
    {
        await NavigateToScenarioAsync("events/event-bubbling");

        // Focusing the textbox keeps its caret after the text, so that each keystroke appends like Selenium's did. The
        // browser inserts the character, unless the keydown event was canceled, before the key press returns.
        var textbox = Page.Locator("#textbox-that-can-block-keystrokes");

        // By default, the textbox accepts keystrokes
        await PressAsync(textbox, "a");
        await ExpectLogAsync("Received keydown");
        await Expect(textbox).ToHaveValueAsync("a");

        // We can turn on preventDefault to stop keystrokes
        // There will still be a keydown event, but we're preventing it from actually changing the textbox value
        await ClearLogAsync();
        await ClickAsync("#prevent-keydown");
        await PressAsync(textbox, "b");
        await ExpectLogAsync("Received keydown");
        await Expect(textbox).ToHaveValueAsync("a");

        // We can turn it back off
        await ClearLogAsync();
        await ClickAsync("#prevent-keydown");
        await PressAsync(textbox, "c");
        await ExpectLogAsync("Received keydown");
        await Expect(textbox).ToHaveValueAsync("ac");
    }

    private Task ClickAsync(string selector) => Page.RunAndWaitForBlazorEventsAsync(() => Page.Locator(selector).ClickAsync());

    private async Task PressAsync(ILocator textbox, string key)
    {
        await textbox.FocusAsync();
        await Page.RunAndWaitForBlazorEventsAsync(() => Page.Keyboard.PressAsync(key));
    }

    // The log has a line for each event that the app handled.
    private Task ExpectLogAsync(params string[] lines)
        => Expect(Page.Locator("textarea")).ToHaveValueAsync(string.Concat(lines.Select(line => line + "\n")));

    private async Task ClearLogAsync()
    {
        await ClickAsync("#clear-log");
        await ExpectLogAsync();
    }

    private Task TriggerCustomBubblingEventAsync(string elementId, string eventName)
        => Page.RunAndWaitForBlazorEventsAsync(() => Page.EvaluateAsync(
            "([elementId, eventName]) => document.getElementById(elementId).dispatchEvent(new Event(eventName, { bubbles: true }))",
            new[] { elementId, eventName }));
}