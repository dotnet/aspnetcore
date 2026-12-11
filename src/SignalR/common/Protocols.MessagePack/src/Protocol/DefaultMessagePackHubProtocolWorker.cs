// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
#if NETCOREAPP
using System.Runtime.CompilerServices;
#endif
using MessagePack;

namespace Microsoft.AspNetCore.SignalR.Protocol;

internal sealed class DefaultMessagePackHubProtocolWorker : MessagePackHubProtocolWorker
{
    private static readonly Dictionary<Type, MessagePackTypeSerializer> s_builtInSerializers = CreateBuiltInSerializers();

    private readonly MessagePackSerializerOptions _messagePackSerializerOptions;
    private readonly Dictionary<Type, MessagePackTypeSerializer>? _registeredTypes;

    public DefaultMessagePackHubProtocolWorker(
        MessagePackSerializerOptions messagePackSerializerOptions,
        Dictionary<Type, MessagePackTypeSerializer>? registeredTypes = null)
    {
        _messagePackSerializerOptions = messagePackSerializerOptions;
        if (registeredTypes is { Count: > 0 })
        {
            _registeredTypes = new Dictionary<Type, MessagePackTypeSerializer>(registeredTypes);
        }
    }

    protected override object? DeserializeObject(ref MessagePackReader reader, Type type, string field)
    {
        try
        {
            if (TryGetSerializer(type, out var serializer))
            {
                return serializer.Deserialize(ref reader, _messagePackSerializerOptions);
            }

#if NETCOREAPP
            if (!RuntimeFeature.IsDynamicCodeSupported)
            {
                throw CreateUnregisteredTypeException(type);
            }
#endif

            return MessagePackSerializer.Deserialize(type, ref reader, _messagePackSerializerOptions);
        }
        catch (Exception ex)
        {
            throw new InvalidDataException($"Deserializing object of the `{type.Name}` type for '{field}' failed.", ex);
        }
    }

    protected override void Serialize(ref MessagePackWriter writer, Type type, object value)
    {
        if (TryGetSerializer(type, out var serializer))
        {
            serializer.Serialize(ref writer, value, _messagePackSerializerOptions);
            return;
        }

#if NETCOREAPP
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            throw CreateUnregisteredTypeException(type);
        }
#endif

        MessagePackSerializer.Serialize(type, ref writer, value, _messagePackSerializerOptions);
    }

    private bool TryGetSerializer(Type type, out MessagePackTypeSerializer serializer) =>
        (_registeredTypes is not null && _registeredTypes.TryGetValue(type, out serializer)) ||
        s_builtInSerializers.TryGetValue(type, out serializer);

    private static Dictionary<Type, MessagePackTypeSerializer> CreateBuiltInSerializers()
    {
        var serializers = new Dictionary<Type, MessagePackTypeSerializer>(37);
        Add<string>(serializers);
        Add<byte[]>(serializers);
        Add<object>(serializers);
        AddValueType<bool>(serializers);
        AddValueType<byte>(serializers);
        AddValueType<sbyte>(serializers);
        AddValueType<short>(serializers);
        AddValueType<ushort>(serializers);
        AddValueType<int>(serializers);
        AddValueType<uint>(serializers);
        AddValueType<long>(serializers);
        AddValueType<ulong>(serializers);
        AddValueType<float>(serializers);
        AddValueType<double>(serializers);
        AddValueType<decimal>(serializers);
        AddValueType<char>(serializers);
        AddValueType<DateTime>(serializers);
        AddValueType<DateTimeOffset>(serializers);
        AddValueType<TimeSpan>(serializers);
        AddValueType<Guid>(serializers);
        return serializers;

        static void Add<T>(Dictionary<Type, MessagePackTypeSerializer> map) =>
            map[typeof(T)] = MessagePackTypeSerializer.Create<T>();

        static void AddValueType<T>(Dictionary<Type, MessagePackTypeSerializer> map) where T : struct
        {
            Add<T>(map);
            Add<T?>(map);
        }
    }

#if NETCOREAPP
    private static NotSupportedException CreateUnregisteredTypeException(Type type)
    {
        var typeName = Nullable.GetUnderlyingType(type) is { } underlyingType
            ? $"{underlyingType.Name}?"
            : type.Name;
        return new NotSupportedException(
            $"Type '{type.FullName}' is not registered for AOT-compatible MessagePack serialization. " +
            $"Call {nameof(MessagePackHubProtocolOptions)}.{nameof(MessagePackHubProtocolOptions.RegisterType)}<{typeName}>() when configuring the MessagePack hub protocol.");
    }
#endif
}
