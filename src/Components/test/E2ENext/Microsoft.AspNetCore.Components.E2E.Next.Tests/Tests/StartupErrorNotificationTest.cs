// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.Scenarios.ErrorNotification;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The WebAssembly hosts make the app's Main throw when the page asks for it (StartupErrors), so the app never starts and
// the page never becomes ready. The hosts render the error UI statically, so it exists although Blazor renders nothing.
[TestClass]
[RequiresWebAssembly]
[DependsOnConfiguration(ConfigurationDimensions.All)]
public partial class StartupErrorNotificationTest : ScenarioTest
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task DisplaysNotificationForStartupException(bool errorIsAsync)
    {
        await Page.GotoAsync($"error-notification/error?{StartupErrors.QueryParameter}={(errorIsAsync ? "async" : "sync")}");

        await Expect(Page.Locator("#blazor-error-ui")).ToHaveCSSAsync("display", "block");
        await BrowserConsole.WaitForErrorAsync(errorIsAsync ? StartupErrors.AsyncExceptionMessage : StartupErrors.SyncExceptionMessage);
    }
}
