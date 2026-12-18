// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// From the Selenium suite: the WebAssembly benchmarks (Wasm.Performance.TestApp, which BlazorE2E.BenchmarkHost serves) run
// without errors. The test runs each benchmark once; the numbers come from running the app by hand. It doesn't depend on
// the run's configuration, so it runs once.
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
public partial class PerformanceTest : BlazorPageTest<BlazorE2E.BenchmarkHost.Program>
{
    [TestMethod]
    public async Task HasTitle()
    {
        await Page.GotoAsync("/");

        await Expect(Page).ToHaveTitleAsync("E2EPerformance");
    }

    [TestMethod]
    public async Task BenchmarksRunWithoutError()
    {
        await Page.GotoAsync("/");
        await Page.GetByLabel("Verify only").CheckAsync();

        var runAll = Page.Locator("#runAll");
        await runAll.ClickAsync();

        // The run button goes away while the benchmarks run, then it comes back, unless a benchmark fails. The benchmarks
        // take about 12 seconds on the CI agents, 25 on slower machines, and more than a minute when the test's
        // neighbors keep the CPU busy; the test checks for errors, not speed.
        await Expect(runAll).ToBeHiddenAsync();
        await Page.WaitForFunctionAsync(
            "() => getComputedStyle(document.getElementById('runAll')).display !== 'none' || document.querySelector('.benchmark-error') !== null",
            null,
            new() { Timeout = 180_000 });

        await Expect(Page.Locator(".benchmark-error")).ToHaveCountAsync(0);
        await Expect(Page.Locator(".benchmark-idle").First).ToBeAttachedAsync();
    }
}
