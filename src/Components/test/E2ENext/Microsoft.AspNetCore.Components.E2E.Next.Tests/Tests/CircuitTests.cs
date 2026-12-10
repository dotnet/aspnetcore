// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// An unhandled exception in a component ends the circuit: Blazor shows the error UI, and the connection closes.
/// </summary>
[UITest]
[RequiresCircuit]
// SignalR logs "Connection disconnected." at the Information level.
[BlazorStartOption("circuit.logLevel", 2)]
// The tests click again after the circuit has ended, on purpose. Blazor may report that before the connection closes.
[AllowErrors("Circuit has been shut down due to error.")]
public partial class CircuitTests : ScenarioTest
{
    private const string TerminatedCircuitError = "There was an unhandled exception on the current circuit";

    [TestMethod]
    [DataRow("constructor-throw")]
    [DataRow("attach-throw")]
    [DataRow("setparameters-sync-throw")]
    [DataRow("setparameters-async-throw")]
    [DataRow("render-throw")]
    [DataRow("afterrender-sync-throw")]
    [DataRow("afterrender-async-throw")]
    // The components throw InvalidTimeZoneException on purpose.
    [AllowErrors("InvalidTimeZoneException")]
    [AllowErrors(TerminatedCircuitError)]
    public async Task ComponentLifecycleMethodThrowsExceptionTerminatesTheCircuit(string id)
    {
        await NavigateToScenarioAsync("circuit/reliability");

        await Page.Locator($"#{id}").ClickAsync();
        await DismissBlazorErrorUIAsync();

        // The circuit is gone, so the browser's connection closes.
        await Page.Locator($"#{id}").ClickAsync();
        await BrowserConsole.WaitForMessageAsync("Connection disconnected.");
    }

    [TestMethod]
    [AllowErrors("InvalidTimeZoneException")]
    [AllowErrors(TerminatedCircuitError)]
    public async Task ComponentDisposeMethodThrowsExceptionTerminatesTheCircuit()
    {
        await NavigateToScenarioAsync("circuit/reliability");

        // The first click renders the component, the second removes it, which disposes it.
        await Page.Locator("#dispose-throw").ClickAsync();
        await Page.Locator("#dispose-throw").ClickAsync();
        await DismissBlazorErrorUIAsync();

        await Page.Locator("#dispose-throw").ClickAsync();
        await BrowserConsole.WaitForMessageAsync("Connection disconnected.");
    }

    [TestMethod]
    [AllowErrors("InvalidTimeZoneException")]
    // In Development, the client gets the exception's details rather than "Location change failed".
    [AllowErrors("LocationChangeException")]
    public async Task OnLocationChanged_ReportsErrorForExceptionInUserCode()
    {
        await NavigateToScenarioAsync("circuit/navigation-failure");

        await Page.Locator("#navigate-to-page").ClickAsync();

        await Expect(Page.Locator("#blazor-error-ui")).ToHaveCSSAsync("display", "block");
        await BrowserConsole.WaitForErrorAsync("An exception occurred while dispatching a location changed event");
    }

    private async Task DismissBlazorErrorUIAsync()
    {
        var errorUi = Page.Locator("#blazor-error-ui");
        await Expect(errorUi).ToHaveCSSAsync("display", "block");
        await errorUi.Locator(".dismiss").ClickAsync();
        await Expect(errorUi).ToHaveCSSAsync("display", "none");
    }
}
