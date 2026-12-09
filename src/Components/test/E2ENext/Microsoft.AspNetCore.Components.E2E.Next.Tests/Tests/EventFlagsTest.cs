// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[UITest]
[RequiresInteractivity]
public partial class EventFlagsTest : ScenarioTest
{
    // The background of a focused button.
    private const string Yellow = "rgb(255, 255, 0)";

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task OnMouseDown_WithPreventDefaultEnabled_DoesNotFocusButton(bool handlersEnabled)
    {
        await NavigateToScenarioAsync("events/event-flags");
        if (!handlersEnabled)
        {
            // Disable onmousedown handlers
            await ToggleAsync("#toggle-handlers", "Toggle Event Handlers: False");
        }

        var button = Page.Locator("#mousedown-test-button");
        await button.ClickAsync();

        // Check that the button has not gained focus (should not be yellow). The browser focuses the button as the
        // default action of mousedown, which it has finished when the click returns.
        await Expect(button).Not.ToBeFocusedAsync();
        Assert.AreNotEqual(Yellow, await GetBackgroundColorAsync(button));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task OnMouseDown_WithPreventDefaultDisabled_DoesFocusButton(bool handlersEnabled)
    {
        await NavigateToScenarioAsync("events/event-flags");
        if (!handlersEnabled)
        {
            // Disable onmousedown handlers
            await ToggleAsync("#toggle-handlers", "Toggle Event Handlers: False");
        }

        // Disable preventDefault
        await ToggleAsync("#toggle-prevent-default", "Toggle preventDefault: False");

        var button = Page.Locator("#mousedown-test-button");

        // Get the initial background color and check that it is no yellow
        Assert.AreNotEqual(Yellow, await GetBackgroundColorAsync(button));

        await button.ClickAsync();

        // Check that the button has gained focus (yellow background)
        await Expect(button).ToBeFocusedAsync();
        await Expect(button).ToHaveCSSAsync("background-color", Yellow);
    }

    [TestMethod]
    public async Task OnClick_WithStopPropagationEnabled_DoesNotPropagateToParent()
    {
        await NavigateToScenarioAsync("events/event-flags");
        var eventLog = Page.Locator("#event-log");

        await Page.Locator("#stop-propagation-test-button").ClickAsync();
        await Expect(eventLog).ToContainTextAsync("mousedown handler called on child");

        // The app handles events in order, so once it has handled a later click, the log would show the parent's
        // handler if the first click had reached it.
        await ToggleAsync("#toggle-stop-propagation", "Toggle stopPropagation: False");
        await Expect(eventLog).ToHaveTextAsync("mousedown handler called on child");
    }

    [TestMethod]
    public async Task OnClick_WithStopPropagationDisabled_PropagatesToParent()
    {
        await NavigateToScenarioAsync("events/event-flags");

        // Disable stopPropagation
        await ToggleAsync("#toggle-stop-propagation", "Toggle stopPropagation: False");

        await Page.Locator("#stop-propagation-test-button").ClickAsync();

        var eventLog = Page.Locator("#event-log");
        await Expect(eventLog).ToContainTextAsync("mousedown handler called on child");
        await Expect(eventLog).ToContainTextAsync("mousedown handler called on parent");
    }

    [TestMethod]
    public async Task OnWheel_WithPreventDefaultEnabled_DoesNotScrollDiv()
    {
        await NavigateToScenarioAsync("events/event-flags");
        var scrollableDiv = Page.Locator("#wheel-test-area");

        // Records whether each wheel event was canceled once it has reached the window, after Blazor's listener on the
        // document. A passive listener can't cancel it, so this shows that Blazor's listener isn't passive. The browser
        // doesn't scroll for a canceled wheel event, so the test doesn't wait for a scroll that doesn't happen.
        var wheelEventsCanceled = await Page.EvaluateHandleAsync("""
            () => {
                const canceled = [];
                window.addEventListener('wheel', event => canceled.push(event.defaultPrevented), { passive: true });
                return canceled;
            }
            """);

        // Simulate a wheel scroll action
        await scrollableDiv.HoverAsync();
        await Page.Mouse.WheelAsync(0, 200);

        await Page.WaitForFunctionAsync("canceled => canceled.length > 0", wheelEventsCanceled);
        Assert.IsTrue(await wheelEventsCanceled.EvaluateAsync<bool>("canceled => canceled.every(value => value)"), "Blazor didn't cancel the wheel event.");
        Assert.AreEqual(0, await scrollableDiv.EvaluateAsync<double>("div => div.scrollTop"));
    }

    [TestMethod]
    public async Task OnWheel_WithPreventDefaultDisabled_DoesScrollDiv()
    {
        await NavigateToScenarioAsync("events/event-flags");

        // Disable preventDefault
        await ToggleAsync("#toggle-prevent-default", "Toggle preventDefault: False");

        var scrollableDiv = Page.Locator("#wheel-test-area");

        // Simulate a wheel scroll action
        await scrollableDiv.HoverAsync();
        await Page.Mouse.WheelAsync(0, 200);

        await Page.WaitForFunctionAsync("div => div.scrollTop >= 200", await scrollableDiv.ElementHandleAsync());
    }

    // Each toggle renders its new state in its own text, in the same batch as the flags that it sets.
    private async Task ToggleAsync(string selector, string expectedText)
    {
        var toggle = Page.Locator(selector);
        await toggle.ClickAsync();
        await Expect(toggle).ToContainTextAsync(expectedText);
    }

    private static Task<string> GetBackgroundColorAsync(ILocator element)
        => element.EvaluateAsync<string>("element => getComputedStyle(element).backgroundColor");
}
