// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.Scenarios;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The Selenium suite's ServerJSRootComponentsTest also reran JSRootComponentsTest on the server, which the configuration
// matrix does here. Only circuits limit the number of JavaScript root components (CircuitOptions.RootComponents).
[UITest]
[RequiresCircuit]
[AppConfiguration(ScenarioJSComponentConfigurationExtensions.RegisterOnServerConfigurationKey, "true")]
[AppConfiguration("CircuitOptions:RootComponents:MaxJSRootComponents", "5")]
public partial class ServerJSRootComponentsTest : ScenarioTest
{
    [TestMethod]
    public async Task CannotExceedTheConfiguredNumberOfJSComponents()
    {
        await NavigateToScenarioAsync("js-root-components");
        var message = Page.Locator("#message");

        // The test app allows 5 JS components
        var addButton = Page.Locator("#add-root-component");
        for (var i = 1; i <= 5; i++)
        {
            await addButton.ClickAsync();
            await Expect(message).ToHaveTextAsync($"Added component in root-container-{i}");
        }

        // If we dispose one, that frees up one slot
        await Page.Locator("#remove-root-component").ClickAsync();
        await Expect(message).ToHaveTextAsync("Disposed component in root-container-1");

        // ... so we can add a new one, that will work
        await addButton.ClickAsync();
        await Expect(message).ToHaveTextAsync("Added component in root-container-6");
        var dynamicRootContainer = Page.Locator("#root-container-6");
        await Expect(dynamicRootContainer.Locator(".click-count")).ToHaveTextAsync("0");
        await dynamicRootContainer.Locator(".increment").ClickAsync();
        await dynamicRootContainer.Locator(".increment").ClickAsync();
        await Expect(dynamicRootContainer.Locator(".click-count")).ToHaveTextAsync("2");

        // If we don't dispose one, we can't add another. The scenario doesn't handle the error, so the browser reports
        // it, after the circuit rejected the component.
        await addButton.ClickAsync();
        await BrowserConsole.WaitForErrorAsync("Cannot add further JS root components because the configured limit of 5 has been reached.");

        // Check the UI did update by showing that our previous component still works
        await dynamicRootContainer.Locator(".increment").ClickAsync();
        await Expect(dynamicRootContainer.Locator(".click-count")).ToHaveTextAsync("3");

        // Here's where we check that our most recent attempt to add another didn't do it
        await Expect(Page.Locator("#root-container-7")).ToHaveCountAsync(1);
        await Expect(Page.Locator("#root-container-7 *")).ToHaveCountAsync(0);
    }
}
