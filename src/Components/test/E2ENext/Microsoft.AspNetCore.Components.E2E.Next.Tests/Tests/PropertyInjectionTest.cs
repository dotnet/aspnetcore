// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[UITest]
[RequiresInteractivity]
public partial class PropertyInjectionTest : ScenarioTest
{
    private const string InvalidServiceKeyError =
        "Cannot provide a value for property 'InvalidKeyedService' on type 'BlazorE2E.Scenarios.PropertyInjection.InvalidServiceKey'. " +
        "There is no registered keyed service of type 'BlazorE2E.Scenarios.PropertyInjection.TestKeyedService' with key 'invalid-key'.";

    private const string InvalidKeyedServiceTypeError =
        "Cannot provide a value for property 'NavigationManager' on type 'BlazorE2E.Scenarios.PropertyInjection.InvalidKeyedServiceType'. " +
        "There is no registered keyed service of type 'Microsoft.AspNetCore.Components.NavigationManager' with key 'keyed-service-1'.";

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await NavigateToScenarioAsync("property-injection");
    }

    [TestMethod]
    public async Task PropertyInjection_Works_ForKeyedServices()
    {
        await Expect(Page.Locator("#keyed-service-value-1")).ToHaveTextAsync("value-1");
        await Expect(Page.Locator("#keyed-service-value-2")).ToHaveTextAsync("value-2");
    }

    // The exception is unhandled, so the app logs it to the browser console and shows the error UI. When the page runs
    // on the server, the exception also ends the circuit, which logs it.
    [TestMethod]
    [AllowErrors(InvalidServiceKeyError)]
    public async Task PropertyInjection_Throws_WhenServiceKeyIsInvalid()
    {
        await Expect(Page.Locator("#keyed-service-value-1")).ToHaveTextAsync("value-1");
        await Expect(Page.Locator("#keyed-service-value-2")).ToHaveTextAsync("value-2");

        await Page.Locator("#invalid-service-key").ClickAsync();

        await Expect(Page.Locator("#blazor-error-ui")).ToHaveCSSAsync("display", "block");
        await BrowserConsole.WaitForErrorAsync(InvalidServiceKeyError);
    }

    [TestMethod]
    [AllowErrors(InvalidKeyedServiceTypeError)]
    public async Task PropertyInjection_Throws_WhenKeyedServiceTypeDoesNotMatch()
    {
        await Expect(Page.Locator("#keyed-service-value-1")).ToHaveTextAsync("value-1");
        await Expect(Page.Locator("#keyed-service-value-2")).ToHaveTextAsync("value-2");

        await Page.Locator("#invalid-keyed-service-type").ClickAsync();

        await Expect(Page.Locator("#blazor-error-ui")).ToHaveCSSAsync("display", "block");
        await BrowserConsole.WaitForErrorAsync(InvalidKeyedServiceTypeError);
    }
}
