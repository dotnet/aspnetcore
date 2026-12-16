// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.Scenarios.Sections;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[TestClass]
[RequiresInteractivity]
// The section content throws on purpose, and error boundaries log the exceptions that they catch: to the browser console,
// or with WebView, to the app's log.
[AllowErrors(ComponentThatThrowsException.ExceptionMessage)]
public partial class SectionsWithErrorBoundaryTest : ScenarioTest
{
    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await NavigateToScenarioAsync("sections/sections-with-error-boundary");
    }

    [TestMethod]
    public async Task RenderSectionContent_ErrorBoundaryForSectionOutletContentIsDeterminedByMatchingSectionContent()
    {
        // Doesn't matter if SectionOutlet is rendered before or after SectionContent
        await Page.Locator("#render-section-outlet").ClickAsync();
        await Page.Locator("#render-second-section-content").ClickAsync();

        await Page.Locator("#error-button").ClickAsync();

        await Expect(Page.Locator("#error-content")).ToHaveTextAsync("Sorry!");
    }

    [TestMethod]
    public async Task RenderTwoSectionContentsWithSameId_ErrorBoundaryForSectionOutletIsDeterminedByLastRenderedSectionContent()
    {
        // show that after second sc error thrown then first is now rendered and is functional
        await Page.Locator("#render-second-section-content").ClickAsync();
        await Page.Locator("#render-first-section-content").ClickAsync();
        await Page.Locator("#render-section-outlet").ClickAsync();

        await Page.Locator("#error-button").ClickAsync();

        await Expect(Page.Locator(".blazor-error-boundary")).ToHaveCountAsync(1);
    }

    [TestMethod]
    public async Task SecondSectionContentIdChanged_ErrorBoundaryForSectionOutletIsDeterminedByFirstSectionContent()
    {
        await Page.Locator("#render-second-section-content").ClickAsync();
        await Page.Locator("#render-first-section-content").ClickAsync();
        await Page.Locator("#render-section-outlet").ClickAsync();

        await Page.Locator("#error-button").ClickAsync();

        await Expect(Page.Locator(".blazor-error-boundary")).ToHaveCountAsync(1);
    }

    // The error button belongs to the second section content until Blazor has rendered the disposal, so the test waits for
    // it before clicking the button.
    [TestMethod]
    public async Task SecondSectionContentDisposed_ErrorBoundaryForSectionOutletIsDeterminedByFirstSectionContent()
    {
        await Page.Locator("#render-first-section-content").ClickAsync();
        await Page.Locator("#render-second-section-content").ClickAsync();
        await Page.Locator("#render-section-outlet").ClickAsync();

        await Page.RunAndWaitForBlazorEventsAsync(() => Page.Locator("#dispose-second-section-content").ClickAsync());
        await Page.Locator("#error-button").ClickAsync();

        await Expect(Page.Locator(".blazor-error-boundary")).ToHaveCountAsync(1);
    }

    [TestMethod]
    public async Task FirstSectionContentDisposedThenRenderSecondSectionContent_ErrorBoundaryForSectionOutletIsDeterminedBySecondSectionContent()
    {
        await Page.Locator("#render-section-outlet").ClickAsync();
        await Page.Locator("#render-first-section-content").ClickAsync();

        await Page.Locator("#dispose-first-section-content").ClickAsync();
        await Page.Locator("#render-second-section-content").ClickAsync();
        await Page.Locator("#error-button").ClickAsync();

        await Expect(Page.Locator("#error-content")).ToHaveTextAsync("Sorry!");
    }

    // The error button belongs to the first section content until Blazor has rendered the outlet's new ID.
    [TestMethod]
    public async Task SectionOutletIdChanged_ErrorBoundaryForSectionOutletIsDeterminedByMatchingSectionContent()
    {
        await Page.Locator("#render-section-outlet").ClickAsync();
        await Page.Locator("#render-first-section-content").ClickAsync();
        await Page.Locator("#change-second-section-content-id").ClickAsync();
        await Page.Locator("#render-second-section-content").ClickAsync();

        await Page.RunAndWaitForBlazorEventsAsync(() => Page.Locator("#change-section-outlet-id").ClickAsync());
        await Page.Locator("#error-button").ClickAsync();

        await Expect(Page.Locator("#error-content")).ToHaveTextAsync("Sorry!");
    }
}
