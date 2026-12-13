// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// A Hot Reload update renders the circuit's components again, even a component whose ShouldRender returns false. The app
// applies an update the way the runtime's Hot Reload agent does (hot-reload/apply-update). Hot Reload is on in a Debug
// build of the app; the switch turns it on in a Release build too.
[TestClass]
[RequiresCircuit]
[AppContextSwitch("System.Reflection.Metadata.MetadataUpdater.IsSupported", true)]
public partial class HotReloadTest : ScenarioTest
{
    [TestMethod]
    public async Task InvokingRender_CausesComponentToRender()
    {
        await NavigateToScenarioAsync("hot-reload/render-on-update");

        await Expect(Page.Locator("#render-count")).ToHaveTextAsync("This component was rendered 1 time(s).");
        await Expect(Page.Locator("#title")).ToHaveTextAsync("Initial title");
        await Expect(Page.Locator("#should-render-count")).ToHaveTextAsync("Component with ShouldRender=false was rendered 1 time(s).");

        var response = await Page.APIRequest.PostAsync("hot-reload/apply-update");
        Assert.IsTrue(response.Ok, $"The update failed: {response.Status}.");

        await Expect(Page.Locator("#render-count")).ToHaveTextAsync("This component was rendered 2 time(s).");
        await Expect(Page.Locator("#title")).ToHaveTextAsync("Initial title");
        await Expect(Page.Locator("#should-render-count")).ToHaveTextAsync("Component with ShouldRender=false was rendered 2 time(s).");
    }
}
