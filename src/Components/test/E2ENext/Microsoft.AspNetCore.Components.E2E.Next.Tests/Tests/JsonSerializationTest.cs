// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The cases matter most for trimmed WebAssembly apps, but they run wherever the page renders, including statically on the
// server.
[UITest]
public partial class JsonSerializationTest : ScenarioTest
{
    [TestMethod]
    public async Task JsonSerializationCasesWork()
    {
        await NavigateToScenarioAsync("interop/json-serialization-cases");

        await Expect(Page.Locator("#deserialized-name")).ToHaveTextAsync("Lord Smythe");
        await Expect(Page.Locator("#deserialized-age")).ToHaveTextAsync("68");
        await Expect(Page.Locator("#deserialized-mood")).ToHaveTextAsync("Vexed");
    }
}
