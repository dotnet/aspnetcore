// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace TestApp.E2E.Tests.Tests;

[UITest]
public partial class PageTestBrowserConsoleTests : PageTest
{
    [TestMethod]
    public async Task BrowserConsole_RecordsTheConsoleOfThePage()
    {
        await Page.SetContentAsync("<script>console.log('Hello from the page')</script>");

        await BrowserConsole.WaitForMessageAsync("Hello from the page");
    }
}
