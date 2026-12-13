// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The trimmer removes the framework's code for features that a published app turns off. The pages check with
// reflection what it kept. The standalone app turns metrics off (MetricsSupport=false); Hot Reload is off in Release.
[TestClass]
[RequiresStandaloneWebAssembly]
[RequiresPublishedRelease]
public partial class WebAssemblyTrimmingTest : ScenarioTest
{
    [TestMethod]
    public async Task HotReloadCodeIsTrimmed()
    {
        await NavigateToScenarioAsync("trimming/hot-reload");

        // The type stays, without the method that applies updates.
        await Expect(Page.Locator("#hot-reload-manager-found")).ToHaveTextAsync("true");
        await Expect(Page.Locator("#update-application-found")).ToHaveTextAsync("false");
    }

    [TestMethod]
    public async Task MetricsCodeIsTrimmed()
    {
        await NavigateToScenarioAsync("trimming/metrics");

        await Expect(Page.Locator("#is-supported")).ToHaveTextAsync("false");

        // The types stay, without the methods that record metrics and traces.
        await Expect(Page.Locator("#metrics-found")).ToHaveTextAsync("true");
        await Expect(Page.Locator("#fail-event-sync-found")).ToHaveTextAsync("false");
        await Expect(Page.Locator("#activity-source-found")).ToHaveTextAsync("true");
        await Expect(Page.Locator("#start-handle-event-activity-found")).ToHaveTextAsync("false");
    }
}
