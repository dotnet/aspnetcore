// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// Persisted circuit state expires right away, including the state that the client holds after a pause, so resuming
/// fails and the page reloads.
/// </summary>
[TestClass]
[RequiresCircuit]
// The resume steps wait for the end of the pause and for the circuit's eviction through the server log (see
// CircuitResumeExtensions).
[ServerLogLevel(CircuitResumeExtensions.CircuitHostCategory, LogLevel.Debug)]
[RequiresPrerendering]
[AppConfiguration("CircuitOptions:PersistedCircuitInMemoryRetentionPeriod", "00:00:00")]
[AppConfiguration("CircuitOptions:PersistedCircuitDistributedRetentionPeriod", "00:00:00")]
[DependsOnConfiguration(ConfigurationDimensions.Interactivity | ConfigurationDimensions.AutoRenderMode)]
public partial class ServerResumeWithExpiredStateTest : ScenarioTest
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ReloadsPage_AfterClientPause_WithExpiredState(bool useCustomReconnectionUI)
    {
        await NavigateToScenarioAsync(CircuitResumeExtensions.DisconnectionScenario(useCustomReconnectionUI));
        var nonPersistedCount = Page.Locator("#non-persisted-counter");
        await Expect(nonPersistedCount).ToHaveTextAsync("5");
        await Page.Locator("#increment-non-persisted-counter").ClickAsync();
        await Expect(nonPersistedCount).ToHaveTextAsync("6");

        var resumeButton = await Page.PauseAsync(ServerLog);

        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => resumeButton.ClickAsync());
        Assert.AreEqual(BlazorNavigationKind.FullPageLoad, navigation.Kind);
        await Expect(nonPersistedCount).ToHaveTextAsync("5");
    }
}
