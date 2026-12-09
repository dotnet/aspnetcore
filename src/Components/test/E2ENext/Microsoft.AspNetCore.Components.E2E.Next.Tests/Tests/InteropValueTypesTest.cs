// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[UITest]
[RequiresInteractivity]
public partial class InteropValueTypesTest : ScenarioTest
{
    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await NavigateToScenarioAsync("interop/interop-value-types");

        await Page.Locator("#btn-interop").ClickAsync();

        // The values render in the same render as the done marker, so they are final.
        await Expect(Page.Locator("#done-with-interop")).ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task CanRetrieveStoredGuidAsString()
    {
        var text = await Page.Locator("#string-get-by-interop").TextContentAsync();

        Assert.AreNotEqual(string.Empty, text);
        Assert.AreNotEqual(default, Guid.Parse(text!));
    }

    [TestMethod]
    public async Task CanRetrieveStoredGuidAsGuid()
    {
        var text = await Page.Locator("#guid-get-by-interop").TextContentAsync();

        Assert.AreNotEqual(default, Guid.Parse(text!));
    }

    [TestMethod]
    public async Task CanRetrieveStoredGuidAsNullableGuid()
    {
        var text = await Page.Locator("#nullable-guid-get-by-interop").TextContentAsync();

        Assert.AreNotEqual(default, Guid.Parse(text!));
    }

    [TestMethod]
    public async Task CanRetrieveNullAsNullableGuid()
    {
        await Expect(Page.Locator("#null-loaded-into-nullable")).ToHaveTextAsync(true.ToString());
    }
}
