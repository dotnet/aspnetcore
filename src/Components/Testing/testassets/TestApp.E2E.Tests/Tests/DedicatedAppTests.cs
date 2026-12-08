// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;
using TestApp.E2E.Tests.Fixtures;

namespace TestApp.E2E.Tests.Tests;

// What the app logs outside of requests, such as the unobserved task exceptions that the runtime reports when it finalizes
// faulted tasks, belongs to a test only if the app is dedicated to it.
[UITest]
public partial class DedicatedAppTests : BrowserTest
{
    [TestMethod]
    public async Task DedicatedApp_IsOnlyTheTests()
    {
        var shared = await StartServerAsync<App>(TestRoot.Servers);
        var dedicated = await StartServerAsync<App>(TestRoot.Servers, options => options.Dedicated = true);

        Assert.AreNotEqual(shared.Id, dedicated.Id);
        Assert.AreSame(dedicated, await StartServerAsync<App>(TestRoot.Servers, options => options.Dedicated = true));
    }

    [TestMethod]
    public async Task DedicatedApp_UnobservedTaskExceptionsAreTheTests()
    {
        var server = await StartServerAsync<App>(TestRoot.Servers, options => options.Dedicated = true);
        await LeakFaultedTaskAsync(server, "Leaked in a dedicated app");

        await server.CollectGarbageAsync();

        var error = await GetServerLog(server).WaitForErrorAsync("Leaked in a dedicated app");
        Assert.AreEqual("UnobservedTaskException", error.EventId.Name);
        Assert.IsTrue(error.IsFromTest);
    }

    [TestMethod]
    public async Task SharedApp_UnobservedTaskExceptionsAreOnlyInTheAppScope()
    {
        var server = await StartServerAsync<App>(TestRoot.Servers);
        await LeakFaultedTaskAsync(server, "Leaked in a shared app");

        await server.CollectGarbageAsync();

        var error = (await GetServerLog(server, ServerLogScope.App).GetEntriesAsync())
            .Single(entry => entry.Exception?.Contains("Leaked in a shared app", StringComparison.Ordinal) == true);
        Assert.AreEqual("UnobservedTaskException", error.EventId.Name);
        Assert.IsFalse(error.IsFromTest);
        await GetServerLog(server).AssertNoUnexpectedErrorsAsync();
    }

    private async Task LeakFaultedTaskAsync(ServerInstance server, string message)
    {
        var context = await NewContext(new BrowserNewContextOptions().WithServerRouting(server));
        var page = await context.NewPageAsync();
        var response = await page.GotoAsync($"{server.TestUrl}/leak-faulted-task?message={Uri.EscapeDataString(message)}");
        Assert.IsTrue(response!.Ok);
    }
}
