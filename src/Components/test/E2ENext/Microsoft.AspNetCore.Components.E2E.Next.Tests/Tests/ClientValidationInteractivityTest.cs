// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Inputs in an interactive render mode don't register for client validation (only static rendering provides it), so
// an interactive page emits no carrier, neither when it's prerendered nor once it's interactive. From the Selenium
// ClientValidationTest, whose other tests run only with static rendering.
[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
public partial class ClientValidationInteractivityTest : ScenarioTest
{
    [TestMethod]
    public async Task InteractiveRenderMode_EmitsNoCarrier()
    {
        await using (await GoToWithBlazorScriptHeldAsync("forms/client-validation/interactive-validation"))
        {
            await Expect(Page.Locator("#page-title")).ToBeAttachedAsync();
            await Expect(Page.Locator("blazor-client-validation-data")).ToHaveCountAsync(0);
        }

        await Page.WaitForBlazorReadyAsync();
        await Expect(Page.Locator("blazor-client-validation-data")).ToHaveCountAsync(0);
    }
}
