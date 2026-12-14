// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The persist-component-state tag helper in a Razor page of BlazorE2E.ClassicHost, with components that are interactive
// with Blazor Server or with WebAssembly: the page persists the state of the components and of a scoped service when it
// prerenders them, and the interactive components restore it in their first render. The tests choose their own render
// modes, so they run once.
[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
[StartBlazorManually]
public partial class SaveStateTest : PageTest<BlazorE2E.ClassicHost.Program>
{
    [TestMethod]
    [DataRow("server")]
    [DataRow("webassembly")]
    public async Task PreservesStateForSingleComponent(string mode)
    {
        await Page.GotoAsync($"save-state/{mode}/single");
        var prerenderedState = await Page.Locator("#state-State1").TextContentAsync();
        var serviceState = await Page.Locator("#service-state").TextContentAsync();
        var serviceStateAfterPersisting = await Page.Locator("#service-state-after").TextContentAsync();
        Assert.AreNotEqual(serviceStateAfterPersisting, serviceState);

        await StartInteractivityAsync();

        await Expect(Page.Locator("#restored-State1")).ToHaveTextAsync("true");
        await Expect(Page.Locator("#state-State1")).ToHaveTextAsync(prerenderedState!);
        // The service has the state that the page persisted, not the state that it had after.
        await Expect(Page.Locator("#service-State1")).ToHaveTextAsync(serviceState!);
    }

    [TestMethod]
    [DataRow("server")]
    [DataRow("webassembly")]
    public async Task PreservedStateIsOnlyAvailableDuringFirstRender(string mode)
    {
        await Page.GotoAsync($"save-state/{mode}/single");
        var prerenderedState = await Page.Locator("#state-State1").TextContentAsync();
        var prerenderedExtraState = await Page.Locator("#extra-Extra").TextContentAsync();

        await StartInteractivityAsync();

        await Expect(Page.Locator("#restored-State1")).ToHaveTextAsync("true");
        await Expect(Page.Locator("#state-State1")).ToHaveTextAsync(prerenderedState!);
        await Expect(Page.Locator("#extra-Extra")).ToHaveCountAsync(0);

        // The component reads the extra state after its first render, when the persisted state is gone.
        await Page.Locator("#button-Extra").ClickAsync();
        await Expect(Page.GetByText("Extra state available: false")).ToBeVisibleAsync();
        await Expect(Page.Locator("#extra-Extra")).Not.ToHaveTextAsync(prerenderedExtraState!);
    }

    [TestMethod]
    [DataRow("server")]
    [DataRow("webassembly")]
    public async Task PreservesStateForMultipleComponents(string mode)
    {
        await Page.GotoAsync($"save-state/{mode}/multiple");
        var prerenderedState1 = await Page.Locator("#state-State1").TextContentAsync();
        var prerenderedState2 = await Page.Locator("#state-State2").TextContentAsync();
        var serviceState = await Page.Locator("#service-state").TextContentAsync();
        var serviceStateAfterPersisting = await Page.Locator("#service-state-after").TextContentAsync();
        Assert.AreNotEqual(serviceStateAfterPersisting, serviceState);

        // The service's state changed between the two components.
        Assert.AreNotEqual(
            await Page.Locator("#service-State1").TextContentAsync(),
            await Page.Locator("#service-State2").TextContentAsync());

        await StartInteractivityAsync();

        await Expect(Page.Locator("#restored-State1")).ToHaveTextAsync("true");
        await Expect(Page.Locator("#restored-State2")).ToHaveTextAsync("true");
        await Expect(Page.Locator("#state-State1")).ToHaveTextAsync(prerenderedState1!);
        await Expect(Page.Locator("#state-State2")).ToHaveTextAsync(prerenderedState2!);
        // Both components have the service's state that the page persisted.
        await Expect(Page.Locator("#service-State1")).ToHaveTextAsync(serviceState!);
        await Expect(Page.Locator("#service-State2")).ToHaveTextAsync(serviceState!);
    }

    private async Task StartInteractivityAsync()
    {
        await Page.StartBlazorAsync();
        await Page.WaitForBlazorReadyAsync();
    }
}
