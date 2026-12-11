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
    public MessagePackTypeSerializer(MessagePackSerializeDelegate serialize, MessagePackDeserializeDelegate deserialize)
    {
        Serialize = serialize;
        Deserialize = deserialize;
    }

    public MessagePackSerializeDelegate Serialize { get; }

    public MessagePackDeserializeDelegate Deserialize { get; }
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

    internal IReadOnlyDictionary<Type, MessagePackTypeSerializer>? RegisteredTypes => _registeredTypes;

    /// <summary>
    /// Registers a type for AOT-compatible MessagePack serialization and deserialization
    /// without relying on dynamic code generation or reflection.
    /// </summary>
    /// <typeparam name="T">The type to register.</typeparam>
    /// <remarks>
    /// Built-in primitive and common framework types are supported automatically.
    /// When using Native AOT or other environments where dynamic code generation is unavailable,
    /// register custom hub argument, return, and stream item types here alongside an AOT-compatible
    /// <see cref="SerializerOptions"/> resolver.
    /// </remarks>
    public void RegisterType<T>()
    {
        _registeredTypes ??= new Dictionary<Type, MessagePackTypeSerializer>();
        _registeredTypes[typeof(T)] = new MessagePackTypeSerializer(
            static (ref MessagePackWriter writer, object value, MessagePackSerializerOptions options) =>
                MessagePackSerializer.Serialize(ref writer, (T)value, options),
            static (ref MessagePackReader reader, MessagePackSerializerOptions options) =>
                MessagePackSerializer.Deserialize<T>(ref reader, options));
    }
}
