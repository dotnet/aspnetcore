// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The legacy test ran only on the server, but canceling a JavaScript call and ignoring its late completion is the same
// JSRuntime code for every renderer, so it runs in every interactive configuration.
[UITest]
[RequiresInteractivity]
public partial class ServerInteropTestJsInvocationsTimeoutsBehavior : ScenarioTest
{
    [TestMethod]
    public async Task LongRunningJavaScriptFunctionsResultInCancellationAndWorkingAppAfterFunctionCompletion()
    {
        await NavigateToScenarioAsync("interop/long-running-interop");

        // The component cancels the call after a second. The JavaScript function doesn't complete until the test says so,
        // so the cancellation is what ends the call.
        await Page.Locator("#btn-interop").ClickAsync();
        await Expect(Page.Locator("#done-with-interop")).ToBeVisibleAsync();
        await Expect(Page.Locator("#task-was-cancelled")).ToBeVisibleAsync();

        // Now the JavaScript function completes, after .NET stopped waiting for it. The page sends the completion before
        // it dispatches the next click, and the app handles them in that order.
        await Page.Locator("#complete-js-call").ClickAsync();

        await Page.Locator("#circuit-functional").ClickAsync();
        await Expect(Page.Locator("#done-circuit-functional")).ToBeVisibleAsync();
    }
}
