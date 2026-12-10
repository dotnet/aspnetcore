// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[UITest]
[RequiresGlobalInteractivity]
public partial class HeadModificationTest : ScenarioTest
{
    // The title of the host page, which HeadOutlet shows when no page title is attached.
    private const string DefaultTitle = "Blazor E2E scenarios";

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await NavigateToScenarioAsync("head/head-modification");
    }

    [TestMethod]
    public async Task HeadContentsAreAppended()
    {
        // Wait until the head has been dynamically modified
        await Expect(Page.Locator("head > #meta-description")).ToHaveCountAsync(1);

        // Ensure that the static head contents are untouched.
        await Expect(Page.Locator("head > base")).ToHaveCountAsync(1);
    }

    [TestMethod]
    public async Task MostRecentlyAttachedPageTitleTakesPriority()
    {
        await Expect(Page).ToHaveTitleAsync("Title 1");

        var titleCheckbox2 = Page.Locator("#title-checkbox-2");
        await titleCheckbox2.ClickAsync();

        // The recently attached PageTitle takes priority
        await Expect(Page).ToHaveTitleAsync("Title 2");

        // Changing the content of a PageTitle that is not recently attached takes no effect. The wait includes the
        // render of the change, which would have updated the title.
        await Page.RunAndWaitForBlazorEventsAsync(
            () => Page.Locator("#title-text-1").ChangeValueAsync("Updated title 1"));
        await Expect(Page).ToHaveTitleAsync("Title 2");

        await titleCheckbox2.ClickAsync();

        // Disposing the most recently attached PageTitle causes the previous one to take effect
        await Expect(Page).ToHaveTitleAsync("Updated title 1");
    }

    [TestMethod]
    public async Task MostRecentlyAttachedHeadContentTakesPriority()
    {
        var description = Page.Locator("#meta-description");
        await Expect(description).ToHaveAttributeAsync("content", "Description 1");

        var descriptionCheckbox2 = Page.Locator("#description-checkbox-2");
        await descriptionCheckbox2.ClickAsync();

        // The recently attached HeadContent takes priority
        await Expect(description).ToHaveAttributeAsync("content", "Description 2");

        // Changing the content of a HeadContent that is not recently attached takes no effect
        await Page.RunAndWaitForBlazorEventsAsync(
            () => Page.Locator("#description-text-1").ChangeValueAsync("Updated description 1"));
        await Expect(description).ToHaveAttributeAsync("content", "Description 2");

        await descriptionCheckbox2.ClickAsync();

        // Disposing the most recently attached HeadContent causes the previous one to take effect
        await Expect(description).ToHaveAttributeAsync("content", "Updated description 1");
    }

    [TestMethod]
    public async Task CanFallBackToDefaultTitle()
    {
        await Expect(Page).ToHaveTitleAsync("Title 1");

        await Page.Locator("#title-checkbox-1").ClickAsync();

        await Expect(Page).ToHaveTitleAsync(DefaultTitle);
    }

    [TestMethod]
    public async Task HeadContentGetsAppendedToEndOfHead()
    {
        // The <meta id="meta-description"> element is the last element in the <head>. It compares elements rather than
        // nodes: the standalone and WebView apps append HeadOutlet's content to the head ("head::after"), but the Blazor
        // Web App renders it where App.razor puts HeadOutlet, followed by whitespace. With Auto, the WebAssembly runtime
        // also appends prefetch links to the head while it downloads in the background, which don't count.
        await Page.WaitForFunctionAsync(
            """
            () => Array.from(document.head.children)
                .filter(element => !(element.localName === 'link' && element.rel === 'prefetch'))
                .at(-1) === document.getElementById('meta-description')
            """);
    }
}
