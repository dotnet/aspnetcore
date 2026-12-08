// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Interactive components on a statically rendered page that streams. Blazor starts while the response streams, but it
// activates interactive components only once the page has loaded, so that it activates the components of the final
// content. The test holds the end of the response with a server lock.
// The test can't wait for "would have activated by now", so an early activation that lands after the lock is released
// passes: it fails a regression only when the counter becomes interactive before the check.
[UITest]
[RequiresMixedRenderModes]
public partial class StreamingWithInteractivityTest : ScenarioTest
{
    private const string PagePath = "/streaming/interactive-counter";

    protected override Task ConfigureAppAsync(TestOptions options)
    {
        options.App.ConfigureServices(LockedStreamingControl.Register);
        return Task.CompletedTask;
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ServerComponent_BecomesInteractiveOnlyAfterTheResponseEnds(bool duringEnhancedNavigation)
    {
        IJSHandle order;
        if (duringEnhancedNavigation)
        {
            await NavigateToScenarioAsync("streaming");
            order = await RecordOrderAsync();
            await Page.GetByRole(AriaRole.Link, new() { Name = "Interactive counter while streaming" }).ClickAsync();
        }
        else
        {
            await Page.GotoAsync(PagePath, new() { WaitUntil = WaitUntilState.Commit });
            order = await RecordOrderAsync();
        }

        await GetServerLock(LockedStreamingControl.End).WaitUntilReachedAsync();
        await Page.WaitForBlazorStartedAsync();
        await Expect(Page.Locator("#status")).ToHaveTextAsync("Waiting for more...");
        await Expect(Page.Locator("#is-interactive-0")).ToHaveTextAsync("False");

        await GetServerLock(LockedStreamingControl.End).ReleaseAsync();
        await Expect(Page.Locator("#is-interactive-0")).ToHaveTextAsync("True");
        await Page.Locator("#increment-0").ClickAsync();
        await Expect(Page.Locator("#count-0")).ToHaveTextAsync("1");

        // The page showed the end of the streamed content before the counter became interactive.
        Assert.AreEqual("finished, interactive", string.Join(", ", await order.JsonValueAsync<string[]>()));
    }

    // Records, in the page, the order in which it first shows the end of the streamed content and the interactive
    // counter. The page applies both as DOM changes, which the observer sees in order.
    private Task<IJSHandle> RecordOrderAsync() => Page.EvaluateHandleAsync("""
        () => {
          const order = [];
          const record = () => {
            if (!order.includes('finished') && document.getElementById('status')?.textContent === 'Finished') {
              order.push('finished');
            }

            if (!order.includes('interactive') && document.getElementById('is-interactive-0')?.textContent === 'True') {
              order.push('interactive');
            }
          };

          new MutationObserver(record).observe(document, { subtree: true, childList: true, characterData: true });
          record();
          return order;
        }
        """);
}