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
    private readonly MessagePackSerializerOptions _messagePackSerializerOptions;
    private readonly Dictionary<Type, MessagePackTypeSerializer>? _registeredTypes;

    public DefaultMessagePackHubProtocolWorker(
        MessagePackSerializerOptions messagePackSerializerOptions,
        IReadOnlyDictionary<Type, MessagePackTypeSerializer>? registeredTypes = null)
    {
        _messagePackSerializerOptions = messagePackSerializerOptions;
        if (registeredTypes is { Count: > 0 })
        {
            _registeredTypes = new Dictionary<Type, MessagePackTypeSerializer>(registeredTypes.Count);
            foreach (var pair in registeredTypes)
            {
                _registeredTypes[pair.Key] = pair.Value;
            }
        }
    }

    protected override object? DeserializeObject(ref MessagePackReader reader, Type type, string field)
    {
        try
        {
            if (_registeredTypes is not null && _registeredTypes.TryGetValue(type, out var serializer))
            {
                return serializer.Deserialize(ref reader, _messagePackSerializerOptions);
            }

            if (TryDeserializeBuiltIn(ref reader, type, out var builtInValue))
            {
                return builtInValue;
            }

            if (Nullable.GetUnderlyingType(type) is { } underlyingType &&
                TryDeserializeNullable(ref reader, underlyingType, out var nullableValue))
            {
                return nullableValue;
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
        if (_registeredTypes is not null && _registeredTypes.TryGetValue(type, out var serializer))
        {
            serializer.Serialize(ref writer, value, _messagePackSerializerOptions);
            return;
        }

        if (TrySerializeBuiltIn(ref writer, type, value))
        {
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

    private bool TryDeserializeNullable(ref MessagePackReader reader, Type underlyingType, out object? value)
    {
        if (_registeredTypes is not null && _registeredTypes.TryGetValue(underlyingType, out var serializer))
        {
            value = reader.TryReadNil() ? null : serializer.Deserialize(ref reader, _messagePackSerializerOptions);
            return true;
        }

        if (IsBuiltInValueType(underlyingType))
        {
            if (reader.TryReadNil())
            {
                value = null;
                return true;
            }

            return TryDeserializeBuiltIn(ref reader, underlyingType, out value);
        }

        value = null;
        return false;
    }

    private bool TryDeserializeBuiltIn(ref MessagePackReader reader, Type type, out object? value)
    {
        if (type == typeof(string))
        {
            value = MessagePackSerializer.Deserialize<string>(ref reader, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(int))
        {
            value = MessagePackSerializer.Deserialize<int>(ref reader, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(bool))
        {
            value = MessagePackSerializer.Deserialize<bool>(ref reader, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(long))
        {
            value = MessagePackSerializer.Deserialize<long>(ref reader, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(byte[]))
        {
            value = MessagePackSerializer.Deserialize<byte[]>(ref reader, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(double))
        {
            value = MessagePackSerializer.Deserialize<double>(ref reader, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(float))
        {
            value = MessagePackSerializer.Deserialize<float>(ref reader, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(object))
        {
            value = MessagePackSerializer.Deserialize<object>(ref reader, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(DateTime))
        {
            value = MessagePackSerializer.Deserialize<DateTime>(ref reader, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(DateTimeOffset))
        {
            value = MessagePackSerializer.Deserialize<DateTimeOffset>(ref reader, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(TimeSpan))
        {
            value = MessagePackSerializer.Deserialize<TimeSpan>(ref reader, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(Guid))
        {
            value = MessagePackSerializer.Deserialize<Guid>(ref reader, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(byte))
        {
            value = MessagePackSerializer.Deserialize<byte>(ref reader, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(sbyte))
        {
            value = MessagePackSerializer.Deserialize<sbyte>(ref reader, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(short))
        {
            value = MessagePackSerializer.Deserialize<short>(ref reader, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(ushort))
        {
            value = MessagePackSerializer.Deserialize<ushort>(ref reader, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(uint))
        {
            value = MessagePackSerializer.Deserialize<uint>(ref reader, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(ulong))
        {
            value = MessagePackSerializer.Deserialize<ulong>(ref reader, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(decimal))
        {
            value = MessagePackSerializer.Deserialize<decimal>(ref reader, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(char))
        {
            value = MessagePackSerializer.Deserialize<char>(ref reader, _messagePackSerializerOptions);
            return true;
        }

        value = null;
        return false;
    }

    private bool TrySerializeBuiltIn(ref MessagePackWriter writer, Type type, object value)
    {
        if (type == typeof(string))
        {
            MessagePackSerializer.Serialize(ref writer, (string)value, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(int))
        {
            MessagePackSerializer.Serialize(ref writer, (int)value, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(bool))
        {
            MessagePackSerializer.Serialize(ref writer, (bool)value, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(long))
        {
            MessagePackSerializer.Serialize(ref writer, (long)value, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(byte[]))
        {
            MessagePackSerializer.Serialize(ref writer, (byte[])value, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(double))
        {
            MessagePackSerializer.Serialize(ref writer, (double)value, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(float))
        {
            MessagePackSerializer.Serialize(ref writer, (float)value, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(object))
        {
            MessagePackSerializer.Serialize(ref writer, value, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(DateTime))
        {
            MessagePackSerializer.Serialize(ref writer, (DateTime)value, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(DateTimeOffset))
        {
            MessagePackSerializer.Serialize(ref writer, (DateTimeOffset)value, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(TimeSpan))
        {
            MessagePackSerializer.Serialize(ref writer, (TimeSpan)value, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(Guid))
        {
            MessagePackSerializer.Serialize(ref writer, (Guid)value, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(byte))
        {
            MessagePackSerializer.Serialize(ref writer, (byte)value, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(sbyte))
        {
            MessagePackSerializer.Serialize(ref writer, (sbyte)value, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(short))
        {
            MessagePackSerializer.Serialize(ref writer, (short)value, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(ushort))
        {
            MessagePackSerializer.Serialize(ref writer, (ushort)value, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(uint))
        {
            MessagePackSerializer.Serialize(ref writer, (uint)value, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(ulong))
        {
            MessagePackSerializer.Serialize(ref writer, (ulong)value, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(decimal))
        {
            MessagePackSerializer.Serialize(ref writer, (decimal)value, _messagePackSerializerOptions);
            return true;
        }
        if (type == typeof(char))
        {
            MessagePackSerializer.Serialize(ref writer, (char)value, _messagePackSerializerOptions);
            return true;
        }

        return false;
    }

    private static bool IsBuiltInValueType(Type type) =>
        type == typeof(int) ||
        type == typeof(bool) ||
        type == typeof(long) ||
        type == typeof(double) ||
        type == typeof(float) ||
        type == typeof(DateTime) ||
        type == typeof(DateTimeOffset) ||
        type == typeof(TimeSpan) ||
        type == typeof(Guid) ||
        type == typeof(byte) ||
        type == typeof(sbyte) ||
        type == typeof(short) ||
        type == typeof(ushort) ||
        type == typeof(uint) ||
        type == typeof(ulong) ||
        type == typeof(decimal) ||
        type == typeof(char);

#if NETCOREAPP
    private static NotSupportedException CreateUnregisteredTypeException(Type type) =>
        new NotSupportedException(
            $"Type '{type.FullName}' is not registered for AOT-compatible MessagePack serialization. " +
            $"Call {nameof(MessagePackHubProtocolOptions)}.{nameof(MessagePackHubProtocolOptions.RegisterType)}<{type.Name}>() when configuring the MessagePack hub protocol.");
#endif
}
