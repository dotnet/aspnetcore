// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Http.Connections;

namespace BlazorE2E.WebApp;

/// <summary>
/// The options of the Server render mode's endpoints that tests choose with the app's configuration: the SignalR
/// transports that the server accepts, and WebSocket compression with its <c>frame-ancestors</c> policy. From the Selenium
/// suite's TransportsServerStartup and WebSocketCompressionConfiguration.
/// </summary>
public static class ServerEndpointScenarios
{
    /// <summary>The <see cref="HttpTransportType"/> flags that the server accepts, such as <c>LongPolling</c>.</summary>
    public const string TransportsKey = "Scenarios:ServerTransports";

    /// <summary>Whether WebSocket compression is off (<see cref="ServerComponentsEndpointOptions.DisableWebSocketCompression"/>).</summary>
    public const string CompressionDisabledKey = "Scenarios:WebSocketCompression:Disabled";

    /// <summary>The <c>frame-ancestors</c> policy (<see cref="ServerComponentsEndpointOptions.ContentSecurityFrameAncestorsPolicy"/>).</summary>
    public const string FrameAncestorsPolicyKey = "Scenarios:WebSocketCompression:FrameAncestorsPolicy";

    /// <summary>
    /// Whether a <see cref="ServerComponentsEndpointOptions.ConfigureWebSocketAcceptContext"/> callback turns compression
    /// on, which wins over <see cref="CompressionDisabledKey"/>.
    /// </summary>
    public const string CompressionCallbackKey = "Scenarios:WebSocketCompression:EnableInCallback";

    public static void Configure(ServerComponentsEndpointOptions options, IConfiguration configuration)
    {
        if (configuration[TransportsKey] is { Length: > 0 } transports)
        {
            var transportTypes = Enum.Parse<HttpTransportType>(transports);
            options.ConfigureConnection = connection => connection.Transports = transportTypes;
        }

        options.DisableWebSocketCompression = configuration.GetValue<bool>(CompressionDisabledKey);
        if (configuration[FrameAncestorsPolicyKey] is { Length: > 0 } policy)
        {
            options.ContentSecurityFrameAncestorsPolicy = policy;
        }

        if (configuration.GetValue<bool>(CompressionCallbackKey))
        {
            options.ConfigureWebSocketAcceptContext = (context, acceptContext) =>
            {
                acceptContext.DangerousEnableCompression = true;
                return Task.CompletedTask;
            };
        }
    }
}
