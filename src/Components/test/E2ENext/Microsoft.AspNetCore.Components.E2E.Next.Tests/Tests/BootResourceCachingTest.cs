// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// From the Selenium suite: a hosted WebAssembly app downloads its boot resources on the first visit only, also when it
// loads them itself (loadBootResource). On the next visit, the browser has them: it doesn't ask for them, or the host
// answers 304 Not Modified. The host logs the boot resources that it sends with content (custom-boot-resources.html of
// BlazorE2E.ClassicHost.Client). The test doesn't depend on the run's configuration, so it runs once.
[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
public partial class BootResourceCachingTest : PageTest<BlazorE2E.ClassicHost.Program>
{
    private const string BootResourcesCategory = "BlazorE2E.ClassicHost.BootResources";

    [TestMethod]
    public async Task CachesResourcesAfterFirstLoad()
    {
        await LoadAppAsync();
        await WaitForSentResourceAsync(path => path.Contains("/dotnet.native.", StringComparison.Ordinal) && path.EndsWith(".wasm", StringComparison.Ordinal));
        await WaitForSentResourceAsync(path => path.EndsWith(".js", StringComparison.Ordinal));
        await WaitForSentResourceAsync(path => !path.Contains("/dotnet.native.", StringComparison.Ordinal) && path.EndsWith(".wasm", StringComparison.Ordinal));

        await ServerLog.ClearAsync();
        await Page.GotoAsync("about:blank");
        await LoadAppAsync();

        var sentResources = (await ServerLog.GetEntriesAsync()).Where(IsSentResource).Select(entry => entry.Properties["Path"]);
        Assert.AreEqual("", string.Join(", ", sentResources), "The host sent boot resources with content on the second visit.");
    }

    private async Task LoadAppAsync()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("custom-boot-resources.html");
        await Expect(Page.Locator("#hosted-app")).ToHaveTextAsync("Hello from the app at the root");
    }

    private Task WaitForSentResourceAsync(Func<string, bool> path)
        => ServerLog.WaitForEntryAsync(entry => IsSentResource(entry) && path(entry.Properties["Path"] ?? ""));

    private static bool IsSentResource(ServerLogEntry entry)
        => entry.IsFromTest && entry.Category == BootResourcesCategory;
}
