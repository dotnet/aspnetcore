// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[TestClass]
[RequiresInteractivity]
public partial class SectionsTest : ScenarioTest
{
    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await NavigateToScenarioAsync("sections");
        await Expect(Page.Locator("h1")).ToHaveTextAsync("Sections");
    }

    // Invalid combinations of section outlets and contents throw while rendering. The exception is unhandled, so the
    // app logs it to the browser console. When the page runs on the server, the exception also ends the circuit, which
    // logs it and the errors of the renders that were still queued. Depending on timing, a call that the page makes
    // while the circuit ends reaches the server afterwards, which answers "Circuit has been shut down due to error."
    [TestMethod]
    [AllowErrors("Unhandled exception in circuit")]
    [AllowErrors("Circuit has been shut down due to error.")]
    [DataRow("section-outlet-same-id", "There is already a subscriber to the content with the given section ID 'System.Object'")]
    [DataRow("section-outlet-same-name", "There is already a subscriber to the content with the given section ID 'test1'")]
    [DataRow("section-outlet-equal-name-id", "There is already a subscriber to the content with the given section ID 'test2'")]
    [DataRow("section-outlet-with-name-id", $"{nameof(SectionOutlet)} requires that '{nameof(SectionOutlet.SectionName)}' and '{nameof(SectionOutlet.SectionId)}' cannot both have non-null values.")]
    [DataRow("section-outlet-without-name-id", $"{nameof(SectionOutlet)} requires a non-null value either for '{nameof(SectionOutlet.SectionName)}' or '{nameof(SectionOutlet.SectionId)}'.")]
    [DataRow("section-content-with-name-id", $"{nameof(SectionContent)} requires that '{nameof(SectionContent.SectionName)}' and '{nameof(SectionContent.SectionId)}' cannot both have non-null values.")]
    [DataRow("section-content-without-name-id", $"{nameof(SectionContent)} requires a non-null value either for '{nameof(SectionContent.SectionName)}' or '{nameof(SectionContent.SectionId)}'.")]
    public async Task InvalidSectionsThrow(string buttonId, string expectedError)
    {
        await Page.Locator($"#{buttonId}").ClickAsync();

        await BrowserConsole.WaitForErrorAsync(expectedError);
    }

    [TestMethod]
    public async Task NoExistingSectionContents_SectionOutletsRenderNothing()
    {
        await Expect(Page.Locator("#counter")).ToHaveCountAsync(0);
        await Expect(Page.Locator("#text")).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task RenderSectionContentWithSectionId_MatchingSectionOutletRendersContentSuccessfully()
    {
        await Page.Locator("#counter-render-section-content").ClickAsync();

        var counter = Page.Locator("#counter");
        await Expect(counter).ToHaveTextAsync("0");

        await Page.Locator("#increment-button").ClickAsync();

        await Expect(counter).ToHaveTextAsync("1");
    }

    [TestMethod]
    public async Task RenderSectionContentWithSectionName_MatchingSectionOutletRendersContentSuccessfully()
    {
        await Page.Locator("#section-content-with-name").ClickAsync();

        await Expect(Page.Locator("#test6")).ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task SectionContentWithSectionNameGetsDisposed_OldSectionOutletNoLongerRendersContent()
    {
        await Page.Locator("#section-content-with-name").ClickAsync();
        await Expect(Page.Locator("#test6")).ToBeVisibleAsync();

        await Page.Locator("#section-content-with-name-dispose").ClickAsync();

        await Expect(Page.Locator("#test6")).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task SectionOutletWithSectionNameGetsDisposed_ContentDisappears()
    {
        // Render Counter and change its id so the content is rendered in second SectionOutlet
        await Page.Locator("#counter-render-section-content").ClickAsync();
        await Page.Locator("#counter-change-section-content-id").ClickAsync();
        await Expect(Page.Locator("#counter")).ToBeVisibleAsync();

        await Page.Locator("#second-section-outlet-dispose").ClickAsync();

        await Expect(Page.Locator("#counter")).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task RenderTwoSectionContentsWithSameSectionId_LastRenderedOverridesSectionOutletContent()
    {
        await Page.Locator("#counter-render-section-content").ClickAsync();
        await Expect(Page.Locator("#counter")).ToBeVisibleAsync();

        await Page.Locator("#text-render-section-content").ClickAsync();

        await Expect(Page.Locator("#text")).ToBeVisibleAsync();
        await Expect(Page.Locator("#counter")).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task SecondSectionContentGetsDisposed_SectionOutletRendersFirstSectionContent()
    {
        // Render Counter and TextComponent SectionContents with same Name
        // TextComponent SectionContent overrides Counter SectionContent
        await Page.Locator("#counter-render-section-content").ClickAsync();
        await Page.Locator("#text-render-section-content").ClickAsync();

        await Page.Locator("#text-dispose-section-content").ClickAsync();

        await Expect(Page.Locator("#counter")).ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task BothSectionContentsGetDisposed_SectionOutletsRenderNothing()
    {
        await Page.Locator("#counter-render-section-content").ClickAsync();
        await Page.Locator("#text-render-section-content").ClickAsync();

        await Page.Locator("#counter-dispose-section-content").ClickAsync();
        await Page.Locator("#text-dispose-section-content").ClickAsync();

        await Expect(Page.Locator("#counter")).ToHaveCountAsync(0);
        await Expect(Page.Locator("#text")).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task SectionContentSectionIdChanges_MatchingSectionOutletWithSectionNameRendersContent()
    {
        // Render Counter and TextComponent SectionContents with same Name
        // TextComponent SectionContent overrides Counter SectionContent
        await Page.Locator("#counter-render-section-content").ClickAsync();
        await Page.Locator("#text-render-section-content").ClickAsync();

        await Page.Locator("#counter-change-section-content-id").ClickAsync();

        await Expect(Page.Locator("#counter")).ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task SectionContentIdChangesToNonExisting_NoMatchingSectionOutletResultingNoRendering()
    {
        // Render Counter and TextComponent SectionContents with same Name
        // TextComponent SectionContent overrides Counter SectionContent
        await Page.Locator("#counter-render-section-content").ClickAsync();
        await Page.Locator("#text-render-section-content").ClickAsync();

        await Page.Locator("#counter-change-section-content-id-nonexisting").ClickAsync();

        await Expect(Page.Locator("#counter")).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task SectionContentSectionNameChanges_MatchingSectionOutletWithSectionIdRendersContent()
    {
        await Page.Locator("#section-content-with-name").ClickAsync();

        await Page.Locator("#counter-render-section-content").ClickAsync();
        await Page.Locator("#counter-change-section-content-id").ClickAsync();

        // Counter Component Content overrides second SectionContent
        await Expect(Page.Locator("#test6")).ToHaveCountAsync(0);
        await Expect(Page.Locator("#counter")).ToBeVisibleAsync();

        await Page.Locator("#section-content-with-name-change-name").ClickAsync();

        await Expect(Page.Locator("#test6")).ToBeVisibleAsync();
        await Expect(Page.Locator("#counter")).ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task SectionOutletGetsDisposed_NoContentsRendered()
    {
        // Render Counter and TextComponent SectionContents with same Name
        await Page.Locator("#counter-render-section-content").ClickAsync();
        await Page.Locator("#text-render-section-content").ClickAsync();

        // TextComponent SectionContent overrides Counter SectionContent
        await Expect(Page.Locator("#text")).ToBeVisibleAsync();

        await Page.Locator("#section-outlet-dispose").ClickAsync();

        await Expect(Page.Locator("#counter")).ToHaveCountAsync(0);
        await Expect(Page.Locator("#text")).ToHaveCountAsync(0);
    }
}
