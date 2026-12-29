// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text;
using System.Text.Json;

namespace Microsoft.AspNetCore.Components.WebAssembly.Infrastructure;

// Reads the root component payloads with Utf8JsonReader instead of System.Text.Json metadata. Generated metadata
// instantiates the serializer's generic types over ComponentMarker, ComponentMarkerKey, ComponentParameter and
// RootComponentOperationType, and ReadyToRun compiles a separate copy of that code for each value type.
// Like the source-generated context this replaces, property names match case-insensitively and unknown
// properties are skipped.
internal static class RootComponentJsonReader
{
    public static RootComponentOperationBatch ReadOperationBatch(string json)
    {
        var reader = CreateReader(json);
        ExpectToken(ref reader, JsonTokenType.StartObject);

        long batchId = 0;
        RootComponentOperation[]? operations = null;
        while (ReadPropertyName(ref reader, out var name))
        {
            if (Matches(name, "batchId"))
            {
                batchId = ReadInt64(ref reader);
            }
            else if (Matches(name, "operations"))
            {
                operations = ReadOperations(ref reader);
            }
            else
            {
                reader.Skip();
            }
        }

        EnsureEndOfInput(ref reader);
        return new RootComponentOperationBatch
        {
            BatchId = batchId,
            Operations = operations ?? throw new JsonException($"The root component operation batch is missing the required 'operations' property."),
        };
    }

    public static ComponentParameter[] ReadParameterDefinitions(string json)
    {
        var reader = CreateReader(json);
        ExpectToken(ref reader, JsonTokenType.StartArray);

        // A List<ComponentParameter> would be another value-type instantiation, so grow an array instead.
        var definitions = new ComponentParameter[4];
        var count = 0;
        while (Read(ref reader) != JsonTokenType.EndArray)
        {
            ExpectCurrentToken(ref reader, JsonTokenType.StartObject);
            var definition = new ComponentParameter();
            while (ReadPropertyName(ref reader, out var name))
            {
                if (Matches(name, "name"))
                {
                    definition.Name = ReadString(ref reader)!;
                }
                else if (Matches(name, "typeName"))
                {
                    definition.TypeName = ReadString(ref reader);
                }
                else if (Matches(name, "assembly"))
                {
                    definition.Assembly = ReadString(ref reader);
                }
                else
                {
                    reader.Skip();
                }
            }

            if (count == definitions.Length)
            {
                Array.Resize(ref definitions, count * 2);
            }

            definitions[count++] = definition;
        }

        EnsureEndOfInput(ref reader);
        Array.Resize(ref definitions, count);
        return definitions;
    }

    private static RootComponentOperation[]? ReadOperations(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        ExpectCurrentToken(ref reader, JsonTokenType.StartArray);
        var operations = new List<RootComponentOperation>();
        while (Read(ref reader) != JsonTokenType.EndArray)
        {
            ExpectCurrentToken(ref reader, JsonTokenType.StartObject);
            var operation = new RootComponentOperation();
            while (ReadPropertyName(ref reader, out var name))
            {
                if (Matches(name, "type"))
                {
                    operation.Type = ReadOperationType(ref reader);
                }
                else if (Matches(name, "ssrComponentId"))
                {
                    operation.SsrComponentId = ReadInt32(ref reader);
                }
                else if (Matches(name, "marker"))
                {
                    operation.Marker = ReadMarker(ref reader);
                }
                else
                {
                    reader.Skip();
                }
            }

            operations.Add(operation);
        }

        return operations.ToArray();
    }

    private static ComponentMarker? ReadMarker(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        ExpectCurrentToken(ref reader, JsonTokenType.StartObject);
        var marker = new ComponentMarker();
        while (ReadPropertyName(ref reader, out var name))
        {
            if (Matches(name, "type"))
            {
                marker.Type = ReadString(ref reader);
            }
            else if (Matches(name, "prerenderId"))
            {
                marker.PrerenderId = ReadString(ref reader);
            }
            else if (Matches(name, "key"))
            {
                marker.Key = ReadMarkerKey(ref reader);
            }
            else if (Matches(name, "sequence"))
            {
                marker.Sequence = reader.TokenType == JsonTokenType.Null ? null : ReadInt32(ref reader);
            }
            else if (Matches(name, "descriptor"))
            {
                marker.Descriptor = ReadString(ref reader);
            }
            else if (Matches(name, "assembly"))
            {
                marker.Assembly = ReadString(ref reader);
            }
            else if (Matches(name, "typeName"))
            {
                marker.TypeName = ReadString(ref reader);
            }
            else if (Matches(name, "parameterDefinitions"))
            {
                marker.ParameterDefinitions = ReadString(ref reader);
            }
            else if (Matches(name, "parameterValues"))
            {
                marker.ParameterValues = ReadString(ref reader);
            }
            else
            {
                reader.Skip();
            }
        }

        return marker;
    }

    private static ComponentMarkerKey? ReadMarkerKey(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        ExpectCurrentToken(ref reader, JsonTokenType.StartObject);
        var key = new ComponentMarkerKey();
        while (ReadPropertyName(ref reader, out var name))
        {
            if (Matches(name, "locationHash"))
            {
                key.LocationHash = ReadString(ref reader)!;
            }
            else if (Matches(name, "formattedComponentKey"))
            {
                key.FormattedComponentKey = ReadString(ref reader);
            }
            else
            {
                reader.Skip();
            }
        }

        return key;
    }

    // Accepts the names case-insensitively and integer values, like JsonStringEnumConverter.
    private static RootComponentOperationType ReadOperationType(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var value))
        {
            return (RootComponentOperationType)value;
        }

        var name = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        return name switch
        {
            _ when Matches(name, nameof(RootComponentOperationType.Add)) => RootComponentOperationType.Add,
            _ when Matches(name, nameof(RootComponentOperationType.Update)) => RootComponentOperationType.Update,
            _ when Matches(name, nameof(RootComponentOperationType.Remove)) => RootComponentOperationType.Remove,
            _ => throw new JsonException($"The JSON value could not be converted to {nameof(RootComponentOperationType)}."),
        };
    }

    private static Utf8JsonReader CreateReader(string json)
        => new(Encoding.UTF8.GetBytes(json));

    private static bool Matches(string? name, string expected)
        => string.Equals(name, expected, StringComparison.OrdinalIgnoreCase);

    // Advances to the next property and its value. Returns false at the end of the current object.
    private static bool ReadPropertyName(ref Utf8JsonReader reader, out string name)
    {
        if (Read(ref reader) == JsonTokenType.EndObject)
        {
            name = string.Empty;
            return false;
        }

        ExpectCurrentToken(ref reader, JsonTokenType.PropertyName);
        name = reader.GetString()!;
        Read(ref reader);
        return true;
    }

    private static JsonTokenType Read(ref Utf8JsonReader reader)
    {
        if (!reader.Read())
        {
            throw new JsonException("The JSON input ended unexpectedly.");
        }

        return reader.TokenType;
    }

    private static void ExpectToken(ref Utf8JsonReader reader, JsonTokenType expected)
    {
        Read(ref reader);
        ExpectCurrentToken(ref reader, expected);
    }

    private static void ExpectCurrentToken(ref Utf8JsonReader reader, JsonTokenType expected)
    {
        if (reader.TokenType != expected)
        {
            throw new JsonException($"Expected JSON token '{expected}' but found '{reader.TokenType}'.");
        }
    }

    private static string? ReadString(ref Utf8JsonReader reader)
        => reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.Null => null,
            _ => throw new JsonException($"Expected a JSON string but found '{reader.TokenType}'."),
        };

    private static int ReadInt32(ref Utf8JsonReader reader)
        => reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var value)
            ? value
            : throw new JsonException($"Expected a JSON number that fits in Int32 but found '{reader.TokenType}'.");

    private static long ReadInt64(ref Utf8JsonReader reader)
        => reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var value)
            ? value
            : throw new JsonException($"Expected a JSON number that fits in Int64 but found '{reader.TokenType}'.");

    private static void EnsureEndOfInput(ref Utf8JsonReader reader)
    {
        if (reader.Read())
        {
            throw new JsonException("The JSON input contains more than one top-level value.");
        }
    }
}
