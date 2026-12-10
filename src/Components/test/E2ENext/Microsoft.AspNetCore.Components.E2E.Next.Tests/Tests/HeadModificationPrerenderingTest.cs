// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The server prerenders HeadOutlet and the page, and then they become interactive. With per-page interactivity, the host
// renders HeadOutlet statically, so only a prerendered page title reaches it.
[UITest]
[RequiresServerSideRendering]
[RequiresGlobalInteractivity]
public partial class HeadModificationPrerenderingTest : ScenarioTest
{
    private const string SvgTitle = "This element is used to test that PageTitle prerendering doesn't interfere with non-head title elements.";

    [TestMethod]
    public async Task CanModifyHeadDuringAndAfterPrerendering()
    {
        var headTitles = Page.Locator("head > title");
        var description = Page.Locator("head > #meta-description");

        await NavigateToScenarioAsync("head/head-modification", async () =>
        {
            // Check that page metadata was rendered correctly
            await Expect(Page).ToHaveTitleAsync("Title 1");
            await Expect(description).ToHaveCountAsync(1);

            // A title element outside the head, in the document before Blazor starts, like a static part of the host page
            await Page.EvaluateAsync(
                """
                title => document.body.insertAdjacentHTML('beforeend',
                    `<svg id="svg-for-title-prerendering-test" viewBox="0 0 20 10" style="width: 1px; height: 1px;"><rect x="11" y="1" width="8" height="8"><title>${title}</title></rect></svg>`)
                """,
                SvgTitle);
        });

        // Once interactive, HeadOutlet takes the host page's title as its default title and removes it, so the page's
        // title is the only one left in the head. Check that page metadata has not changed. (Playwright's text
        // assertions ignore the content of the head, so the test reads the document's title.)
        await Expect(headTitles).ToHaveCountAsync(1);
        await Expect(Page).ToHaveTitleAsync("Title 1");
        await Expect(description).ToHaveCountAsync(1);

        // Check that unrelated <title> elements were left alone
        await Expect(Page.Locator("#svg-for-title-prerendering-test title")).ToHaveTextAsync(SvgTitle);

        await Page.Locator("#title-text-1").ChangeValueAsync("Updated title 1");
        await Page.Locator("#description-text-1").ChangeValueAsync("Updated description 1");

        // Check that head metadata can be changed after prerendering.
        await Expect(Page).ToHaveTitleAsync("Updated title 1");
        await Expect(description).ToHaveAttributeAsync("content", "Updated description 1");
    }
}
