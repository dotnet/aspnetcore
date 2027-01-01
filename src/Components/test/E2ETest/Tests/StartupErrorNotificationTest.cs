// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BasicTestApp;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure.ServerFixtures;
using Microsoft.AspNetCore.E2ETesting;
using OpenQA.Selenium;
using Xunit.Abstractions;

namespace Microsoft.AspNetCore.Components.E2ETest.Tests;

public class StartupErrorNotificationTest : ServerTestBase<BlazorWasmTestAppFixture<Program>>
{
    public StartupErrorNotificationTest(
        BrowserFixture browserFixture,
        BlazorWasmTestAppFixture<Program> serverFixture,
        ITestOutputHelper output)
        : base(browserFixture, serverFixture, output)
    {
        _serverFixture.PathBase = ServerPathBase;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DisplaysNotificationForStartupException(bool errorIsAsync)
    {
        var url = $"{ServerPathBase}?error={(errorIsAsync ? "async" : "sync")}";
        
        Navigate(url);
        var errorUiElem = Browser.Exists(By.Id("blazor-error-ui"), TimeSpan.FromSeconds(10));
        Assert.NotNull(errorUiElem);

        Browser.Equal("block", () => errorUiElem.GetCssValue("display"));
        var js = (IJavaScriptExecutor)Browser;
        var expectedError = errorIsAsync ? "This is an asynchronous startup exception" : "This is a synchronous startup exception";
        Browser.True(() => ((string)js.ExecuteScript("return window.blazorStartupError;"))?.Contains(expectedError, StringComparison.Ordinal) == true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StartupWaitsForAfterStartedInitializer(bool initializerFails)
    {
        Navigate($"{ServerPathBase}?test-after-started");
        var js = (IJavaScriptExecutor)Browser;
        Browser.True(() => (bool)js.ExecuteScript("return typeof window.afterStartedTest?.finishInitializer === 'function'"));
        Assert.Equal("pending", js.ExecuteScript("return window.afterStartedTest.state"));

        js.ExecuteScript("window.afterStartedTest.finishInitializer(arguments[0])", initializerFails);

        if (initializerFails)
        {
            Browser.Equal("rejected", () => (string)js.ExecuteScript("return window.afterStartedTest.state"));
            Assert.Equal("Test after-start initializer failure.", js.ExecuteScript("return window.afterStartedTest.error"));
        }
        else
        {
            Browser.Equal("fulfilled", () => (string)js.ExecuteScript("return window.afterStartedTest.state"));
            var counter = Browser.MountTestComponent<CounterComponent>();
            counter.FindElement(By.TagName("button")).Click();
            Browser.Equal("Current count: 1", () => counter.FindElement(By.TagName("p")).Text);
        }
    }
}
