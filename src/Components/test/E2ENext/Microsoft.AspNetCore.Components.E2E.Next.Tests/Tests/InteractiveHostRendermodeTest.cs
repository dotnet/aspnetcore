// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// A component sees its assigned render mode, and whether it's interactive, before and after Blazor starts.
[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
public partial class InteractiveHostRendermodeTest : ScenarioTest
{
    [TestMethod]
    [DataRow("server")]
    [DataRow("webassembly")]
    [DataRow("auto")]
    [DataRow("static")]
    public async Task EmbeddingServerAppInsideIframe_Works(string renderMode)
    {
        // The legacy test started Blazor manually; here the server-rendered HTML is checked while the Blazor script is held.
        var hostRenderMode = Page.Locator("#host-render-mode");
        var isInteractive = Page.Locator("#platform-is-interactive");
        await NavigateToScenarioAsync($"mixed-render-modes/component-platform?ComponentRenderMode={renderMode}", async () =>
        {
            await Expect(hostRenderMode).ToHaveTextAsync(renderMode);
            await Expect(isInteractive).ToHaveTextAsync("False");
        });

        await Expect(isInteractive).ToHaveTextAsync(renderMode == "static" ? "False" : "True");
        await Expect(hostRenderMode).ToHaveTextAsync(renderMode == "auto" ? new Regex("^(server|webassembly|auto)$") : new Regex($"^{renderMode}$"));
    }
}
