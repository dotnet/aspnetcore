// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[UITest]
[RequiresInteractivity]
public partial class EventCallbackTest : ScenarioTest
{
    [TestMethod]
    [DataRow("capturing_lambda")]
    [DataRow("unbound_lambda")]
    [DataRow("unbound_lambda_nested")]
    [DataRow("unbound_lambda_strongly_typed")]
    [DataRow("unbound_lambda_child_content")]
    [DataRow("unbound_lambda_bind_to_component")]
    public async Task EventCallback_RerendersOuterComponent(string @case)
    {
        await NavigateToScenarioAsync("events/event-callback-cases");
        var count = Page.Locator("#render_count");
        await Expect(count).ToHaveTextAsync("Render Count: 1");

        await Page.Locator($"#{@case} button").ClickAsync();
        await Expect(count).ToHaveTextAsync("Render Count: 2");
    }
}
