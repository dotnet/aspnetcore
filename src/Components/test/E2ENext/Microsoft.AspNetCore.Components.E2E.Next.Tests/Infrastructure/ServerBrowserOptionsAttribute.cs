// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.WebApp;
using Microsoft.AspNetCore.Components.Testing;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// The Blazor Web App's browser options for the browser configuration tests, as one of the Selenium suite's
/// ServerBrowserConfigurationTest fixtures set them (see <see cref="BrowserOptionsScenarios"/>).
/// </summary>
public sealed class ServerBrowserOptionsAttribute(string fixture) : TestOptionAttribute
{
    /// <summary>A 3 s circuit inactivity timeout, Trace logging, and 2 reconnection retries 200 ms apart.</summary>
    public const string CircuitOptions = nameof(CircuitOptions);

    /// <summary>
    /// No DOM preservation, Error logging, a 5 s circuit inactivity timeout, and Trace logging that the streaming
    /// interactivity page adds while it streams with counters.
    /// </summary>
    public const string DomPreservation = nameof(DomPreservation);

    /// <summary>Pages that turn off DOM preservation once they have counters, or in their responses to posts.</summary>
    public const string Navigation = nameof(Navigation);

    public override void Apply(TestOptions options, UITestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(options);

        var configuration = options.App.Configuration;
        switch (fixture)
        {
            case CircuitOptions:
                configuration[BrowserOptionsScenarios.CircuitInactivityTimeoutMsKey] = "3000";
                configuration[BrowserOptionsScenarios.LogLevelKey] = "Trace";
                configuration[BrowserOptionsScenarios.ReconnectionMaxRetriesKey] = "2";
                configuration[BrowserOptionsScenarios.ReconnectionRetryIntervalMsKey] = "200";
                break;
            case DomPreservation:
                configuration[BrowserOptionsScenarios.PreserveDomKey] = "false";
                configuration[BrowserOptionsScenarios.LogLevelKey] = "Error";
                configuration[BrowserOptionsScenarios.CircuitInactivityTimeoutMsKey] = "5000";
                configuration[BrowserOptionsScenarios.TraceOnStreamingCounterKey] = "true";
                break;
            case Navigation:
                configuration[BrowserOptionsScenarios.DisableOnCounterKey] = "true";
                configuration[BrowserOptionsScenarios.DisableOnFormPostKey] = "true";
                break;
            default:
                throw new InvalidOperationException($"Unknown browser options fixture '{fixture}'.");
        }
    }
}
