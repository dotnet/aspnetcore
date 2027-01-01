// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: DoNotParallelize]

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Fixtures;

// Owns the ServerFactory that starts the apps for the whole test run. Test classes derive from BrowserTest, which
// manages Playwright and the browser.
[TestClass]
public static class TestRoot
{
    public static ServerFactory<E2ETestAssembly> Servers { get; private set; } = null!;

    [AssemblyInitialize]
    public static async Task Init(TestContext _)
    {
        Servers = new ServerFactory<E2ETestAssembly>();
        await Servers.InitializeAsync();
    }

    [AssemblyCleanup]
    public static Task Cleanup() => Servers.DisposeAsync().AsTask();
}
