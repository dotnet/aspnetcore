// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Only the server hides the details of .NET exceptions from the browser, unless CircuitOptions.DetailedErrors is on. The
// hosts run in Development, which turns it on, so the test turns it off.
[UITest]
[RequiresCircuit]
[AppConfiguration("DetailedErrors", "false")]
public partial class ServerInteropTestDefaultExceptionsBehavior : ScenarioTest
{
    [TestMethod]
    public async Task DotNetExceptionDetailsAreNotLoggedByDefault()
    {
        await NavigateToScenarioAsync("interop");

        await Page.Locator("#btn-interop").ClickAsync();
        await Expect(Page.Locator("#done-with-interop")).ToBeVisibleAsync();

        await Expect(Page.Locator("[id='AsyncThrowSyncException']")).ToHaveTextAsync(GetExpectedMessage("AsyncThrowSyncException"));
        await Expect(Page.Locator("[id='AsyncThrowAsyncException']")).ToHaveTextAsync(GetExpectedMessage("AsyncThrowAsyncException"));

        static string GetExpectedMessage(string method) =>
            "\"There was an exception invoking '" + method + "' on assembly 'BlazorE2E.Scenarios'. For more details turn on " +
            "detailed exceptions in '" + nameof(CircuitOptions) + "." + nameof(CircuitOptions.DetailedErrors) + "'\"";
    }
}
