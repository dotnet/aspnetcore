// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

[TestClass]
public sealed class TestRoot
{
    // The configuration is resolved from the environment rather than from TestContext so that it is also
    // available to code that MSTest runs before assembly initialization, such as condition attributes.
    private static readonly Lazy<TestConfiguration> s_configuration = new(TestConfiguration.FromEnvironment);

    public static ServerFactory<TestRoot> Servers { get; private set; } = null!;

    public static TestConfiguration Configuration => s_configuration.Value;

    [AssemblyInitialize]
    public static async Task Init(TestContext context)
    {
        context.WriteLine($"Running Components E2E tests with test configuration '{Configuration}'.");

        Servers = new ServerFactory<TestRoot>();
        await Servers.InitializeAsync();
    }

    [AssemblyCleanup]
    public static Task Cleanup()
    {
        return Servers.DisposeAsync().AsTask();
    }
}
