// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The server and the interactive router route the same URL to the same page with the same parameter values, so the tests
// run where the server prerenders the page and the app then becomes interactive. Like the other routing tests, they don't
// run with per-page interactivity for now (see the G7 log).
[UITest]
[RequiresInteractivity]
[RequiresServerSideRendering]
[ExcludesPerPageInteractivity]
public partial class UnifiedRoutingTests : ScenarioTest
{
    [TestMethod]
    [DataRow("routing/parameters/value", "value")]
    // Issue 53262
    [DataRow("routing/parameters/%21%40%23%24%25%5E%26%2A%28%29_%2B-%3D%5B%5D%7B%7D%5C%5C%7C%3B%27%3A%5C%22%3E%3F.%2F", """!@#$%^&*()_+-=[]{}\\|;':\">?./""")]
    // Issue 52808
    [DataRow("routing/parameters/parts%20w%2F%20issue", "parts w/ issue")]
    [DataRow("routing/constraints/5", "5")]
    [DataRow("routing/complex-segment(value)", "value")]
    [DataRow("routing/defaults", "default")]
    [DataRow("routing/optional", "null")]
    [DataRow("routing/catch-all/rest/of/the/path", "rest/of/the/path")]
    [DataRow("routing/constrained-catch-all/a/b", "a/b")]
    public async Task Routing_CanRenderPagesWithParameters_And_TransitionToInteractive(string url, string expectedValue)
    {
        // Legacy Routing_CanRenderPagesWith{Parameters,ConstrainedParameters,ComplexSegments,ParametersWithDefaultValue,
        // OptionalParameters,CatchAllParameters,ConstrainedCatchAllParameters}_And_TransitionToInteractive, without their
        // rows under a path base.
        var parameterValue = Page.Locator("#parameter-value");
        await NavigateToScenarioAsync(url, () => Expect(parameterValue).ToHaveTextAsync(expectedValue));

        await Expect(Page.Locator("#interactive")).ToBeVisibleAsync();
        await Expect(parameterValue).ToHaveTextAsync(expectedValue);
    }
}
