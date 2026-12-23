// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using AIApp.Components;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AIApp.E2E.Tests.Tests;

[UITest]
public partial class FunctionInvocationTests : PageTest<App>
{
    [TestMethod]
    public async Task BuiltInMapping_RendersLoadingThenMatchingResult()
    {
        await Page.GotoAsync("/function-invocation");
        await Page.WaitForInteractiveAsync("textarea.sc-ai-input__textarea");

        await Page.FillAsync("textarea.sc-ai-input__textarea", "Show the weather");
        await Page.ClickAsync("button.sc-ai-input__send");

        var card = Page.Locator(".function-invocation-card");
        await Expect(card).ToHaveCountAsync(1);
        await Expect(card).ToHaveClassAsync(
            "function-invocation-card function-invocation-card--loading");
        await Expect(card.Locator(".function-invocation-card__tool"))
            .ToHaveTextAsync("get_weather");
        await Expect(card.Locator(".function-invocation-card__location"))
            .ToHaveTextAsync("Seattle");
        await Expect(card).ToHaveAttributeAsync("data-informational", "True");
        await Expect(card.Locator(".function-invocation-card__status"))
            .ToHaveTextAsync("Loading...");

        await Page.Locator("button.release-function-result").ClickAsync();

        await Expect(card).ToHaveClassAsync(
            "function-invocation-card function-invocation-card--complete");
        await Expect(card.Locator(".function-invocation-card__result"))
            .ToHaveTextAsync("sunny");
        await Expect(card).ToHaveAttributeAsync("data-informational", "True");
        await Expect(card.Locator(".function-invocation-card__status")).ToHaveCountAsync(0);
    }
}
