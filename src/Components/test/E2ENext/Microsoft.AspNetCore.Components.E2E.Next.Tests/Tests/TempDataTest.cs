// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// TempData in static server-side rendering, stored in a cookie (the default) or in the session. The Selenium suite had
/// a class for each provider (<c>TempDataCookieTest</c>, <c>TempDataSessionStorageTest</c>) with the same tests; the
/// provider is a data row here.
/// </summary>
[UITest]
[RequiresStaticRendering]
public partial class TempDataTest : ScenarioTest
{
    private const string TempDataCookieName = ".AspNetCore.Components.TempData";
    private const string SessionCookieName = ".AspNetCore.Session";

    private ILocator Message => Page.Locator("#message");

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [SessionTempData(FromParameter = "useSession")]
    public async Task TempDataCanPersistThroughNavigation(bool useSession)
    {
        await Page.GotoAsync("tempdata");
        await Expect(Message).ToHaveTextAsync("No message");

        await Page.Locator("#set-values-button").ClickAsync();

        await Expect(Message).ToHaveTextAsync("Message");
        await AssertStorageAsync(useSession);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [SessionTempData(FromParameter = "useSession")]
    public async Task TempDataCanPersistThroughDifferentPages(bool useSession)
    {
        await Page.GotoAsync("tempdata");
        await Expect(Message).ToHaveTextAsync("No message");

        await Page.Locator("#set-values-button-diff-page").ClickAsync();

        await Expect(Page.Locator("h1")).ToHaveTextAsync("TempData Read Test");
        await Expect(Message).ToHaveTextAsync("Message");
        await AssertStorageAsync(useSession);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [SessionTempData(FromParameter = "useSession")]
    public async Task TempDataPeekDoesntDelete(bool useSession)
    {
        await Page.GotoAsync("tempdata");
        await Page.Locator("#set-values-button").ClickAsync();
        await Expect(Message).ToHaveTextAsync("Message");

        await Page.Locator("#redirect-button").ClickAsync();

        await Expect(Message).ToHaveTextAsync("No message");
        await Expect(Page.Locator("#peeked-value")).ToHaveTextAsync("Peeked value");
        await AssertStorageAsync(useSession);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [SessionTempData(FromParameter = "useSession")]
    public async Task TempDataKeepAllElements(bool useSession)
    {
        await Page.GotoAsync("tempdata?ValueToKeep=all");
        await Expect(Message).ToHaveTextAsync("No message");
        await Page.Locator("#set-values-button").ClickAsync();
        await Expect(Page.Locator("#kept-value")).ToHaveTextAsync("Kept value");
        await Expect(Message).ToHaveTextAsync("Message");
        var firstLoad = await Page.EvaluateAsync<double>("performance.timeOrigin");

        await Page.Locator("#redirect-button").ClickAsync();

        // Both values stay, so wait for the new document first.
        await Page.WaitForFunctionAsync($"performance.timeOrigin !== {firstLoad}");
        await Expect(Page.Locator("#kept-value")).ToHaveTextAsync("Kept value");
        await Expect(Message).ToHaveTextAsync("Message");
        await AssertStorageAsync(useSession);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [SessionTempData(FromParameter = "useSession")]
    public async Task TempDataKeepOneElement(bool useSession)
    {
        await Page.GotoAsync("tempdata?ValueToKeep=KeptValue");
        await Page.Locator("#set-values-button").ClickAsync();
        await Expect(Page.Locator("#kept-value")).ToHaveTextAsync("Kept value");
        await Expect(Message).ToHaveTextAsync("Message");

        await Page.Locator("#redirect-button").ClickAsync();

        await Expect(Message).ToHaveTextAsync("No message");
        await Expect(Page.Locator("#kept-value")).ToHaveTextAsync("Kept value");
        await AssertStorageAsync(useSession);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [SessionTempData(FromParameter = "useSession")]
    public async Task CanRemoveTheElementWithRemove(bool useSession)
    {
        await Page.GotoAsync("tempdata");
        await Expect(Page.Locator("#peeked-value")).ToHaveTextAsync("No peeked value");
        await Page.Locator("#set-values-button").ClickAsync();
        await Expect(Page.Locator("#peeked-value")).ToHaveTextAsync("Peeked value");
        await Expect(Message).ToHaveTextAsync("Message");

        await Page.Locator("#redirect-button").ClickAsync();
        await Expect(Message).ToHaveTextAsync("No message");
        await Expect(Page.Locator("#peeked-value")).ToHaveTextAsync("Peeked value");

        await Page.Locator("#delete-button").ClickAsync();
        await Expect(Page.Locator("#peeked-value")).ToHaveTextAsync("No peeked value");
        await Expect(Message).ToHaveTextAsync("No message");
        await AssertStorageAsync(useSession);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [SessionTempData(FromParameter = "useSession")]
    public async Task CanCheckIfTempDataContainsKey(bool useSession)
    {
        await Page.GotoAsync("tempdata");
        await Expect(Page.Locator("#contains-peeked-value")).ToHaveTextAsync("False");
        await Expect(Page.Locator("#contains-message")).ToHaveTextAsync("False");

        await Page.Locator("#set-values-button").ClickAsync();
        await Expect(Page.Locator("#contains-peeked-value")).ToHaveTextAsync("True");
        await Expect(Page.Locator("#contains-message")).ToHaveTextAsync("True");

        // The changed value first, so that the unchanged one is read from the new document.
        await Page.Locator("#redirect-button").ClickAsync();
        await Expect(Page.Locator("#contains-message")).ToHaveTextAsync("False");
        await Expect(Page.Locator("#contains-peeked-value")).ToHaveTextAsync("True");
        await AssertStorageAsync(useSession);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [SessionTempData(FromParameter = "useSession")]
    public async Task TempDataPersistWithoutAccessing(bool useSession)
    {
        await Page.GotoAsync("tempdata");
        await Expect(Message).ToHaveTextAsync("No message");

        await Page.Locator("#set-values-not-read").ClickAsync();
        await Page.Locator("#redirect-without-read-button").ClickAsync();

        await Expect(Message).ToHaveTextAsync("Message");
        await AssertStorageAsync(useSession);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [SessionTempData(FromParameter = "useSession")]
    public async Task TempDataPreservesTypedArrays(bool useSession)
    {
        await Page.GotoAsync("tempdata");
        await Expect(Page.Locator("#string-array")).ToHaveTextAsync("Wrong type: null");
        await Expect(Page.Locator("#int-array")).ToHaveTextAsync("Wrong type: null");

        await Page.Locator("#set-values-button").ClickAsync();

        await Expect(Page.Locator("#string-array")).ToHaveTextAsync("a,b,c");
        await Expect(Page.Locator("#int-array")).ToHaveTextAsync("1,2,3");
        await AssertStorageAsync(useSession);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [SessionTempData(FromParameter = "useSession")]
    public async Task SupplyParameterFromTempDataReadsAndSavesValues(bool useSession)
    {
        await Page.GotoAsync("tempdata");
        await Expect(Page.Locator("#supply-parameter-from-tempdata")).ToHaveTextAsync("");

        await Page.Locator("#set-supply-from-tempdata").ClickAsync();

        await Expect(Page.Locator("#supply-parameter-from-tempdata")).ToHaveTextAsync("Supplied from TempData");
        await AssertStorageAsync(useSession);
    }

    // The Selenium test of the session provider checked the cookies after each test.
    private async Task AssertStorageAsync(bool useSession)
    {
        var cookies = (await Context.CookiesAsync()).Select(cookie => cookie.Name).ToArray();
        if (useSession)
        {
            CollectionAssert.Contains(cookies, SessionCookieName);
            CollectionAssert.DoesNotContain(cookies, TempDataCookieName);
        }
        else
        {
            CollectionAssert.DoesNotContain(cookies, SessionCookieName);
        }
    }
}

/// <summary>
/// The cookie TempData provider can't save values that a streaming page writes after the response has started. The page
/// waits on the streaming end lock instead of a delay. (A separate class: the app has one service override, and the
/// TempData tests' session rows need another.)
/// </summary>
[UITest]
[RequiresStaticRendering]
public partial class TempDataStreamingTest : ScenarioTest
{
    protected override Task ConfigureAppAsync(TestOptions options)
    {
        options.App.ConfigureServices(LockedStreamingControl.Register);
        return Task.CompletedTask;
    }

    [TestMethod]
    public async Task StreamingSSR_CookieTempData_DoesNotPersistValuesWrittenAfterFirstFlush()
    {
        // The page writes TempData after the response has started, when the cookie can no longer be set.
        await Page.GotoAsync("streaming-cookie-tempdata-persistence", new() { WaitUntil = WaitUntilState.Commit });
        await Expect(Page.Locator("#streaming-status")).ToBeVisibleAsync();
        await GetServerLock(LockedStreamingControl.End).ReleaseAsync();
        await Expect(Page.Locator("#streaming-complete")).ToBeVisibleAsync();

        await Page.GotoAsync("tempdata");

        await Expect(Page.Locator("#message")).ToHaveTextAsync("No message");
    }
}
