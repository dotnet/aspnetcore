// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

[UITest]
public partial class PageVisibilityTests : PageTest<App>
{
    [TestMethod]
    public async Task SetVisibilityAsync_ChangesTheVisibilityThatThePageSees()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/static-info");
        await Page.EvaluateAsync("() => { window.visibilityChanges = []; document.addEventListener('visibilitychange', () => visibilityChanges.push(document.visibilityState)); }");

        await Page.SetVisibilityAsync(hidden: true);
        Assert.IsTrue(await Page.EvaluateAsync<bool>("() => document.hidden"));

        await Page.SetVisibilityAsync(hidden: false);
        Assert.IsFalse(await Page.EvaluateAsync<bool>("() => document.hidden"));
        CollectionAssert.AreEqual(new[] { "hidden", "visible" }, await Page.EvaluateAsync<string[]>("() => visibilityChanges"));
    }
}
