// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

// Tests of apps that run in another hosting environment than Development.
[TestClass]
[AppEnvironment("Testing")]
public partial class AppEnvironmentTests : PageTest<App>
{
    [TestMethod]
    public async Task App_RunsInTheEnvironmentThatTheClassDeclares()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/static-info");

        await Expect(Page.GetByText("Environment: Testing")).ToBeVisibleAsync();
    }

    [TestMethod]
    [AppEnvironment("Staging")]
    public async Task MethodEnvironment_OverridesTheClasses()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/static-info");

        await Expect(Page.GetByText("Environment: Staging")).ToBeVisibleAsync();
    }
}