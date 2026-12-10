// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// A circuit runs when Blazor.start gets nested circuit options. The Selenium test used a function for the retry
/// interval, which start options from a test can't express; a number is also a nested option.
/// </summary>
[UITest]
[RequiresCircuit]
public partial class ServerNestedOptionsTest : ScenarioTest
{
    [TestMethod]
    [BlazorStartOption("circuit.reconnectionOptions.retryIntervalMilliseconds", 5000)]
    public async Task NestedCircuitOptionsAreAccepted()
    {
        await NavigateToScenarioAsync("circuit/reconnection");
        await Expect(Page.Locator("#count")).ToHaveTextAsync("0");

        await Page.Locator("#increment").ClickAsync();

        await Expect(Page.Locator("#count")).ToHaveTextAsync("1");
    }
}
