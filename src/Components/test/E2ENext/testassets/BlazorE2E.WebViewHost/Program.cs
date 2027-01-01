// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using BlazorE2E.Scenarios;
using BlazorE2E.Scenarios.Globalization;
using BlazorE2E.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.FileProviders;

namespace BlazorE2E.WebViewHost;

/// <summary>
/// Hosts BlazorE2E.Scenarios as a Blazor Hybrid app. A browser page stands in for the native web view: each page gets
/// its own <see cref="WebViewManager"/>, which renders the scenarios with the WebView renderer and talks to
/// blazor.webview.js in the page.
/// </summary>
public class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Tests choose the culture of the app's .NET code. Each culture runs in its own app process.
        if (builder.Configuration[GlobalizationBindCases.CultureConfigurationKey] is { Length: > 0 } culture)
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo(culture);
        }

        if (builder.Configuration[ScenarioUICulture.ConfigurationKey] is { Length: > 0 } uiCulture)
        {
            CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo(uiCulture);
        }

        var app = builder.Build();

        // The app's services, separate from the host's like in a native app. Logs go to the host's console.
#pragma warning disable ASP0000 // The web view's container is intentionally separate from the host's.
        var webViewServices = new ServiceCollection()
            .AddSingleton(app.Services.GetRequiredService<ILoggerFactory>())
            .AddBlazorWebView()
            .AddScenarioServices()
            .BuildServiceProvider();
#pragma warning restore ASP0000
        var fileProvider = new PhysicalFileProvider(app.Environment.WebRootPath);
        var content = BrowserWebViewManager.ForContent(webViewServices, fileProvider);

        app.UseWebSockets();
        app.MapAppOptionsEndpoints();

        app.Map("/_e2e/webview-ipc", async context =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            await using var webView = BrowserWebViewManager.ForPage(webViewServices, fileProvider, socket);
            await webView.AddRootComponentAsync(typeof(Routes), "#app", ParameterView.Empty);
            await webView.AddRootComponentAsync(typeof(HeadOutlet), "head::after", ParameterView.Empty);
            await webView.RunAsync(context.RequestAborted);
        });

        app.Map("{**path}", content.WriteContentAsync);

        app.Run();
    }
}
