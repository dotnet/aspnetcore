// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[UITest]
[RequiresInteractivity]
public partial class SectionsWithCascadingParametersTest : ScenarioTest
{
    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await NavigateToScenarioAsync("sections/sections-with-cascading-parameters");
    }

    [TestMethod]
    public async Task RenderSectionContent_CascadingParameterForSectionOutletIsDeterminedByMatchingSectionContent()
    {
        // Doesn't matter if SectionOutlet is rendered before or after SectionContent
        await Page.Locator("#render-section-outlet").ClickAsync();
        await Page.Locator("#render-second-section-content").ClickAsync();

        await Expect(Page.Locator("#text-component")).ToHaveTextAsync("Second Section with additional text for second section");
    }

    [TestMethod]
    public async Task ChangeCascadingValueForSectionContent_CascadingValueForSectionOutletIsDeterminedByMatchingSectionContent()
    {
        await Page.Locator("#render-first-section-content").ClickAsync();
        await Page.Locator("#render-section-outlet").ClickAsync();

        await Page.Locator("#change-cascading-value").ClickAsync();

        await Expect(Page.Locator("#text-component")).ToHaveTextAsync("First Section with additional text for second section");
    }

    [TestMethod]
    public async Task RenderTwoSectionContentsWithSameId_CascadingParameterForSectionOutletIsDeterminedByLastRenderedSectionContent()
    {
        await Page.Locator("#render-second-section-content").ClickAsync();
        await Page.Locator("#render-first-section-content").ClickAsync();
        await Page.Locator("#render-section-outlet").ClickAsync();

        await Expect(Page.Locator("#text-component")).ToHaveTextAsync("First Section with additional text for first section");
    }

    [TestMethod]
    public async Task SecondSectionContentIdChanged_CascadingParameterForSectionOutletIsDeterminedByFirstSectionContent()
    {
        await Page.Locator("#render-section-outlet").ClickAsync();
        await Page.Locator("#render-first-section-content").ClickAsync();
        await Page.Locator("#render-second-section-content").ClickAsync();

        await Page.Locator("#change-second-section-content-id").ClickAsync();

        await Expect(Page.Locator("#text-component")).ToHaveTextAsync("First Section with additional text for first section");
    }

    [TestMethod]
    public async Task SecondSectionContentDisposed_CascadingParameterForSectionOutletIsDeterminedByFirstSectionContent()
    {
        await Page.Locator("#render-first-section-content").ClickAsync();
        await Page.Locator("#render-second-section-content").ClickAsync();
        await Page.Locator("#render-section-outlet").ClickAsync();

        await Page.Locator("#dispose-second-section-content").ClickAsync();

        await Expect(Page.Locator("#text-component")).ToHaveTextAsync("First Section with additional text for first section");
    }

    [TestMethod]
    public async Task FirstSectionContentDisposedThenRenderSecondSectionContent_CascadingParameterForSectionOutletIsDeterminedBySecondSectionContent()
    {
        await Page.Locator("#render-section-outlet").ClickAsync();
        await Page.Locator("#render-first-section-content").ClickAsync();

        await Page.Locator("#dispose-first-section-content").ClickAsync();
        await Page.Locator("#render-second-section-content").ClickAsync();

        await Expect(Page.Locator("#text-component")).ToHaveTextAsync("Second Section with additional text for second section");
    }

    [TestMethod]
    public async Task SectionOutletIdChanged_CascadingParameterForSectionOutletIsDeterminedByMatchingSectionContent()
    {
        await Page.Locator("#render-section-outlet").ClickAsync();
        await Page.Locator("#render-first-section-content").ClickAsync();
        await Page.Locator("#change-second-section-content-id").ClickAsync();
        await Page.Locator("#render-second-section-content").ClickAsync();

        await Page.Locator("#change-section-outlet-id").ClickAsync();

        await Expect(Page.Locator("#text-component")).ToHaveTextAsync("Second Section with additional text for second section");
    }
}
