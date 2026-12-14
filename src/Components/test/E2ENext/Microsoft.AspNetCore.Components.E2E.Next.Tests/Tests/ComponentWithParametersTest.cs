// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Parameters that a Razor page of BlazorE2E.ClassicHost passes to a Blazor Server component with the component tag
// helper. The test chooses its own render mode, so it runs once.
[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
public partial class ComponentWithParametersTest : PageTest<BlazorE2E.ClassicHost.Program>
{
    [TestMethod]
    public async Task PassingParametersToComponentsFromThePageWorks()
    {
        // The wait finishes once the circuit has rendered the component with the parameters that it got from the page.
        await Page.GotoAsync("component-with-parameters?QueryValue=testQueryValue");
        await Page.WaitForBlazorReadyAsync();

        var param1 = Page.Locator(".Param1 li");
        await Expect(param1).ToHaveCountAsync(100);
        await Expect(param1.Last).ToHaveTextAsync("99 99");

        // The value's type derives from the parameter's type, and the component gets a value of the derived type.
        await Expect(Page.Locator(".Param2")).ToHaveTextAsync("Value Derived-Value");

        // The parameter captures the values that don't match another parameter.
        await Expect(Page.Locator(".Param3 li")).ToHaveTextAsync(["key1 testQueryValue", "key2 43"]);
    }
}
