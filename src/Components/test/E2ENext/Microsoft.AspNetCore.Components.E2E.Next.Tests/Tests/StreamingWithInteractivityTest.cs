// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Interactive components that an enhanced navigation adds to a statically rendered page that streams. Blazor activates
// them only once the response ends, so that it activates the components of the final content. The test holds the end of
// the response with a server lock.
[UITest]
[RequiresMixedRenderModes]
public partial class StreamingWithInteractivityTest : ScenarioTest
{
    protected override Task ConfigureAppAsync(TestOptions options)
    {
        options.App.ConfigureServices(LockedStreamingControl.Register);
        return Task.CompletedTask;
    }

    [TestMethod]
    public async Task ServerComponent_BecomesInteractiveOnlyAfterTheResponseEnds()
    {
        await Page.GotoAsync("/streaming/interactive-counter");
        await Expect(Page.Locator("#is-interactive-circuit")).ToHaveTextAsync("True");

        await Page.GetByRole(AriaRole.Link, new() { Name = "Stream a second counter" }).ClickAsync();
        await GetServerLock(LockedStreamingControl.End).WaitUntilReachedAsync();
        await Expect(Page.Locator("#status")).ToHaveTextAsync("Waiting for more...");

        // The circuit handles its messages in order. Blazor activates a component as soon as the page shows it, unless the
        // page is loading, so after the circuit handles this later click, an early activation would show.
        await Page.Locator("#increment-circuit").ClickAsync();
        await Expect(Page.Locator("#count-circuit")).ToHaveTextAsync("1");
        await Expect(Page.Locator("#is-interactive-0")).ToHaveTextAsync("False");

        await GetServerLock(LockedStreamingControl.End).ReleaseAsync();
        await Expect(Page.Locator("#status")).ToHaveTextAsync("Finished");
        await Expect(Page.Locator("#is-interactive-0")).ToHaveTextAsync("True");
        await Page.Locator("#increment-0").ClickAsync();
        await Expect(Page.Locator("#count-0")).ToHaveTextAsync("1");
    }

    // https://github.com/dotnet/aspnetcore/issues/52126. The end of the test fails it if the browser logged an error, such
    // as the DOMException of that issue.
    [TestMethod]
    public async Task CanPerformEnhancedNavigation_AfterStreamingUpdate_WithInteractiveComponentInLayout()
    {
        await Page.GotoAsync("streaming/interactive-in-layout", new() { WaitUntil = WaitUntilState.Commit });
        await GetServerLock(LockedStreamingControl.End).WaitUntilReachedAsync();
        await GetServerLock(LockedStreamingControl.End).ReleaseAsync();
        await Expect(Page.Locator("#done-streaming")).ToBeVisibleAsync();
        await Page.WaitForBlazorReadyAsync();
        await Expect(Page.Locator("#is-interactive-counter")).ToHaveTextAsync("True");
        await Page.Locator("#increment-counter").ClickAsync();
        await Expect(Page.Locator("#count-counter")).ToHaveTextAsync("1");

        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(
            () => Page.GetByRole(AriaRole.Link, new() { Name = "Non-streaming" }).ClickAsync());
        Assert.AreEqual(BlazorNavigationKind.Enhanced, navigation.Kind);
        await Expect(Page.Locator("#non-streamed-content")).ToBeVisibleAsync();

        await Page.Locator("#increment-counter").ClickAsync();
        await Expect(Page.Locator("#count-counter")).ToHaveTextAsync("2");
    }
}