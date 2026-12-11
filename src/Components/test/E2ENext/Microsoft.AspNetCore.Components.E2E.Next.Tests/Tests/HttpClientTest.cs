// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// HttpClient on WebAssembly calls an API on another origin with the browser's fetch, through CORS: methods, bodies,
/// headers, JSON, bytes, and cookies with credentials (the Selenium suite's HttpClientTest and BinaryHttpClientTest).
/// </summary>
[TestClass]
[RequiresWebAssembly]
public partial class HttpClientTest : ApiOriginScenarioTest
{
    [TestMethod]
    public async Task CanPerformGetRequest()
    {
        await SendRequestAsync("GET", "api/person");

        await Expect(Page.Locator("#response-status")).ToHaveTextAsync("OK");
        await Expect(Page.Locator("#response-body")).ToHaveValueAsync("[\"value1\",\"value2\"]");
    }

    [TestMethod]
    public async Task CanPerformPostRequestWithBody()
    {
        var testMessage = $"The value is {Guid.NewGuid()}";
        await SendRequestAsync("POST", "api/person", testMessage);

        await Expect(Page.Locator("#response-status")).ToHaveTextAsync("OK");
        await Expect(Page.Locator("#response-body")).ToHaveValueAsync($"You posted: {testMessage}");
    }

    // The API exposes the custom header through CORS. Chrome lowercases the names of the headers that fetch returns.
    [TestMethod]
    public async Task CanReadResponseHeaders()
    {
        await SendRequestAsync("GET", "api/person");

        await Expect(Page.Locator("#response-status")).ToHaveTextAsync("OK");
        StringAssert.Contains(await Page.Locator("#response-headers").InputValueAsync(), "mycustomheader: My custom value");
    }

    [TestMethod]
    public async Task CanSendRequestHeaders()
    {
        await SendRequestAsync("DELETE", "api/person", headers: [("testheader", "Value from test"), ("another-header", "Another value")]);

        await Expect(Page.Locator("#response-status")).ToHaveTextAsync("OK");
        var responseBody = await Page.Locator("#response-body").InputValueAsync();
        StringAssert.Contains(responseBody, "testheader: Value from test");
        StringAssert.Contains(responseBody, "another-header: Another value");
    }

    [TestMethod]
    public async Task CanSendAndReceiveJson()
    {
        await SendRequestAsync("PUT", "api/person", "{\"Name\": \"Bert\", \"Id\": 123}", [("Content-Type", "application/json")]);

        await Expect(Page.Locator("#response-status")).ToHaveTextAsync("OK");
        StringAssert.Contains(
            await Page.Locator("#response-headers").InputValueAsync(),
            "Content-Type: application/json",
            StringComparison.OrdinalIgnoreCase);
        await Expect(Page.Locator("#response-body")).ToHaveValueAsync("{\"id\":123,\"name\":\"Bert\"}");
    }

    // The API keeps the counter in a cookie of its origin, which the requests send because they include credentials.
    [TestMethod]
    public async Task CanSendAndReceiveCookies()
    {
        await NavigateToScenarioAsync("http/cookie-counter");
        await Page.Locator("#api-base-url").FillAsync(ApiOriginUrl);
        var responseText = Page.Locator("#response-text");
        var deleteButton = Page.Locator("#delete");
        var incrementButton = Page.Locator("#increment");

        await deleteButton.ClickAsync();
        await Expect(responseText).ToHaveTextAsync("Reset completed");

        await incrementButton.ClickAsync();
        await Expect(responseText).ToHaveTextAsync("Counter value is 1");
        await incrementButton.ClickAsync();
        await Expect(responseText).ToHaveTextAsync("Counter value is 2");

        await deleteButton.ClickAsync();
        await Expect(responseText).ToHaveTextAsync("Reset completed");
        await incrementButton.ClickAsync();
        await Expect(responseText).ToHaveTextAsync("Counter value is 1");
    }

    // The scenario gets 256 bytes, posts them back reversed, and checks that the response has them in order.
    [TestMethod]
    public async Task CanSendAndReceiveBytes()
    {
        await NavigateToScenarioAsync("http/binary-requests");
        await Page.Locator("#request-uri").FillAsync(ApiOriginUrl + "api/data");
        await Page.Locator("#send-request").ClickAsync();

        await Expect(Page.Locator("#test-outcome")).ToHaveTextAsync("Success");
        await Expect(Page.Locator("#response-status")).ToHaveTextAsync("OK");
        await Expect(Page.Locator("#response-status-text")).ToHaveTextAsync("OK");
    }

    private async Task SendRequestAsync(string method, string relativeUrl, string body = "", (string Name, string Value)[]? headers = null)
    {
        await NavigateToScenarioAsync("http/requests");
        foreach (var (name, value) in headers ?? [])
        {
            await Page.Locator("#add-header").ClickAsync();
            var header = Page.Locator(".header-entry").Last;
            await header.Locator("input").Nth(0).FillAsync(name);
            await header.Locator("input").Nth(1).FillAsync(value);
        }

        await Page.Locator("#request-uri").FillAsync(ApiOriginUrl + relativeUrl);
        await Page.Locator("#request-method").SelectOptionAsync(method);
        await Page.Locator("#request-body").FillAsync(body);
        await Page.Locator("#send-request").ClickAsync();
    }
}
