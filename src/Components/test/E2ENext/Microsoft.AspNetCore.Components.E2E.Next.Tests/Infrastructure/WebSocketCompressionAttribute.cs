// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.WebApp;
using Microsoft.AspNetCore.Components.Testing;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Configures WebSocket compression and its <c>frame-ancestors</c> policy in the Server render mode of the Blazor Web App,
/// for one of the cases that the constants name (the configurations of the Selenium suite's WebSocketCompressionTests).
/// </summary>
public sealed class WebSocketCompressionAttribute : TestOptionAttribute
{
    /// <summary>Compression on, with the default policy, <c>'self'</c>.</summary>
    public const string Default = nameof(Default);

    /// <summary>Compression off in the options, and on in the accept context callback, which wins.</summary>
    public const string CallbackEnablesCompression = nameof(CallbackEnablesCompression);

    /// <summary>Compression off and no callback: no policy, even with <c>'none'</c> configured.</summary>
    public const string CompressionDisabled = nameof(CompressionDisabled);

    /// <summary>Compression on, with the policy <c>'none'</c>.</summary>
    public const string NoneAncestor = nameof(NoneAncestor);

    /// <summary>Compression off in the options and on in the callback, with the policy <c>'none'</c>.</summary>
    public const string NoneAncestorWithCallback = nameof(NoneAncestorWithCallback);

    private readonly string? _case;

    public WebSocketCompressionAttribute()
    {
    }

    public WebSocketCompressionAttribute(string compressionCase) => _case = compressionCase;

    public override void Apply(TestOptions options, UITestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(options);

        var configuration = options.App.Configuration;
        switch ((string)GetValue(_case, testCase, "[WebSocketCompression]"))
        {
            case Default:
                break;
            case CallbackEnablesCompression:
                configuration[ServerEndpointScenarios.CompressionDisabledKey] = "true";
                configuration[ServerEndpointScenarios.CompressionCallbackKey] = "true";
                break;
            case CompressionDisabled:
                configuration[ServerEndpointScenarios.CompressionDisabledKey] = "true";
                configuration[ServerEndpointScenarios.FrameAncestorsPolicyKey] = "'none'";
                break;
            case NoneAncestor:
                configuration[ServerEndpointScenarios.FrameAncestorsPolicyKey] = "'none'";
                break;
            case NoneAncestorWithCallback:
                configuration[ServerEndpointScenarios.CompressionDisabledKey] = "true";
                configuration[ServerEndpointScenarios.CompressionCallbackKey] = "true";
                configuration[ServerEndpointScenarios.FrameAncestorsPolicyKey] = "'none'";
                break;
            case var unknown:
                throw new ArgumentException($"Unknown WebSocket compression case '{unknown}'.", nameof(testCase));
        }
    }
}
