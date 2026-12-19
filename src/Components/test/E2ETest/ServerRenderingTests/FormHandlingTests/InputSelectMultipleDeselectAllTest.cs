// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Components.TestServer.RazorComponents;
using Microsoft.AspNetCore.Components.E2ETest;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure.ServerFixtures;
using Microsoft.AspNetCore.E2ETesting;
using OpenQA.Selenium;
using OpenQA.Selenium.Support.UI;
using TestServer;
using Xunit.Abstractions;

namespace Microsoft.AspNetCore.Components.E2ETests.ServerRenderingTests.FormHandlingTests;

public class InputSelectMultipleDeselectAllTest : ServerTestBase<BasicTestAppServerSiteFixture<RazorComponentEndpointsNoInteractivityStartup<App>>>
{
    public InputSelectMultipleDeselectAllTest(
        BrowserFixture browserFixture,
        BasicTestAppServerSiteFixture<RazorComponentEndpointsNoInteractivityStartup<App>> serverFixture,
        ITestOutputHelper output)
        : base(browserFixture, serverFixture, output)
    {
    }

    public override Task InitializeAsync()
        => InitializeAsync(BrowserFixture.StreamingContext);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InputSelectMultiple_EditForm_DeselectingAll_Ssr_DeserializesAsEmptyArray(bool enhance)
    {
        Navigate($"{ServerPathBase}/forms/input-select-multiple-deselect-all?enhance={enhance}");

        var citiesSelect = new SelectElement(Browser.FindElement(By.Id("cities")));
        Browser.True(() => citiesSelect.IsMultiple);
        Browser.Equal(4, () => citiesSelect.Options.Count);

        // In static SSR, InputSelect emits a single `value` attribute on the
        // <select> which doesn't preselect <option> elements, so the initial
        // selection must be driven through the DOM.
        citiesSelect.SelectByText("San Francisco");
        citiesSelect.SelectByText("Tokyo");
        Browser.Equal(2, () => citiesSelect.AllSelectedOptions.Count);

        Browser.FindElement(By.Id("send")).Click();
        Browser.Equal("Submitted. Length: 2", () => Browser.FindElement(By.Id("result")).Text);

        citiesSelect = new SelectElement(Browser.FindElement(By.Id("cities")));
        citiesSelect.DeselectAll();
        Browser.Equal(0, () => citiesSelect.AllSelectedOptions.Count);

        Browser.FindElement(By.Id("send")).Click();

        Browser.Equal("Submitted. Length: 0", () => Browser.FindElement(By.Id("result")).Text);
        Browser.Equal("Submitted. IsNull: False", () => Browser.FindElement(By.Id("result-null")).Text);
    }
}
