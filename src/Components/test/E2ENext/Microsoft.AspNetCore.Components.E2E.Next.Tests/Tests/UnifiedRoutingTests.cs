// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The server and the interactive router route the same URL to the same page with the same parameter values, so the tests
// run where the server prerenders the page and the app then becomes interactive. Like RoutingTest, they don't run with
// per-page interactivity for now.
[TestClass]
[RequiresInteractivity]
[RequiresServerSideRendering]
[ExcludesPerPageInteractivity]
[DependsOnConfiguration(ConfigurationDimensions.WebAssemblyHosting)]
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
    // Routes with an encoded first segment, and encoded parameter values.
    [DataRow("%F0%9F%99%82/routing/parameters/http%3A%2F%2Fwww.example.com%2Flogin%2Fcallback", "http://www.example.com/login/callback")]
    [DataRow("%F0%9F%99%82/routing/parameters/http%3A%2F%2Fwww.example.com%2520login%2520callback", "http://www.example.com%20login%20callback")]
    [DataRow("%F0%9F%99%82/routing/constraints/http%3A%2F%2Fwww.example.com%2Flogin%2Fcallback", "http://www.example.com/login/callback")]
    [DataRow("%F0%9F%99%82/routing/%F0%9F%99%82complex-segment(http%3A%2F%2Fwww.example.com%2Flogin%2Fcallback)", "http://www.example.com/login/callback")]
    [DataRow("%F0%9F%99%82/routing/catch-all/http%3A%2F%2Fwww.example.com%2Flogin%2Fcallback/another", "http://www.example.com/login/callback/another")]
    [DataRow("%F0%9F%99%82/routing/constrained-catch-all/http%3A%2F%2Fwww.example.com%2Flogin%2Fcallback/another", "http://www.example.com/login/callback/another")]
    public async Task Routing_CanRenderPagesWithParameters_And_TransitionToInteractive(string url, string expectedValue)
    {
        // The Selenium tests Routing_CanRenderPagesWith{Parameters,ConstrainedParameters,ComplexSegments,
        // ParametersWithDefaultValue,OptionalParameters,CatchAllParameters,ConstrainedCatchAllParameters}_And_TransitionToInteractive.
        var parameterValue = Page.Locator("#parameter-value");
        await NavigateToScenarioAsync(url, () => Expect(parameterValue).ToHaveTextAsync(expectedValue));

        await Expect(Page.Locator("#interactive")).ToBeVisibleAsync();
        await Expect(parameterValue).ToHaveTextAsync(expectedValue);
    }
}
