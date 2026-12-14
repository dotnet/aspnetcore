// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// ProtectedLocalStorage and ProtectedSessionStorage, which need a circuit. The component (in the Web App) runs with the
// Server render mode on a static page. A new tab is a new page of the same browser context: it shares local storage, and
// starts with empty session storage.
[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
public partial class ProtectedBrowserStorageUsageTest : ScenarioTest
{
    private const string Url = "protected-browser-storage/usage";

    [TestMethod]
    [DataRow("local", "1")]
    [DataRow("session", "1")]
    public async Task StoragePersistsOnRefresh(string storage, string expectedAfterRefresh)
    {
        // Legacy LocalStoragePersistsOnRefresh and SessionStoragePersistsOnRefresh.
        await IncrementAsync(storage);

        await Page.ReloadAsync();

        await Expect(Page.Locator($"#{storage}-count")).ToHaveTextAsync(expectedAfterRefresh);
    }

    [TestMethod]
    [DataRow("local", "1")]
    [DataRow("session", "0")]
    public async Task StorageInANewTab(string storage, string expectedInNewTab)
    {
        // Legacy LocalStoragePersistsAcrossTabs and SessionStorageDoesNotPersistAcrossTabs.
        await IncrementAsync(storage);

        var newTab = await Context.NewPageAsync();
        await newTab.GotoAsync(Url);

        await Expect(newTab.Locator($"#{storage}-count")).ToHaveTextAsync(expectedInNewTab);
    }

    private async Task IncrementAsync(string storage)
    {
        await NavigateToScenarioAsync(Url);
        var count = Page.Locator($"#{storage}-count");
        await Expect(count).ToHaveTextAsync("0");
        await Page.Locator($"#increment-{storage}").ClickAsync();
        await Expect(count).ToHaveTextAsync("1");
    }
}

// Resolving ProtectedLocalStorage and ProtectedSessionStorage on a circuit. The Selenium test also expected
// PlatformNotSupportedException with WebAssembly, but it ran only with server execution.
[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
public partial class ProtectedBrowserStorageInjectionTest : ScenarioTest
{
    [TestMethod]
    [DataRow("local")]
    [DataRow("session")]
    public async Task CanInjectProtectedStorageOnTheServer(string storage)
    {
        await NavigateToScenarioAsync("protected-browser-storage/injection");
        var message = Page.Locator("#message");
        await Expect(message).ToHaveTextAsync("Waiting for injection...");

        await Page.Locator($"#inject-{storage}").ClickAsync();

        await Expect(message).ToHaveTextAsync("Success!");
    }
}