// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;
using TestApp.E2E.Tests.Fixtures;

namespace TestApp.E2E.Tests.Tests;

[UITest]
public partial class FormFieldTests : BrowserTest
{
    private IPage _page = null!;

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        var server = await StartServerAsync<App>(TestRoot.Servers);
        var context = await NewContext(new BrowserNewContextOptions().WithServerRouting(server));
        _page = await context.NewPageAsync();
        await _page.GotoAndWaitForBlazorReadyAsync($"{server.TestUrl}/bound-fields");
    }

    // A text field fires change only when it loses the focus, while filling a date field fires change already.
    [TestMethod]
    [DataRow("name", "Ada")]
    [DataRow("date", "2000-01-02")]
    public async Task ChangeValueAsync_CommitsTheValueWithOneChangeEvent(string id, string value)
    {
        var events = await _page.RunAndWaitForBlazorEventsAsync(() => _page.Locator($"#{id}").ChangeValueAsync(value));

        CollectionAssert.AreEqual(new[] { "change" }, events.ToArray());
        await Expect(_page.Locator($"#{id}-value")).ToHaveTextAsync(value);
    }
}
