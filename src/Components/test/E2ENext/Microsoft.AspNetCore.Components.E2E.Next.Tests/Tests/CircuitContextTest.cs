// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// Component methods run in the context of the circuit's inbound activity (see
/// <c>CircuitHandler.CreateInboundActivityHandler</c>), whether the component renders when the page loads or later.
/// </summary>
[UITest]
[RequiresCircuit]
public partial class CircuitContextTest : ScenarioTest
{
    [TestMethod]
    public async Task ComponentMethods_HaveCircuitContext()
    {
        // The page starts the circuit without the component, which renders after an interactive navigation.
        await NavigateToScenarioAsync("circuit/reconnection");
        await Page.RunAndWaitForBlazorNavigationAsync(
            () => Page.Locator("#circuit-context-link").ClickAsync());

        await AssertCircuitContextAsync();
    }

    [TestMethod]
    public async Task ComponentMethods_HaveCircuitContext_OnInitialPageLoad()
    {
        // https://github.com/dotnet/aspnetcore/issues/57481
        await NavigateToScenarioAsync("circuit/circuit-context");

        await AssertCircuitContextAsync();
    }

    private async Task AssertCircuitContextAsync()
    {
        await Expect(Page.Locator("#circuit-context-title")).ToHaveTextAsync("Circuit Context");

        await Page.Locator("#trigger-click-event-button").ClickAsync();

        foreach (var eventName in new[] { "SetParametersAsync", "OnInitializedAsync", "OnParametersSetAsync", "OnAfterRenderAsync", "InvokeDotNet", "OnClickEvent" })
        {
            await Expect(Page.Locator($"#circuit-context-result-{eventName}")).ToHaveTextAsync("True");
        }
    }
}
