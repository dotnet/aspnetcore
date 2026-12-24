// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

// The page is prerendered, so its button shows before Blazor handles its clicks. The test holds the negotiation of the
// circuit, which the interactive renderer needs, to show that the wait doesn't finish too early.
[UITest]
public partial class ReadinessTests : PageTest<App>
{
    private static readonly TimeSpan NotReadyTimeout = TimeSpan.FromMilliseconds(500);

    [TestMethod]
    public async Task WaitForInteractiveAsync_WaitsUntilBlazorHandlesTheElementsEvents()
    {
        var negotiation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Page.RouteAsync("**/_blazor/negotiate*", async route =>
        {
            await negotiation.Task;
            await route.ContinueAsync();
        });
        await Page.GotoAsync("/server-counter");
        var button = Page.GetByRole(AriaRole.Button, new() { Name = "Click me" });

        var exception = await Assert.ThrowsExactlyAsync<TimeoutException>(() => button.WaitForInteractiveAsync(NotReadyTimeout));
        StringAssert.Contains(exception.Message, "Blazor still had to do this:");
        StringAssert.Contains(exception.Message, "The Server component");

        negotiation.SetResult();
        await button.WaitForInteractiveAsync();
        await button.ClickAsync();
        await Expect(Page.Locator("p[role='status']")).ToHaveTextAsync("Current count: 1");
    }
}
