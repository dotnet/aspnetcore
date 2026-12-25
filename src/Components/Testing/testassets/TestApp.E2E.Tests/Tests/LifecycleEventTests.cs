// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

// The lifecycle events that a test suite builds on run in the order of the test's lifecycle, with the real server and
// browser context.
[UITest]
public partial class LifecycleEventTests : PageTest<App>
{
    private readonly List<string> _events = [];

    protected override void OnServerStarting(ServerStartOptions options)
    {
        base.OnServerStarting(options);
        _events.Add(nameof(OnServerStarting));
    }

    protected override async Task OnServerStartedAsync(ServerInstance server)
    {
        await base.OnServerStartedAsync(server);
        _events.Add(nameof(OnServerStartedAsync));
    }

    protected override async Task OnContextCreatedAsync(IBrowserContext context)
    {
        await base.OnContextCreatedAsync(context);
        _events.Add(nameof(OnContextCreatedAsync));
        await context.AddInitScriptAsync("window.preparedByTheTestSuite = true;");
    }

    [TestMethod]
    public async Task LifecycleEvents_RunBeforeTheTestMethod_InOrder()
    {
        CollectionAssert.AreEqual(
            new[] { nameof(OnServerStarting), nameof(OnServerStartedAsync), nameof(OnContextCreatedAsync) },
            _events);

        await Page.GotoAsync("/");
        Assert.IsTrue(await Page.EvaluateAsync<bool>("() => window.preparedByTheTestSuite === true"));
    }
}
