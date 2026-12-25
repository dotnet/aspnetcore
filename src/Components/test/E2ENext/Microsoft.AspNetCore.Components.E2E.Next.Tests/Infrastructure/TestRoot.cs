// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

[TestClass]
public sealed class TestRoot
{
    // The configuration is resolved from the environment rather than from TestContext so that it is also
    // available to code that MSTest runs before assembly initialization, such as condition attributes.
    private static readonly Lazy<TestConfiguration> s_configuration = new(TestConfiguration.FromEnvironment);

    public static TestConfiguration Configuration => s_configuration.Value;

    [AssemblyInitialize]
    public static void Init(TestContext context)
    {
        // An invalid value fails the run here rather than every test.
        context.WriteLine(
            $"Running Components E2E tests with test configuration '{Configuration}', and unexpected errors as " +
            $"'{UnexpectedErrorsSettings.Severity}' ({UnexpectedErrorsSettings.Variable}).");

        // Assertions wait for what the app does after an action, such as an interactive render, which can take longer
        // than Playwright's default of 5 seconds on a busy machine. 15 seconds is the default of Components.Testing's waits,
        // and what the legacy suite's assertions waited.
        Assertions.SetDefaultExpectTimeout(15_000);
    }
}
