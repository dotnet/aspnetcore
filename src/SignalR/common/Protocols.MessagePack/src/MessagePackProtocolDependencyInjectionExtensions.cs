// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using MessagePack;
using Microsoft.AspNetCore.Shared;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Extension methods for <see cref="ISignalRBuilder"/>.
/// </summary>
public static class MessagePackProtocolDependencyInjectionExtensions
{
    /// <summary>
    /// Enables the MessagePack protocol for SignalR.
    /// </summary>
    /// <remarks>
    /// This has no effect if the MessagePack protocol has already been enabled.
    /// </remarks>
    /// <param name="builder">The <see cref="ISignalRBuilder"/> representing the SignalR server to add MessagePack protocol support to.</param>
    /// <returns>The value of <paramref name="builder"/></returns>
    [RequiresUnreferencedCode("MessagePack does not currently support trimming or native AOT.", Url = "https://aka.ms/aspnet/trimming")]
    public static TBuilder AddMessagePackProtocol<TBuilder>(this TBuilder builder) where TBuilder : ISignalRBuilder
        => AddMessagePackProtocol(builder, _ => { });

    /// <summary>
    /// Enables the MessagePack protocol for SignalR and allows options for the MessagePack protocol to be configured.
    /// </summary>
    /// <remarks>
    /// Any options configured here will be applied, even if the MessagePack protocol has already been registered.
    /// </remarks>
    /// <param name="builder">The <see cref="ISignalRBuilder"/> representing the SignalR server to add MessagePack protocol support to.</param>
    /// <param name="configure">A delegate that can be used to configure the <see cref="MessagePackHubProtocolOptions"/></param>
    /// <returns>The value of <paramref name="builder"/></returns>
    [RequiresUnreferencedCode("MessagePack does not currently support trimming or native AOT.", Url = "https://aka.ms/aspnet/trimming")]
    public static TBuilder AddMessagePackProtocol<TBuilder>(this TBuilder builder, Action<MessagePackHubProtocolOptions> configure) where TBuilder : ISignalRBuilder
    {
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IHubProtocol, MessagePackHubProtocol>());
        builder.Services.Configure(configure);
        return builder;
    }

    /// <summary>
    /// Enables the MessagePack protocol for SignalR with explicit <see cref="MessagePackSerializerOptions"/>
    /// and optional configuration for AOT-compatible type registration.
    /// </summary>
    /// <param name="builder">The <see cref="ISignalRBuilder"/> representing the SignalR server or client to add MessagePack protocol support to.</param>
    /// <param name="serializerOptions">The <see cref="MessagePackSerializerOptions"/> to use instead of the reflection-based default options.</param>
    /// <param name="configure">An optional delegate to further configure <see cref="MessagePackHubProtocolOptions"/>.</param>
    /// <returns>The value of <paramref name="builder"/></returns>
    public static TBuilder AddMessagePackProtocol<TBuilder>(
        this TBuilder builder,
        MessagePackSerializerOptions serializerOptions,
        Action<MessagePackHubProtocolOptions>? configure = null) where TBuilder : ISignalRBuilder
    {
        ArgumentNullThrowHelper.ThrowIfNull(builder);
        ArgumentNullThrowHelper.ThrowIfNull(serializerOptions);

        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IHubProtocol, MessagePackHubProtocol>());
        builder.Services.Configure<MessagePackHubProtocolOptions>(options =>
        {
            options.SerializerOptions = serializerOptions;
            configure?.Invoke(options);
        });
        return builder;
    }
}
