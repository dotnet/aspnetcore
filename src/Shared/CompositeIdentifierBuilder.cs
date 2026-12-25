// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System;
using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Unicode;
using Microsoft.Extensions.Primitives;

#if MVC_TAGHELPERS
namespace Microsoft.AspNetCore.Mvc.TagHelpers.Internal;
#else
namespace Microsoft.Extensions.Internal;
#endif

/// <summary>
/// Builds a composite identifier from named entries, preserving the boundaries between them.
/// Each entry is written as a length-prefixed name, a kind marker, and a length-prefixed payload,
/// so no input value can be mistaken for framing.
/// </summary>
internal ref struct CompositeIdentifierBuilder
{
    private const char Utf16Value = '\0';
    private const char Base64Utf16Value = '\u0001';
    private const char NullValue = '\0';
    private const char StringValue = '\x01';
    private const char StringValuesValue = '\x02';
    private const char BytesValue = '\x03';
    private const char CountValue = '\x04';

    // Room for two 7-bit encoded lengths (at most five chars each) and a kind marker.
    private const int EntryOverhead = 11;

    private Span<char> _buffer;
    private char[]? _rented;
    private int _length;

    public CompositeIdentifierBuilder(Span<char> buffer)
    {
        if (buffer.IsEmpty)
        {
            throw new ArgumentException("The buffer must not be empty.", nameof(buffer));
        }

        _buffer = buffer;
        _buffer[0] = Utf16Value;
        _length = 1;
    }

    public readonly ReadOnlySpan<char> WrittenSpan => _buffer[.._length];

    public void Add(string name, string? value)
    {
        Reserve(name.Length, value?.Length ?? 0);
        var buffer = _buffer;
        var index = PutString(buffer, _length, name);
        if (value is null)
        {
            buffer[index++] = NullValue;
        }
        else
        {
            buffer[index++] = StringValue;
            index = PutString(buffer, index, value);
        }

        _length = index;
    }

    public void AddUpperInvariant(string name, string? value)
    {
        Reserve(name.Length, value?.Length ?? 0);
        var buffer = _buffer;
        var index = PutString(buffer, _length, name);
        buffer[index++] = StringValue;
        _length = PutUpperInvariant(buffer, index, value);
    }

    public void Add(string name, StringValues values)
    {
        if (values.Count == 1)
        {
            var value = values[0];
            Reserve(name.Length, value?.Length ?? 0);
            var buffer = _buffer;
            var index = PutString(buffer, _length, name);
            buffer[index++] = StringValuesValue;
            index = PutLength(buffer, index, 1);
            _length = PutString(buffer, index, value);
            return;
        }

        Reserve(name.Length);
        _length = PutString(_buffer, _length, name);
        PutValues(values);
    }

    public void AddWithUpperInvariantName(string name, StringValues values)
    {
        if (values.Count == 1)
        {
            var value = values[0];
            Reserve(name.Length, value?.Length ?? 0);
            var buffer = _buffer;
            var index = PutUpperInvariant(buffer, _length, name);
            buffer[index++] = StringValuesValue;
            index = PutLength(buffer, index, 1);
            _length = PutString(buffer, index, value);
            return;
        }

        Reserve(name.Length);
        _length = PutUpperInvariant(_buffer, _length, name);
        PutValues(values);
    }

    public void Add(string name, scoped ReadOnlySpan<byte> value)
    {
        Reserve(name.Length, value.Length);
        var buffer = _buffer;
        var index = PutString(buffer, _length, name);
        buffer[index++] = BytesValue;
        index = PutLength(buffer, index, value.Length);
        var destination = buffer.Slice(index, value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            destination[i] = (char)value[i];
        }

        _length = index + value.Length;
    }

    public void AddCount(string name, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        Reserve(name.Length);
        var buffer = _buffer;
        var index = PutString(buffer, _length, name);
        buffer[index++] = CountValue;
        _length = PutLength(buffer, index, count);
    }

    /// <summary>
    /// Writes the SHA-256 digest of the composite identifier to <paramref name="destination"/>.
    /// </summary>
    public readonly void GetSha256(scoped Span<byte> destination)
    {
        if (IsWellFormedUnicode(WrittenSpan))
        {
            GetSha256Core(WrittenSpan, destination);
            return;
        }

        GetSha256(EncodeInvalidUnicode(WrittenSpan), destination);
    }

    /// <summary>
    /// Writes the SHA-256 digest of a composite identifier to <paramref name="destination"/>.
    /// </summary>
    public static void GetSha256(scoped ReadOnlySpan<char> compositeId, scoped Span<byte> destination)
    {
        if (!IsWellFormedUnicode(compositeId))
        {
            throw new ArgumentException("The composite identifier must contain well-formed Unicode.", nameof(compositeId));
        }

        GetSha256Core(compositeId, destination);
    }

    private static void GetSha256Core(scoped ReadOnlySpan<char> compositeId, scoped Span<byte> destination)
    {
        byte[]? rented = null;
        Span<byte> buffer = compositeId.Length <= 256
            ? stackalloc byte[compositeId.Length * 3]
            : (rented = ArrayPool<byte>.Shared.Rent(checked(compositeId.Length * 3)));
        try
        {
            if (Utf8.FromUtf16(compositeId, buffer, out _, out var written, replaceInvalidSequences: false) != OperationStatus.Done)
            {
                throw new InvalidOperationException("The composite identifier could not be encoded as UTF-8.");
            }

            SHA256.HashData(buffer[..written], destination);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented, clearArray: true);
            }
        }
    }

    public override readonly string ToString()
        => IsWellFormedUnicode(WrittenSpan)
            ? WrittenSpan.ToString()
            : EncodeInvalidUnicode(WrittenSpan);

    public void Dispose()
    {
        if (_rented is not null)
        {
            ArrayPool<char>.Shared.Return(_rented, clearArray: true);
        }

        this = default;
    }

    private void PutValues(StringValues values)
    {
        var buffer = _buffer;
        var index = _length;
        buffer[index++] = StringValuesValue;
        index = PutLength(buffer, index, values.Count);
        foreach (var value in values)
        {
            var length = value?.Length ?? 0;
            if ((long)index + length + EntryOverhead > buffer.Length)
            {
                _length = index;
                Reserve(length);
                buffer = _buffer;
            }

            index = PutString(buffer, index, value);
        }

        _length = index;
    }

    // The Put methods write without growing; callers reserve space for the whole entry first.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int PutString(Span<char> buffer, int index, scoped ReadOnlySpan<char> value)
    {
        index = PutLength(buffer, index, value.Length);
        value.CopyTo(buffer[index..]);
        return index + value.Length;
    }

    private static int PutUpperInvariant(Span<char> buffer, int index, scoped ReadOnlySpan<char> value)
    {
        index = PutLength(buffer, index, value.Length);
        var destination = buffer.Slice(index, value.Length);
        Ascii.ToUpper(value, destination, out var written);
        for (var i = written; i < value.Length; i++)
        {
            destination[i] = char.ToUpperInvariant(value[i]);
        }

        return index + value.Length;
    }

    // Lengths use 7 bits per char. '{' and '}' are remapped so framing can't create Redis hash tags.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int PutLength(Span<char> buffer, int index, int length)
    {
        var remaining = (uint)length;
        while (remaining >= 0x80)
        {
            buffer[index++] = EncodeLength((remaining & 0x7F) | 0x80);
            remaining >>= 7;
        }

        buffer[index] = EncodeLength(remaining);
        return index + 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static char EncodeLength(uint value)
        => value switch
        {
            '{' => '\u0100',
            '}' => '\u0101',
            _ => (char)value,
        };

    private static string EncodeInvalidUnicode(ReadOnlySpan<char> compositeId)
        => string.Concat(
            Base64Utf16Value,
            Convert.ToBase64String(MemoryMarshal.AsBytes(compositeId[1..])));

    private static bool IsWellFormedUnicode(ReadOnlySpan<char> value)
    {
        var index = 0;
        while (index < value.Length)
        {
            var relativeIndex = value[index..].IndexOfAnyInRange('\uD800', '\uDFFF');
            if (relativeIndex < 0)
            {
                return true;
            }

            index += relativeIndex;
            var current = value[index++];
            if (!char.IsHighSurrogate(current) ||
                index >= value.Length ||
                !char.IsLowSurrogate(value[index]))
            {
                return false;
            }

            index++;
        }

        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Reserve(int first, int second = 0)
    {
        if ((long)_length + first + second + EntryOverhead > _buffer.Length)
        {
            Grow((long)_length + first + second + EntryOverhead);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Grow(long required)
    {
        var rented = ArrayPool<char>.Shared.Rent(Math.Max(checked((int)required), (int)Math.Min(2L * _buffer.Length, Array.MaxLength)));
        WrittenSpan.CopyTo(rented);
        if (_rented is not null)
        {
            ArrayPool<char>.Shared.Return(_rented, clearArray: true);
        }

        _rented = rented;
        _buffer = rented;
    }
}
