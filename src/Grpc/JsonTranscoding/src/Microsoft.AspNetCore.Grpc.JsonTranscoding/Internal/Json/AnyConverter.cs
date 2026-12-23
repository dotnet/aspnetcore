// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Shared;
using Type = System.Type;

namespace Microsoft.AspNetCore.Grpc.JsonTranscoding.Internal.Json;

internal sealed class AnyConverter<TMessage> : SettingsConverterBase<TMessage> where TMessage : IMessage, new()
{
    internal const string AnyTypeUrlField = "@type";
    internal const string AnyWellKnownTypeValueField = "value";

    public AnyConverter(JsonContext context) : base(context)
    {
    }

    public override TMessage? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new InvalidOperationException("Expected an object for Any message.");
        }

        // The reader is positioned at the start of an Any object. There are two shapes:
        //
        // 1. A regular message. The payload message's own fields sit next to "@type":
        //    {
        //      "@type": "type.googleapis.com/transcoding.HelloRequest",
        //      "name": "In any!"
        //    }
        //
        // 2. A well-known type (Timestamp, Int32Value, Any, ...). The JSON representation of the payload is not an object,
        //    so it is stored in a "value" property:
        //    {
        //      "@type": "type.googleapis.com/google.protobuf.Int32Value",
        //      "value": 2147483647
        //    }
        //
        // The payload type is only known after "@type" is read, and "@type" can appear anywhere in the object.
        // Instead of copying the object into a JsonDocument, scan it once using copies of the reader (Utf8JsonReader is a struct)
        // to remember where the interesting values are. Nested Any messages then don't each hold their own copy of the subtree.
        // As with JsonElement.TryGetProperty, the last property wins if a name is duplicated.

        // Reader at the start of the Any object. Used to deserialize the payload for regular messages, which includes the "@type" property.
        var objectReader = reader;

        // Reader that advances through the object while scanning. When the scan finishes it becomes the caller's reader, positioned at the closing '}'.
        var scanReader = reader;
        var objectDepth = reader.CurrentDepth;

        // Whether an "@type" property was found, and a reader positioned on its string value.
        var hasTypeUrl = false;
        var typeUrlReader = default(Utf8JsonReader);

        // Whether a "value" property was found, and a reader positioned on its value (the first token of the payload).
        // Only used when the payload is a well-known type.
        var hasValue = false;
        var valueReader = default(Utf8JsonReader);
        while (true)
        {
            if (!scanReader.Read())
            {
                throw new JsonException("Unexpected end of JSON while reading Any message.");
            }

            if (scanReader.TokenType == JsonTokenType.EndObject && scanReader.CurrentDepth == objectDepth)
            {
                break;
            }

            if (scanReader.TokenType != JsonTokenType.PropertyName)
            {
                throw new InvalidOperationException($"Unexpected token type: {scanReader.TokenType}");
            }

            var isTypeUrl = scanReader.ValueTextEquals(AnyTypeUrlField);
            var isValue = !isTypeUrl && scanReader.ValueTextEquals(AnyWellKnownTypeValueField);

            if (!scanReader.Read())
            {
                throw new JsonException("Unexpected end of JSON while reading Any message.");
            }

            if (isTypeUrl)
            {
                hasTypeUrl = true;
                typeUrlReader = scanReader;
            }
            else if (isValue)
            {
                hasValue = true;
                valueReader = scanReader;
            }

            if (!scanReader.TrySkip())
            {
                throw new JsonException("Unexpected end of JSON while reading Any message.");
            }
        }

        reader = scanReader;

        if (!hasTypeUrl)
        {
            throw new InvalidOperationException("Any message with no @type.");
        }

        var typeUrl = typeUrlReader.GetString();
        var typeName = Any.GetTypeName(typeUrl);

        var descriptor = Context.TypeRegistry.Find(typeName);
        if (descriptor == null)
        {
            throw new InvalidOperationException($"Type registry has no descriptor for type name '{typeName}'.");
        }

        // Ensure the payload descriptor is registered. It's possible the payload type isn't in a proto referenced by the service, and is only in the user-specified TypeRegistry.
        // There isn't a way to enumerate the contents of the TypeRegistry so we have to ensure the descriptor is present every time.
        Context.DescriptorRegistry.RegisterFileDescriptor(descriptor.File);

        IMessage data;
        if (ServiceDescriptorHelpers.IsWellKnownType(descriptor))
        {
            if (!hasValue)
            {
                throw new InvalidOperationException($"Expected '{AnyWellKnownTypeValueField}' property for well-known type Any body.");
            }

            data = (IMessage)JsonSerializer.Deserialize(ref valueReader, descriptor.ClrType, options)!;
        }
        else
        {
            data = (IMessage)JsonSerializer.Deserialize(ref objectReader, descriptor.ClrType, options)!;
        }

        var message = new TMessage();
        message.Descriptor.Fields[Any.TypeUrlFieldNumber].Accessor.SetValue(message, typeUrl);
        message.Descriptor.Fields[Any.ValueFieldNumber].Accessor.SetValue(message, data.ToByteString());

        return message;
    }

    public override void Write(Utf8JsonWriter writer, TMessage value, JsonSerializerOptions options)
    {
        var typeUrl = (string)value.Descriptor.Fields[Any.TypeUrlFieldNumber].Accessor.GetValue(value);
        var data = (ByteString)value.Descriptor.Fields[Any.ValueFieldNumber].Accessor.GetValue(value);
        var typeName = Any.GetTypeName(typeUrl);
        var descriptor = Context.TypeRegistry.Find(typeName);
        if (descriptor == null)
        {
            throw new InvalidOperationException($"Type registry has no descriptor for type name '{typeName}'.");
        }

        // Ensure the payload descriptor is registered. It's possible the payload type isn't in a proto referenced by the service, and is only in the user-specified TypeRegistry.
        // There isn't a way to enumerate the contents of the TypeRegistry so we have to ensure the descriptor is present every time.
        Context.DescriptorRegistry.RegisterFileDescriptor(descriptor.File);
        
        var valueMessage = descriptor.Parser.ParseFrom(data);
        writer.WriteStartObject();
        writer.WriteString(AnyTypeUrlField, typeUrl);

        if (ServiceDescriptorHelpers.IsWellKnownType(descriptor))
        {
            writer.WritePropertyName(AnyWellKnownTypeValueField);
            if (ServiceDescriptorHelpers.IsWrapperType(descriptor))
            {
                var wrappedValue = valueMessage.Descriptor.Fields[JsonConverterHelper.WrapperValueFieldNumber].Accessor.GetValue(valueMessage);
                JsonSerializer.Serialize(writer, wrappedValue, wrappedValue.GetType(), options);
            }
            else
            {
                JsonSerializer.Serialize(writer, valueMessage, valueMessage.GetType(), options);
            }
        }
        else
        {
            WriteMessageFields(writer, valueMessage, Context.Settings, options);
        }

        writer.WriteEndObject();
    }

    internal static void WriteMessageFields(Utf8JsonWriter writer, IMessage message, GrpcJsonSettings settings, JsonSerializerOptions options)
    {
        var fields = message.Descriptor.Fields;

        foreach (var field in fields.InFieldNumberOrder())
        {
            var accessor = field.Accessor;
            var value = accessor.GetValue(message);
            if (!JsonConverterHelper.ShouldFormatFieldValue(message, field, value, !settings.IgnoreDefaultValues))
            {
                continue;
            }

            writer.WritePropertyName(accessor.Descriptor.JsonName);
            JsonSerializer.Serialize(writer, value, value.GetType(), options);
        }
    }
}
