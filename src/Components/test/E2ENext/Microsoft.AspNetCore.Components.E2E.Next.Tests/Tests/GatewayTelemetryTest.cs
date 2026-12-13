// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The Blazor gateway (BlazorE2E.GatewayHost) serving a standalone WebAssembly app with the template's service defaults
// (BlazorE2E.GatewayClient). The app gets its environment variables from the gateway's configuration endpoint, finds the
// weather API through service discovery, and exports its telemetry through the gateway's reverse proxy to a collector.
// BlazorE2E.ApiServer is both the API and the collector. The Selenium tests of StandaloneAppTelemetryTest, whose fixture
// added its own forwarder to the gateway. The tests don't depend on the run's configuration, so they run once, in the
// standalone configuration.
[TestClass]
[RequiresStandaloneWebAssembly]
public partial class GatewayTelemetryTest : PageTest<BlazorE2E.GatewayHost.Program>
{
    // The OpenTelemetry SDK exports in batches, every 5 seconds by default.
    private static readonly TimeSpan s_exportTimeout = TimeSpan.FromSeconds(30);

    private AppInstance? _api;

    private AppInstance Api => _api ?? throw new InvalidOperationException("The API starts with the test's app.");

    protected override async Task ConfigureAppAsync(TestOptions options)
    {
        await base.ConfigureAppAsync(options);
        _api = await StartAppAsync<BlazorE2E.ApiServer.Program>();

        // What Aspire configures for a standalone app: the environment variables that the gateway gives the app, and the
        // route that takes the app's telemetry to the collector.
        options.App.Configuration["ClientApps:app:ConfigResponse"] = JsonSerializer.Serialize(new
        {
            webAssembly = new
            {
                environment = new Dictionary<string, string>
                {
                    ["OTEL_SERVICE_NAME"] = "gateway-client",
                    ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "_otlp",
                    ["services__weatherapi__http__0"] = _api.DirectUrl,
                },
            },
        });
        options.App.Configuration["ReverseProxy:Routes:otlp:ClusterId"] = "collector";
        options.App.Configuration["ReverseProxy:Routes:otlp:Match:Path"] = "/_otlp/{**path}";
        options.App.Configuration["ReverseProxy:Routes:otlp:Transforms:0:PathRemovePrefix"] = "/_otlp";
        options.App.Configuration["ReverseProxy:Clusters:collector:Destinations:api:Address"] = _api.DirectUrl;
    }

    [TestMethod]
    public async Task LoadsTheWeatherFromTheApi_ThroughServiceDiscovery()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/");

        await Expect(Page.Locator("h1")).ToHaveTextAsync("Weather forecast");
        await Expect(Page.Locator("table.table tbody tr")).ToHaveCountAsync(3);
        await Expect(Page.Locator("table.table")).ToContainTextAsync("Warm");
    }

    // The app's requests to the gateway carry the test's session, and the reverse proxy passes it on to the collector.
    [TestMethod]
    [DataRow("traces")]
    [DataRow("logs")]
    public async Task ExportsTelemetry_ThroughTheGateway(string signal)
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/");
        await Expect(Page.Locator("table.table")).ToBeVisibleAsync();

        await GetServerLog(Api).WaitForEntryAsync($"OTLP {signal} export received", s_exportTimeout);
    }
}
