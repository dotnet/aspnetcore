// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[UITest]
[RequiresStaticRendering]
public partial class SectionsWithStreamingRenderingTest : ScenarioTest
{
    protected override Task ConfigureAppAsync(TestOptions options)
    {
        options.App.ConfigureServices(LockedStreamingControl.Register);
        return Task.CompletedTask;
    }

    [TestMethod]
    public async Task StreamingRenderingForSectionOutletContentIsDeterminedByMatchingSectionContent()
    {
        await Page.GotoAsync("streaming/sections", new() { WaitUntil = WaitUntilState.Commit });
        await GetServerLock(LockedStreamingControl.Item(1)).WaitUntilReachedAsync();

        var items = Page.GetByRole(AriaRole.Listitem);
        var status = Page.Locator("#status");
        await Expect(Page.Locator("h1")).ToHaveTextAsync("Sections with Streaming");
        await Expect(Page.Locator("#first-section-content")).ToHaveCountAsync(0);
        await Expect(status).ToHaveTextAsync("Waiting for more...");
        await Expect(items).ToHaveCountAsync(0);

        // The outlet streams, because its content comes from a streaming component.
        for (var number = 1; number <= 3; number++)
        {
            await GetServerLock(LockedStreamingControl.Item(number)).ReleaseAsync();
            await Expect(items).ToHaveTextAsync(Enumerable.Range(1, number).Select(i => $"Item {i}").ToArray());
            await Expect(status).ToHaveTextAsync("Waiting for more...");
            await Expect(Page.Locator("blazor-ssr")).ToHaveCountAsync(0);
        }

        await GetServerLock(LockedStreamingControl.End).ReleaseAsync();
        await Expect(status).ToHaveTextAsync("Finished");
    }
}
