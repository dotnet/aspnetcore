// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// A named form that the app's root component renders itself, outside any page, so it has no parent form mapping context.
[TestClass]
[RequiresStaticRendering]
[AppConfiguration("Scenarios:RootComponent", "NamedForm")]
public partial class NamedFormNoParentBindingContextTest : ScenarioTest
{
    [TestMethod]
    public async Task CanDispatchToNamedFormNoParentBindingContext()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("");
        await Expect(Page.Locator("#ready")).ToBeAttachedAsync();
        Assert.AreEqual("named-form-handler", await Page.Locator("form input[name=_handler]").InputValueAsync());

        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator("#send").ClickAsync());

        Assert.AreEqual(BlazorNavigationKind.Enhanced, navigation.Kind);
        await Expect(Page.Locator("#pass")).ToBeAttachedAsync();
    }
}
