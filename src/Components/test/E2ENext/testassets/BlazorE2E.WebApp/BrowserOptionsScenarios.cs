// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.Scenarios.MixedRenderModes;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace BlazorE2E.WebApp;

/// <summary>
/// The browser options that tests choose with the app's configuration (the <c>Scenarios:BrowserOptions</c> section): the
/// app's options for every page (<c>WithBrowserOptions</c>), and options that pages add for some of their states
/// (<c>ConfigureBrowser</c>). From the Selenium suite's ServerBrowserConfigurationTest fixtures.
/// </summary>
public static class BrowserOptionsScenarios
{
    public const string Section = "Scenarios:BrowserOptions";

    /// <summary>The browser's log level, a <see cref="LogLevel"/> name.</summary>
    public const string LogLevelKey = Section + ":LogLevel";

    public const string PreserveDomKey = Section + ":PreserveDom";

    public const string CircuitInactivityTimeoutMsKey = Section + ":CircuitInactivityTimeoutMs";

    public const string ReconnectionMaxRetriesKey = Section + ":ReconnectionMaxRetries";

    public const string ReconnectionRetryIntervalMsKey = Section + ":ReconnectionRetryIntervalMs";

    /// <summary>The streaming interactivity page turns off DOM preservation once it has counters.</summary>
    public const string DisableOnCounterKey = Section + ":DisableOnCounter";

    /// <summary>The streaming interactivity page logs at the Trace level while it streams with counters.</summary>
    public const string TraceOnStreamingCounterKey = Section + ":TraceOnStreamingCounter";

    /// <summary>The streaming form page turns off DOM preservation in its responses to posts, and has an interactive counter.</summary>
    public const string DisableOnFormPostKey = Section + ":DisableOnFormPost";

    /// <summary>
    /// The WebAssembly renderer sends serialized render batches to the browser, as the Server renderer does, instead of
    /// sharing memory with it (an environment variable of the WebAssembly runtime).
    /// </summary>
    public const string WebAssemblyOutOfProcessRendererKey = Section + ":WebAssemblyOutOfProcessRenderer";

    public static readonly BrowserOptions DisableDomPreservation = new() { StaticServer = { PreserveDom = false } };

    public static bool HasAppOptions(IConfiguration configuration)
        => new[] { LogLevelKey, PreserveDomKey, CircuitInactivityTimeoutMsKey, ReconnectionMaxRetriesKey, ReconnectionRetryIntervalMsKey, WebAssemblyOutOfProcessRendererKey }
            .Any(key => configuration[key] is { Length: > 0 });

    public static void Configure(BrowserOptions options, IConfiguration configuration)
    {
        options.LogLevel = configuration.GetValue<LogLevel?>(LogLevelKey);
        options.StaticServer.PreserveDom = configuration.GetValue<bool?>(PreserveDomKey);
        if (configuration.GetValue<double?>(CircuitInactivityTimeoutMsKey) is { } inactivityTimeout)
        {
            options.StaticServer.CircuitInactivityTimeout = TimeSpan.FromMilliseconds(inactivityTimeout);
        }

        options.InteractiveServer.ReconnectionMaxRetries = configuration.GetValue<int?>(ReconnectionMaxRetriesKey);
        if (configuration.GetValue<double?>(ReconnectionRetryIntervalMsKey) is { } retryInterval)
        {
            options.InteractiveServer.ReconnectionRetryInterval = TimeSpan.FromMilliseconds(retryInterval);
        }

        if (configuration.GetValue<bool>(WebAssemblyOutOfProcessRendererKey))
        {
            options.InteractiveWebAssembly.EnvironmentVariables["__BLAZOR_WEBASSEMBLY_OUT_OF_PROCESS_RENDERER"] = "true";
        }
    }

    /// <summary>The options that the streaming interactivity page adds, as its configuration asks.</summary>
    internal sealed class StreamingInteractivity(IConfiguration configuration) : IStreamingInteractivityBrowserOptions
    {
        private static readonly BrowserOptions TraceLogging = new() { LogLevel = Microsoft.Extensions.Logging.LogLevel.Trace };

        public RenderFragment? Render(bool hasCounters, bool isStreaming)
        {
            var options = new List<BrowserOptions>();
            if (configuration.GetValue<bool>(DisableOnCounterKey) && hasCounters)
            {
                options.Add(DisableDomPreservation);
            }

            if (configuration.GetValue<bool>(TraceOnStreamingCounterKey) && isStreaming && hasCounters)
            {
                options.Add(TraceLogging);
            }

            return options.Count == 0 ? null : builder => RenderConfigureBrowser(builder, options);
        }

        private static void RenderConfigureBrowser(RenderTreeBuilder builder, List<BrowserOptions> options)
        {
            foreach (var option in options)
            {
                builder.OpenComponent<ConfigureBrowser>(0);
                builder.AddComponentParameter(1, nameof(ConfigureBrowser.Options), option);
                builder.CloseComponent();
            }
        }
    }
}
