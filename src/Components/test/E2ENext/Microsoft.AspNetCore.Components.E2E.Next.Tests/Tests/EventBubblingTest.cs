// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Some checks need to know that an event had no effect. Blazor dispatches events in the order that the browser fires
// them, and the app handles them in that order, so these tests trigger a later event that has an effect (a fence) and
// check the log once it shows that event.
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
        await Page.Locator("#button-with-onclick").ClickAsync();

        // Triggers event on target and ancestors with handler in upwards direction
        await ExpectLogAsync("target onclick", "parent onclick");
    }

    [TestMethod]
    public async Task BubblingStandardEvent_FiredOnElementWithoutHandler()
    {
        await NavigateToScenarioAsync("events/event-bubbling");
        await Page.Locator("#button-without-onclick").ClickAsync();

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
        await Page.Locator("#input-with-onfocus").ClickAsync();

        // Triggers event only on target, not other ancestors with event handler
        await ClickFenceAsync();
        await ExpectLogAsync("target onfocus", FenceEntry);
    }

    [TestMethod]
    public async Task NonBubblingEvent_FiredOnElementWithoutHandler()
    {
        await NavigateToScenarioAsync("events/event-bubbling");
        await Page.Locator("#input-without-onfocus").ClickAsync();

        // Triggers no event
        await ClickFenceAsync();
        await ExpectLogAsync(FenceEntry);
    }

    [TestMethod]
    [DataRow("target")]
    [DataRow("intermediate")]
    public async Task StopPropagation(string whereToStopPropagation)
    {
        await NavigateToScenarioAsync("events/event-bubbling");
        var button = Page.Locator("#button-with-onclick");
        var stopPropagation = Page.Locator($"#{whereToStopPropagation}-stop-propagation");

        // If stopPropagation is off, we observe the event on the listener and all its ancestors
        await button.ClickAsync();
        await ExpectLogAsync("target onclick", "parent onclick");

        // If stopPropagation is on, the event doesn't reach the ancestor
        // Note that in the "intermediate element" case, the intermediate element does *not* itself
        // listen for this event, which shows that stopPropagation works independently of handling
        await ClearLogAsync();
        await stopPropagation.ClickAsync();
        await ExpectOptionAsync($"{whereToStopPropagation}StopPropagation=True");
        await button.ClickAsync();

        // The fence that the other tests click is inside the intermediate element, so focus an input instead.
        await Page.Locator("#input-with-onfocus").ClickAsync();
        await ExpectLogAsync("target onclick", "target onfocus");

        // We can also toggle it back off
        await ClearLogAsync();
        await stopPropagation.ClickAsync();
        await ExpectOptionAsync($"{whereToStopPropagation}StopPropagation=False");
        await button.ClickAsync();
        await ExpectLogAsync("target onclick", "parent onclick");
    }

    [TestMethod]
    public async Task PreventDefaultWorksOnTarget()
    {
        await NavigateToScenarioAsync("events/event-bubbling");

        // Clicking a checkbox without preventDefault produces both "click" and "change"
        // events, and it becomes checked
        var checkboxWithoutPreventDefault = Page.Locator("#checkbox-with-preventDefault-false");
        await checkboxWithoutPreventDefault.ClickAsync();
        await ExpectLogAsync("Checkbox click", "Checkbox change");
        await Expect(checkboxWithoutPreventDefault).ToBeCheckedAsync();

        // Clicking a checkbox with preventDefault produces a "click" event, but no "change"
        // event, and it remains unchecked
        await ClearLogAsync();
        var checkboxWithPreventDefault = Page.Locator("#checkbox-with-preventDefault-true");
        await checkboxWithPreventDefault.ClickAsync();
        await ClickFenceAsync();
        await ExpectLogAsync("Checkbox click", FenceEntry);
        await Expect(checkboxWithPreventDefault).Not.ToBeCheckedAsync();
    }

    [TestMethod]
    public async Task PreventDefault_WorksOnAncestorElement()
    {
        await NavigateToScenarioAsync("events/event-bubbling");

        // Even though the checkbox we're clicking this case does *not* have preventDefault,
        // if its ancestor does, then we don't get the "change" event and it remains unchecked
        await Page.Locator("#ancestor-prevent-default").ClickAsync();
        await ExpectOptionAsync("ancestorPreventDefault=True");
        var checkboxWithoutPreventDefault = Page.Locator("#checkbox-with-preventDefault-false");
        await checkboxWithoutPreventDefault.ClickAsync();
        await ClickFenceAsync();
        await ExpectLogAsync("Checkbox click", FenceEntry);
        await Expect(checkboxWithoutPreventDefault).Not.ToBeCheckedAsync();

        // We can also toggle it back off dynamically
        await Page.Locator("#ancestor-prevent-default").ClickAsync();
        await ExpectOptionAsync("ancestorPreventDefault=False");
        await ClearLogAsync();
        await checkboxWithoutPreventDefault.ClickAsync();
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
        await textbox.FocusAsync();
        await Page.Keyboard.PressAsync("a");
        await ExpectLogAsync("Received keydown");
        await Expect(textbox).ToHaveValueAsync("a");

        // We can turn on preventDefault to stop keystrokes
        // There will still be a keydown event, but we're preventing it from actually changing the textbox value
        await ClearLogAsync();
        await Page.Locator("#prevent-keydown").ClickAsync();
        await ExpectOptionAsync("preventOnKeyDown=True");
        await textbox.FocusAsync();
        await Page.Keyboard.PressAsync("b");
        await ExpectLogAsync("Received keydown");
        await Expect(textbox).ToHaveValueAsync("a");

        // We can turn it back off
        await ClearLogAsync();
        await Page.Locator("#prevent-keydown").ClickAsync();
        await ExpectOptionAsync("preventOnKeyDown=False");
        await textbox.FocusAsync();
        await Page.Keyboard.PressAsync("c");
        await ExpectLogAsync("Received keydown");
        await Expect(textbox).ToHaveValueAsync("ac");
    }

    // What clicking the button without a handler logs: its ancestor handles the click.
    private const string FenceEntry = "parent onclick";

    private Task ClickFenceAsync() => Page.Locator("#button-without-onclick").ClickAsync();

    // The log has a line for each event that the app handled.
    private Task ExpectLogAsync(params string[] lines)
        => Expect(Page.Locator("textarea")).ToHaveValueAsync(string.Concat(lines.Select(line => line + "\n")));

    private async Task ClearLogAsync()
    {
        await Page.Locator("#clear-log").ClickAsync();
        await ExpectLogAsync();
    }

    // The page renders the options with the flags that they set, so once it shows an option, the browser has the flag.
    private Task ExpectOptionAsync(string option)
        => Expect(Page.Locator("#options-state")).ToContainTextAsync(option);

    private Task TriggerCustomBubblingEventAsync(string elementId, string eventName)
        => Page.EvaluateAsync(
            "([elementId, eventName]) => document.getElementById(elementId).dispatchEvent(new Event(eventName, { bubbles: true }))",
            new[] { elementId, eventName });
}
