// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components.Testing;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Runs the test's app in an environment, on the server and in WebAssembly. Each environment runs in its own app
/// instance.
/// </summary>
/// <remarks>
/// A Blazor Web App tells WebAssembly its own environment. A standalone WebAssembly app takes it from
/// <c>Blazor.start</c> (or from its build), so the option also passes it there.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class ScenarioEnvironmentAttribute(string environmentName) : TestOptionAttribute
{
    public override void Apply(TestOptions options, UITestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.App.EnvironmentName = environmentName;
        if (TestRoot.Configuration.HostingModel is HostingModel.StandaloneWebAssembly)
        {
            options.SetBlazorStartOption("environment", JsonValue.Create(environmentName));
        }
    }
}
