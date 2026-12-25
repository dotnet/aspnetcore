// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Microsoft.JSInterop.Infrastructure;

internal sealed class ByteArrayJsonConverter : JsonConverter<byte[]>
{
    // Unique identifier for serializing byte arrays.
    private int _byteArrayId;

    [ThreadStatic]
    private static (Utf8JsonWriter? Writer, List<(JSRuntime Runtime, int Id, byte[] Data)>? ByteArrays) _pendingResult;

    internal static readonly JsonEncodedText ByteArrayRefKey = JsonEncodedText.Encode("__byte[]");

    public ByteArrayJsonConverter(JSRuntime jSRuntime)
    {
        JSRuntime = jSRuntime;
    }

    public JSRuntime JSRuntime { get; }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "We expect application code is configured to ensure return types of JSInvokable methods are retained.")]
    internal static string SerializeResult(JSRuntime jsRuntime, object? value)
    {
        var options = jsRuntime.JsonSerializerOptions;
        using var buffer = new PooledArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
        {
            Encoder = options.Encoder,
            Indented = options.WriteIndented,
            IndentCharacter = options.IndentCharacter,
            IndentSize = options.IndentSize,
            MaxDepth = options.MaxDepth is 0 ? 64 : options.MaxDepth,
            NewLine = options.NewLine,
            SkipValidation = true,
        });
        var previousResult = _pendingResult;
        List<(JSRuntime Runtime, int Id, byte[] Data)>? byteArrays;
        string result;
        try
        {
            _pendingResult = (writer, null);
            JsonSerializer.Serialize(writer, value, options);
            result = Encoding.UTF8.GetString(buffer.WrittenSpan);
            byteArrays = _pendingResult.ByteArrays;
        }
        finally
        {
            _pendingResult = previousResult;
        }

        if (byteArrays is not null)
        {
            foreach (var (runtime, id, data) in byteArrays)
            {
                runtime.SendByteArray(id, data);
            }
        }

        return result;
    }

    public override byte[]? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        // For back-compat reasons, try reading the input as a base-64 encoded string at first.
        if (reader.TokenType == JsonTokenType.String && reader.TryGetBytesFromBase64(out var bytes))
        {
            return bytes;
        }

        if (JSRuntime.ByteArraysToBeRevived.Count == 0)
        {
            throw new JsonException("JSON serialization is attempting to deserialize an unexpected byte array.");
        }

        int byteArrayRef;

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException($"Unexpected JSON Token {reader.TokenType}, expected 'StartObject'.");
        }

        if (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            if (!reader.ValueTextEquals(ByteArrayRefKey.EncodedUtf8Bytes))
            {
                throw new JsonException($"Unexpected JSON Property {reader.GetString()}.");
            }
            else if (!reader.Read() || reader.TokenType != JsonTokenType.Number)
            {
                throw new JsonException($"Unexpected JSON Token {reader.TokenType}, expected 'Number'.");
            }
            else if (!reader.TryGetInt32(out byteArrayRef))
            {
                throw new JsonException($"Unexpected number, expected 32-bit integer.");
            }
        }
        else
        {
            throw new JsonException($"Unexpected JSON Token {reader.TokenType}, expected 'PropertyName'.");
        }

        if (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            throw new JsonException($"Unexpected JSON Token {reader.TokenType}, expected 'EndObject'.");
        }

        if (byteArrayRef >= JSRuntime.ByteArraysToBeRevived.Count || byteArrayRef < 0)
        {
            throw new JsonException($"Byte array {byteArrayRef} not found.");
        }

        var byteArray = JSRuntime.ByteArraysToBeRevived.Buffer[byteArrayRef];
        return byteArray;
    }

    public override void Write(Utf8JsonWriter writer, byte[] value, JsonSerializerOptions options)
    {
        var id = Interlocked.Increment(ref _byteArrayId);

        if (ReferenceEquals(writer, _pendingResult.Writer))
        {
            (_pendingResult.ByteArrays ??= new()).Add((JSRuntime, id, value.AsSpan().ToArray()));
        }
        else
        {
            JSRuntime.SendByteArray(id, value);
        }

        writer.WriteStartObject();
        writer.WriteNumber(ByteArrayRefKey, id);
        writer.WriteEndObject();
    }
}
