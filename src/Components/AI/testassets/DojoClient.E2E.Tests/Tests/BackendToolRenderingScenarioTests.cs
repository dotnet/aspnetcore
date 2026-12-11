// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using DojoClient.E2E.Tests.Infrastructure;
using DojoClient.E2E.Tests.ServiceOverrides;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DojoClient.E2E.Tests.Tests;

// The browser and DojoClient use the real AG-UI HTTP/SSE transport. Only the model inside
// AGUIDojoApi is replaced so the server still executes get_weather through function invocation.
[TestClass]
public partial class BackendToolRenderingScenarioTests : DojoScenarioTest
{
    protected override void ConfigureApi(AppStartOptions options)
        => options.ConfigureTestServices(DojoModelOverrides.BackendToolRendering);

    [TestMethod]
    public async Task BackendToolRendering_RendersServerWeatherResult()
    {
        await OpenScenarioAsync("/backend_tool_rendering");

        await SendAsync("What is the weather in San Francisco?");

        var weatherCard = Page.Locator(".weather-card");
        await Expect(weatherCard).ToHaveCountAsync(1);
        await Expect(Page.Locator(".weather-card--loading")).ToHaveCountAsync(0);
        await Expect(weatherCard.Locator(".weather-card__location"))
            .ToHaveTextAsync("San Francisco");
        await Expect(weatherCard.Locator(".weather-card__temp-value")).ToHaveTextAsync("20");
        await Expect(weatherCard.Locator(".weather-card__condition")).ToHaveTextAsync("sunny");
        await Expect(Page.Locator(".sc-ai-message--assistant"))
            .ToContainTextAsync(
                "The weather in San Francisco is sunny with a temperature of 20\u00b0C.");
    }
}