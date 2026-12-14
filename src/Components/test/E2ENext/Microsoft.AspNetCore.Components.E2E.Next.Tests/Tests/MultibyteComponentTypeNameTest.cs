// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
public partial class MultibyteComponentTypeNameTest : ScenarioTest
{
    [TestMethod]
    [DataRow("server")]
    [DataRow("webassembly")]
    public async Task CanRenderInteractiveComponentsWithMultibyteName(string renderMode)
    {
        await NavigateToScenarioAsync($"rendering/multibyte-character-component/{renderMode}");
        await Expect(Page.Locator(".is-interactive")).ToHaveTextAsync("True");
        await Expect(Page.Locator(".count")).ToHaveTextAsync("0");

        await Page.Locator(".increment").ClickAsync();

        await Expect(Page.Locator(".count")).ToHaveTextAsync("1");
    }
}
