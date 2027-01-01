// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using MessagePack;
using Microsoft.AspNetCore.SignalR.Protocol;

namespace Microsoft.AspNetCore.SignalR;

internal delegate void MessagePackSerializeDelegate(ref MessagePackWriter writer, object value, MessagePackSerializerOptions options);

internal delegate object? MessagePackDeserializeDelegate(ref MessagePackReader reader, MessagePackSerializerOptions options);

internal readonly struct MessagePackTypeSerializer
{
    private MessagePackTypeSerializer(MessagePackSerializeDelegate serialize, MessagePackDeserializeDelegate deserialize)
    {
        Serialize = serialize;
        Deserialize = deserialize;
    }

    public MessagePackSerializeDelegate Serialize { get; }

    public MessagePackDeserializeDelegate Deserialize { get; }

    public static MessagePackTypeSerializer Create<T>() => new(
        static (ref MessagePackWriter writer, object value, MessagePackSerializerOptions options) =>
            MessagePackSerializer.Serialize(ref writer, (T)value, options),
        static (ref MessagePackReader reader, MessagePackSerializerOptions options) =>
            MessagePackSerializer.Deserialize<T>(ref reader, options));
}

/// <summary>
/// The <see cref="MessagePackHubProtocol"/> options.
/// </summary>
public class MessagePackHubProtocolOptions
{
    private MessagePackSerializerOptions? _messagePackSerializerOptions;
    private Dictionary<Type, MessagePackTypeSerializer>? _registeredTypes;

    /// <summary>
    /// <para>Gets or sets the <see cref="MessagePackSerializerOptions"/> used internally by the <see cref="MessagePackSerializer" />.</para>
    /// <para>If you override the default value, we strongly recommend that you set <see cref="MessagePackSecurity" /> to <see cref="MessagePackSecurity.UntrustedData"/> by calling:</para>
    /// <code>customMessagePackSerializerOptions = customMessagePackSerializerOptions.WithSecurity(MessagePackSecurity.UntrustedData)</code>
    /// If you modify the default options you must also assign the updated options back to the <see cref="SerializerOptions" /> property:
    /// <code>options.SerializerOptions = options.SerializerOptions.WithResolver(new CustomResolver());</code>
    /// </summary>
    public MessagePackSerializerOptions SerializerOptions
    {
        get
        {
            if (_messagePackSerializerOptions == null)
            {
                // The default set of resolvers trigger a static constructor that throws on AOT environments.
                // This gives users the chance to use an AOT friendly formatter.
                _messagePackSerializerOptions = MessagePackHubProtocol.CreateDefaultMessagePackSerializerOptions();
            }

            return _messagePackSerializerOptions;
        }
        set
        {
            _messagePackSerializerOptions = value;
        }
    }

    internal Dictionary<Type, MessagePackTypeSerializer>? RegisteredTypes => _registeredTypes;

    /// <summary>
    /// Registers a type for AOT-compatible MessagePack serialization and deserialization without dynamic code generation.
    /// </summary>
    /// <typeparam name="T">The type to register.</typeparam>
    /// <remarks>
    /// Outbound serialization dispatches by each value's concrete runtime type, whereas inbound deserialization
    /// dispatches by the declared parameter, return, or stream item type. When those differ (for example, sending
    /// a <see cref="List{T}"/> for a declared <see cref="IReadOnlyList{T}"/>), register and provide formatters for both.
    /// </remarks>
    public void RegisterType<T>()
    {
        _registeredTypes ??= new Dictionary<Type, MessagePackTypeSerializer>();
        _registeredTypes[typeof(T)] = MessagePackTypeSerializer.Create<T>();
    }
}
