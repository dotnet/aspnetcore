// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Text.Json;
using Example.Hello;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using Google.Protobuf.WellKnownTypes;
using Grpc.Shared;
using Microsoft.AspNetCore.Grpc.JsonTranscoding.Internal;
using Microsoft.AspNetCore.Grpc.JsonTranscoding.Internal.Json;
using Microsoft.AspNetCore.Grpc.JsonTranscoding.Tests.Infrastructure;
using Microsoft.AspNetCore.Grpc.JsonTranscoding.Tests.TestObjects.ProtobufMessages;
using Transcoding;
using Xunit.Abstractions;

namespace Microsoft.AspNetCore.Grpc.JsonTranscoding.Tests.ConverterTests;

public class JsonConverterReadTests
{
    private readonly ITestOutputHelper _output;

    public JsonConverterReadTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void NonJsonName()
    {
        var json = @"{
  ""hiding_field_name"": ""A field name""
}";

        var m = AssertReadJson<HelloRequest>(json);
        Assert.Equal("A field name", m.HidingFieldName);
    }

    [Fact]
    public void HidingJsonName()
    {
        var json = @"{
  ""field_name"": ""A field name""
}";

        var m = AssertReadJson<HelloRequest>(json);
        Assert.Equal("", m.FieldName);
        Assert.Equal("A field name", m.HidingFieldName);
    }

    [Fact]
    public void JsonCustomizedName()
    {
        var json = @"{
  ""json_customized_name"": ""A field name""
}";

        var m = AssertReadJson<HelloRequest>(json);
        Assert.Equal("A field name", m.FieldName);
    }

    [Fact]
    public void NonJsonName_CaseInsensitive()
    {
        var json = @"{
  ""HIDING_FIELD_NAME"": ""A field name""
}";

        var m = AssertReadJson<HelloRequest>(json, serializeOld: false, settings: new GrpcJsonSettings { PropertyNameCaseInsensitive = true });
        Assert.Equal("A field name", m.HidingFieldName);
    }

    [Fact]
    public void HidingJsonName_CaseInsensitive()
    {
        var json = @"{
  ""FIELD_NAME"": ""A field name""
}";

        var m = AssertReadJson<HelloRequest>(json, serializeOld: false, settings: new GrpcJsonSettings { PropertyNameCaseInsensitive = true });
        Assert.Equal("", m.FieldName);
        Assert.Equal("A field name", m.HidingFieldName);
    }

    [Fact]
    public void JsonCustomizedName_CaseInsensitive()
    {
        var json = @"{
  ""JSON_CUSTOMIZED_NAME"": ""A field name""
}";

        var m = AssertReadJson<HelloRequest>(json, serializeOld: false, settings: new GrpcJsonSettings { PropertyNameCaseInsensitive = true });
        Assert.Equal("A field name", m.FieldName);
    }

    [Fact]
    public void ReadObjectProperties()
    {
        var json = @"{
  ""name"": ""test"",
  ""age"": 1
}";

        AssertReadJson<HelloRequest>(json);
    }

    [Fact]
    public void ReadNullStringProperty()
    {
        var json = @"{
  ""name"": null
}";

        AssertReadJson<HelloRequest>(json);
    }

    [Fact]
    public void ReadNullIntProperty()
    {
        var json = @"{
  ""age"": null
}";

        AssertReadJson<HelloRequest>(json);
    }

    [Fact]
    public void ReadNullProperties()
    {
        var json = @"{
  ""age"": null,
  ""nullValue"": null,
  ""json_customized_name"": null,
  ""field_name"": null,
  ""oneof_name1"": null,
  ""sub"": null,
  ""timestamp_value"": null
}";

        AssertReadJson<HelloRequest>(json);
    }

    [Fact]
    public void RepeatedStrings()
    {
        var json = @"{
  ""name"": ""test"",
  ""repeatedStrings"": [
    ""One"",
    ""Two"",
    ""Three""
  ]
}";

        AssertReadJson<HelloRequest>(json);
    }

    [Fact]
    public void Struct_NullProperty()
    {
        var json = @"{ ""prop"": null }";

        AssertReadJson<Struct>(json);
    }

    [Fact]
    public void Value_Null()
    {
        var json = "null";

        AssertReadJson<Value>(json);
    }

    [Fact]
    public void Value_Integer()
    {
        var json = "1";

        AssertReadJson<Value>(json);
    }

    [Fact]
    public void Value_String()
    {
        var json = @"""string!""";

        AssertReadJson<Value>(json);
    }

    [Fact]
    public void Value_Boolean()
    {
        var json = "true";

        AssertReadJson<Value>(json);
    }

    [Fact]
    public void DataTypes_DefaultValues()
    {
        var json = @"{
  ""singleInt32"": 0,
  ""singleInt64"": ""0"",
  ""singleUint32"": 0,
  ""singleUint64"": ""0"",
  ""singleSint32"": 0,
  ""singleSint64"": ""0"",
  ""singleFixed32"": 0,
  ""singleFixed64"": ""0"",
  ""singleSfixed32"": 0,
  ""singleSfixed64"": ""0"",
  ""singleFloat"": 0,
  ""singleDouble"": 0,
  ""singleBool"": false,
  ""singleString"": """",
  ""singleBytes"": """",
  ""singleEnum"": ""NESTED_ENUM_UNSPECIFIED""
}";

        var serviceDescriptorRegistry = new DescriptorRegistry();
        serviceDescriptorRegistry.RegisterFileDescriptor(JsonTranscodingGreeter.Descriptor.File);

        AssertReadJson<HelloRequest.Types.DataTypes>(json, descriptorRegistry: serviceDescriptorRegistry);
    }

    [Fact]
    public void DataTypes_NullValues()
    {
        var json = @"{
  ""singleInt32"": null,
  ""singleInt64"": null,
  ""singleUint32"": null,
  ""singleUint64"": null,
  ""singleSint32"": null,
  ""singleSint64"": null,
  ""singleFixed32"": null,
  ""singleFixed64"": null,
  ""singleSfixed32"": null,
  ""singleSfixed64"": null,
  ""singleFloat"": null,
  ""singleDouble"": null,
  ""singleBool"": null,
  ""singleString"": null,
  ""singleBytes"": null,
  ""singleEnum"": null
}";

        var serviceDescriptorRegistry = new DescriptorRegistry();
        serviceDescriptorRegistry.RegisterFileDescriptor(JsonTranscodingGreeter.Descriptor.File);

        AssertReadJson<HelloRequest.Types.DataTypes>(json, descriptorRegistry: serviceDescriptorRegistry);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(100)]
    public void Enum_ReadNumber(int value)
    {
        var json = @"{ ""singleEnum"": " + value + " }";

        AssertReadJson<HelloRequest.Types.DataTypes>(json);
    }

    [Theory]
    [InlineData("FOO", HelloRequest.Types.DataTypes.Types.NestedEnum.Foo)]
    [InlineData("BAR", HelloRequest.Types.DataTypes.Types.NestedEnum.Bar)]
    [InlineData("NEG", HelloRequest.Types.DataTypes.Types.NestedEnum.Neg)]
    public void Enum_ReadString(string value, HelloRequest.Types.DataTypes.Types.NestedEnum expectedValue)
    {
        var serviceDescriptorRegistry = new DescriptorRegistry();
        serviceDescriptorRegistry.RegisterFileDescriptor(JsonTranscodingGreeter.Descriptor.File);

        var json = @$"{{ ""singleEnum"": ""{value}"" }}";

        var result = AssertReadJson<HelloRequest.Types.DataTypes>(json, descriptorRegistry: serviceDescriptorRegistry);
        Assert.Equal(expectedValue, result.SingleEnum);
    }

    [Theory]
    [InlineData("UNSPECIFIED", PrefixEnumType.Types.PrefixEnum.Unspecified)]
    [InlineData("PREFIX_ENUM_UNSPECIFIED", PrefixEnumType.Types.PrefixEnum.Unspecified)]
    [InlineData("FOO", PrefixEnumType.Types.PrefixEnum.Foo)]
    [InlineData("PREFIX_ENUM_FOO", PrefixEnumType.Types.PrefixEnum.Foo)]
    [InlineData("BAR", PrefixEnumType.Types.PrefixEnum.Bar)]
    public void Enum_RemovePrefix_ReadString(string value, PrefixEnumType.Types.PrefixEnum expectedValue)
    {
        var serviceDescriptorRegistry = new DescriptorRegistry();
        serviceDescriptorRegistry.RegisterFileDescriptor(JsonTranscodingGreeter.Descriptor.File);

        var json = @$"{{ ""singleEnum"": ""{value}"" }}";

        var result = AssertReadJson<PrefixEnumType>(json, descriptorRegistry: serviceDescriptorRegistry, serializeOld: false, settings: new GrpcJsonSettings { RemoveEnumPrefix = true });
        Assert.Equal(expectedValue, result.SingleEnum);
    }

    [Theory]
    [InlineData("UNSPECIFIED", CollisionPrefixEnumType.Types.CollisionPrefixEnum.Unspecified)]
    [InlineData("COLLISION_PREFIX_ENUM_UNSPECIFIED", CollisionPrefixEnumType.Types.CollisionPrefixEnum.Unspecified)]
    [InlineData("FOO", CollisionPrefixEnumType.Types.CollisionPrefixEnum.Foo)]
    [InlineData("COLLISION_PREFIX_ENUM_FOO", CollisionPrefixEnumType.Types.CollisionPrefixEnum.CollisionPrefixEnumFoo)] // Match exact rather than fallback.
    [InlineData("COLLISION_PREFIX_ENUM_COLLISION_PREFIX_ENUM_FOO", CollisionPrefixEnumType.Types.CollisionPrefixEnum.CollisionPrefixEnumFoo)]
    public void Enum_RemovePrefix_Collision_ReadString(string value, CollisionPrefixEnumType.Types.CollisionPrefixEnum expectedValue)
    {
        var serviceDescriptorRegistry = new DescriptorRegistry();
        serviceDescriptorRegistry.RegisterFileDescriptor(JsonTranscodingGreeter.Descriptor.File);

        var json = @$"{{ ""singleEnum"": ""{value}"" }}";

        var result = AssertReadJson<CollisionPrefixEnumType>(json, descriptorRegistry: serviceDescriptorRegistry, serializeOld: false, settings: new GrpcJsonSettings { RemoveEnumPrefix = true });
        Assert.Equal(expectedValue, result.SingleEnum);
    }

    [Fact]
    public void Enum_ReadString_NotAllowedValue()
    {
        var serviceDescriptorRegistry = new DescriptorRegistry();
        serviceDescriptorRegistry.RegisterFileDescriptor(JsonTranscodingGreeter.Descriptor.File);

        var json = @"{ ""singleEnum"": ""INVALID"" }";

        AssertReadJsonError<HelloRequest.Types.DataTypes>(json, ex => Assert.Equal(@"Error converting value ""INVALID"" to enum type Transcoding.HelloRequest+Types+DataTypes+Types+NestedEnum.", ex.Message), descriptorRegistry: serviceDescriptorRegistry, deserializeOld: false);
    }

    [Fact]
    public void Timestamp_Nested()
    {
        var json = @"{ ""timestampValue"": ""2020-12-01T00:30:00Z"" }";

        AssertReadJson<HelloRequest>(json);
    }

    [Fact]
    public void Duration_Nested()
    {
        var json = @"{ ""durationValue"": ""43200s"" }";

        AssertReadJson<HelloRequest>(json);
    }

    [Fact]
    public void Value_Nested()
    {
        var json = @"{
  ""valueValue"": {
    ""enabled"": true,
    ""metadata"": [
      ""value1"",
      ""value2""
    ]
  }
}";

        AssertReadJson<HelloRequest>(json);
    }

    [Fact]
    public void Value_Root()
    {
        var json = @"{
  ""enabled"": true,
  ""metadata"": [
    ""value1"",
    ""value2""
  ]
}";

        AssertReadJson<Value>(json);
    }

    [Fact]
    public void Struct_Nested()
    {
        var json = @"{
  ""structValue"": {
    ""enabled"": true,
    ""metadata"": [
      ""value1"",
      ""value2""
    ]
  }
}";

        AssertReadJson<HelloRequest>(json);
    }

    [Fact]
    public void Struct_Root()
    {
        var json = @"{
  ""enabled"": true,
  ""metadata"": [
    ""value1"",
    ""value2""
  ]
}";

        AssertReadJson<Struct>(json);
    }

    [Fact]
    public void ListValue_Nested()
    {
        var json = @"{
  ""listValue"": [
    true,
    ""value1"",
    ""value2""
  ]
}";

        AssertReadJson<HelloRequest>(json);
    }

    [Fact]
    public void ListValue_Root()
    {
        var json = @"[
  true,
  ""value1"",
  ""value2""
]";

        AssertReadJson<ListValue>(json);
    }

    [Fact]
    public void Int64_ReadNumber()
    {
        var json = @"{
  ""singleInt64"": 1,
  ""singleUint64"": 2,
  ""singleSint64"": 3,
  ""singleFixed64"": 4,
  ""singleSfixed64"": 5
}";

        AssertReadJson<HelloRequest.Types.DataTypes>(json);
    }

    [Fact]
    public void RepeatedDoubleValues()
    {
        var json = @"{
  ""repeatedDoubleValues"": [
    1,
    1.1
  ]
}";

        AssertReadJson<HelloRequest>(json);
    }

    [Fact]
    public void Any()
    {
        var json = @"{
  ""@type"": ""type.googleapis.com/transcoding.HelloRequest"",
  ""name"": ""In any!""
}";

        var any = AssertReadJson<Any>(json);
        var helloRequest = any.Unpack<HelloRequest>();
        Assert.Equal("In any!", helloRequest.Name);
    }

    [Fact]
    public void Any_WellKnownType_Timestamp()
    {
        var json = @"{
  ""@type"": ""type.googleapis.com/google.protobuf.Timestamp"",
  ""value"": ""1970-01-01T00:00:00Z""
}";

        var any = AssertReadJson<Any>(json);
        var timestamp = any.Unpack<Timestamp>();
        Assert.Equal(DateTimeOffset.UnixEpoch, timestamp.ToDateTimeOffset());
    }

    [Fact]
    public void Any_WellKnownType_Int32()
    {
        var json = @"{
  ""@type"": ""type.googleapis.com/google.protobuf.Int32Value"",
  ""value"": 2147483647
}";

        var any = AssertReadJson<Any>(json);
        var value = any.Unpack<Int32Value>();
        Assert.Equal(2147483647, value.Value);
    }

    [Fact]
    public void Any_TypeAfterFields()
    {
        var json = @"{
  ""name"": ""In any!"",
  ""@type"": ""type.googleapis.com/transcoding.HelloRequest""
}";

        var any = AssertReadJson<Any>(json);
        var helloRequest = any.Unpack<HelloRequest>();
        Assert.Equal("In any!", helloRequest.Name);
    }

    [Fact]
    public void Any_EscapedPropertyNames()
    {
        var json = @"{
  ""\u0040type"": ""type.googleapis.com/google.protobuf.Int32Value"",
  ""\u0076alue"": 2147483647
}";

        var any = AssertReadJson<Any>(json, serializeOld: false);
        var value = any.Unpack<Int32Value>();
        Assert.Equal(2147483647, value.Value);
    }

    [Fact]
    public void Any_WellKnownType_ValueBeforeType()
    {
        var json = @"{
  ""value"": 2147483647,
  ""@type"": ""type.googleapis.com/google.protobuf.Int32Value""
}";

        var any = AssertReadJson<Any>(json);
        var value = any.Unpack<Int32Value>();
        Assert.Equal(2147483647, value.Value);
    }

    [Fact]
    public void Any_WellKnownType_ExtraProperties()
    {
        var json = @"{
  ""extra"": { ""@type"": ""ignored"", ""value"": [1, 2, { ""a"": 3 }] },
  ""@type"": ""type.googleapis.com/google.protobuf.Int32Value"",
  ""value"": 2147483647,
  ""other"": [ ""ignored"" ]
}";

        var any = AssertReadJson<Any>(json, serializeOld: false);
        var value = any.Unpack<Int32Value>();
        Assert.Equal(2147483647, value.Value);
    }

    [Fact]
    public void Any_NestedMessageWithOwnAny_OuterTypeUsed()
    {
        var json = @"{
  ""name"": ""outer"",
  ""@type"": ""type.googleapis.com/transcoding.HelloRequest"",
  ""anyMessage"": {
    ""@type"": ""type.googleapis.com/transcoding.HelloRequest"",
    ""name"": ""inner""
  }
}";

        var any = AssertReadJson<Any>(json);
        Assert.Equal("type.googleapis.com/transcoding.HelloRequest", any.TypeUrl);

        var outer = any.Unpack<HelloRequest>();
        Assert.Equal("outer", outer.Name);
        Assert.Equal("inner", outer.AnyMessage.Unpack<HelloRequest>().Name);
    }

    [Fact]
    public void Any_NestedAny()
    {
        var json = @"{
  ""@type"": ""type.googleapis.com/google.protobuf.Any"",
  ""value"": {
    ""@type"": ""type.googleapis.com/transcoding.HelloRequest"",
    ""name"": ""In nested any!""
  }
}";

        var any = AssertReadJson<Any>(json);
        var helloRequest = any.Unpack<Any>().Unpack<HelloRequest>();
        Assert.Equal("In nested any!", helloRequest.Name);
    }

    [Fact]
    public void Any_NestedAny_WithAnyField()
    {
        var json = @"{
  ""name"": ""request"",
  ""anyMessage"": {
    ""@type"": ""type.googleapis.com/google.protobuf.Any"",
    ""value"": {
      ""@type"": ""type.googleapis.com/transcoding.HelloRequest"",
      ""name"": ""In nested any!""
    }
  }
}";

        var request = AssertReadJson<HelloRequest>(json);
        Assert.Equal("request", request.Name);
        Assert.Equal("In nested any!", request.AnyMessage.Unpack<Any>().Unpack<HelloRequest>().Name);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(20)]
    [InlineData(50)]
    public void Any_DeeplyNestedAny(int levels)
    {
        var json = CreateNestedAnyJson(levels, "deepest");

        var any = AssertReadJson<Any>(json);
        for (var i = 1; i < levels; i++)
        {
            Assert.Equal("type.googleapis.com/google.protobuf.Any", any.TypeUrl);
            any = any.Unpack<Any>();
        }

        Assert.Equal("deepest", any.Unpack<HelloRequest>().Name);
    }

    [Fact]
    public void Any_NestedAny_ExceedsMaxDepth()
    {
        var json = CreateNestedAnyJson(100, "deepest");

        AssertReadJsonError<Any>(json, ex => Assert.IsType<JsonException>(ex), deserializeOld: false);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public async Task Any_NestedAny_Stream_SmallReads(int bytesPerRead)
    {
        var json = CreateNestedAnyJson(10, "streamed");

        var descriptorRegistry = new DescriptorRegistry();
        descriptorRegistry.RegisterFileDescriptor(Google.Protobuf.WellKnownTypes.Any.Descriptor.File);
        var typeRegistry = TypeRegistry.FromFiles(HelloRequest.Descriptor.File, Timestamp.Descriptor.File);
        var options = CreateSerializerOptions(settings: null, typeRegistry, descriptorRegistry);

        using var stream = new SmallReadStream(System.Text.Encoding.UTF8.GetBytes(json), bytesPerRead);
        var any = (await JsonSerializer.DeserializeAsync<Any>(stream, options))!;

        for (var i = 1; i < 10; i++)
        {
            any = any.Unpack<Any>();
        }

        Assert.Equal("streamed", any.Unpack<HelloRequest>().Name);
    }

    [Fact]
    public void Any_DuplicateType_LastWins()
    {
        var json = @"{
  ""@type"": ""type.googleapis.com/google.protobuf.Int32Value"",
  ""@type"": ""type.googleapis.com/google.protobuf.StringValue"",
  ""value"": ""last""
}";

        var any = AssertReadJson<Any>(json, serializeOld: false);
        Assert.Equal("type.googleapis.com/google.protobuf.StringValue", any.TypeUrl);
        Assert.Equal("last", any.Unpack<StringValue>().Value);
    }

    [Fact]
    public void Any_DuplicateValue_LastWins()
    {
        var json = @"{
  ""@type"": ""type.googleapis.com/google.protobuf.Int32Value"",
  ""value"": 1,
  ""value"": 2
}";

        var any = AssertReadJson<Any>(json, serializeOld: false);
        Assert.Equal(2, any.Unpack<Int32Value>().Value);
    }

    [Fact]
    public void Any_MissingType_Error()
    {
        var json = @"{
  ""name"": ""In any!""
}";

        AssertReadJsonError<Any>(json, ex => Assert.Equal("Any message with no @type.", ex.Message), deserializeOld: false);
    }

    [Fact]
    public void Any_NestedTypeOnly_Error()
    {
        var json = @"{
  ""inner"": { ""@type"": ""type.googleapis.com/transcoding.HelloRequest"" }
}";

        AssertReadJsonError<Any>(json, ex => Assert.Equal("Any message with no @type.", ex.Message), deserializeOld: false);
    }

    [Fact]
    public void Any_UnknownType_Error()
    {
        var json = @"{
  ""@type"": ""type.googleapis.com/unknown.Type""
}";

        AssertReadJsonError<Any>(json, ex => Assert.Equal("Type registry has no descriptor for type name 'unknown.Type'.", ex.Message), deserializeOld: false);
    }

    [Fact]
    public void Any_WellKnownType_MissingValue_Error()
    {
        var json = @"{
  ""@type"": ""type.googleapis.com/google.protobuf.Int32Value""
}";

        AssertReadJsonError<Any>(json, ex => Assert.Equal("Expected 'value' property for well-known type Any body.", ex.Message), deserializeOld: false);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("\"type.googleapis.com/transcoding.HelloRequest\"")]
    [InlineData("1")]
    public void Any_NotAnObject_Error(string json)
    {
        AssertReadJsonError<Any>(json, ex => Assert.IsType<InvalidOperationException>(ex), deserializeOld: false);
    }

    [Fact]
    public void Any_IncompleteObject_Error()
    {
        var json = @"{ ""@type"": ""type.googleapis.com/transcoding.HelloRequest"", ""name"": ""In any!""";

        AssertReadJsonError<Any>(json, ex => Assert.IsType<JsonException>(ex), deserializeOld: false);
    }

    [Fact]
    public void MapMessages()
    {
        var json = @"{
  ""mapMessage"": {
    ""name1"": {
      ""subfield"": ""value1""
    },
    ""name2"": {
      ""subfield"": ""value2""
    }
  }
}";

        AssertReadJson<HelloRequest>(json);
    }

    [Fact]
    public void MapMessages_CaseInsensitive()
    {
        var json = @"{
  ""mapMessage"": {
    ""name1"": {
      ""SUBFIELD"": ""value1""
    },
    ""name2"": {
      ""SUBFIELD"": ""value2""
    }
  }
}";

        AssertReadJson<HelloRequest>(json, serializeOld: false, settings: new GrpcJsonSettings { PropertyNameCaseInsensitive = true });
    }

    [Fact]
    public void MapKeyBool()
    {
        var json = @"{
  ""mapKeybool"": {
    ""true"": ""value1"",
    ""false"": ""value2""
  }
}";

        AssertReadJson<HelloRequest>(json);
    }

    [Fact]
    public void MapKeyBool_CaseInsensitive()
    {
        var json = @"{
  ""mapKeybool"": {
    ""TRUE"": ""value1"",
    ""FALSE"": ""value2""
  }
}";

        // Note: JSON property names here are keys in a dictionary, not fields. So FieldNamesCaseInsensitive doesn't apply.
        // The new serializer supports converting true/false to boolean keys while ignoring case.
        AssertReadJson<HelloRequest>(json, serializeOld: false);
    }

    [Fact]
    public void MapKeyInt()
    {
        var json = @"{
  ""mapKeyint"": {
    ""-1"": ""value1"",
    ""0"": ""value3""
  }
}";

        AssertReadJson<HelloRequest>(json);
    }

    [Fact]
    public void OneOf_Success()
    {
        var json = @"{
  ""oneofName1"": ""test""
}";

        AssertReadJson<HelloRequest>(json);
    }

    [Fact]
    public void OneOf_CaseInsensitive_Success()
    {
        var json = @"{
  ""ONEOFNAME1"": ""test""
}";

        AssertReadJson<HelloRequest>(json, serializeOld: false, settings: new GrpcJsonSettings { PropertyNameCaseInsensitive = true });
    }

    [Fact]
    public void OneOf_Failure()
    {
        var json = @"{
  ""oneofName1"": ""test"",
  ""oneofName2"": ""test""
}";

        AssertReadJsonError<HelloRequest>(json, ex => Assert.Equal("Multiple values specified for oneof oneof_test", ex.Message.TrimEnd('.')));
    }

    [Fact]
    public void OneOf_CaseInsensitive_Failure()
    {
        var json = @"{
  ""ONEOFNAME1"": ""test"",
  ""ONEOFNAME2"": ""test""
}";

        AssertReadJsonError<HelloRequest>(json, ex => Assert.Equal("Multiple values specified for oneof oneof_test", ex.Message.TrimEnd('.')), deserializeOld: false, settings: new GrpcJsonSettings { PropertyNameCaseInsensitive = true });
    }

    [Fact]
    public void NullableWrappers_NaN()
    {
        var json = @"{
  ""doubleValue"": ""NaN""
}";

        AssertReadJson<HelloRequest.Types.Wrappers>(json);
    }

    [Fact]
    public void NullableWrappers_Null()
    {
        var json = @"{
  ""stringValue"": null,
  ""int32Value"": null,
  ""int64Value"": null,
  ""floatValue"": null,
  ""doubleValue"": null,
  ""boolValue"": null,
  ""uint32Value"": null,
  ""uint64Value"": null,
  ""bytesValue"": null
}";

        AssertReadJson<HelloRequest.Types.Wrappers>(json);
    }

    [Fact]
    public void NullableWrappers()
    {
        var json = @"{
  ""stringValue"": ""A string"",
  ""int32Value"": 1,
  ""int64Value"": ""2"",
  ""floatValue"": 1.2,
  ""doubleValue"": 1.1,
  ""boolValue"": true,
  ""uint32Value"": 3,
  ""uint64Value"": ""4"",
  ""bytesValue"": ""SGVsbG8gd29ybGQ=""
}";

        var result = AssertReadJson<HelloRequest.Types.Wrappers>(json);
        Assert.Equal("A string", result.StringValue);
    }

    [Fact]
    public void NullableWrappers_CaseInsensitive()
    {
        var json = @"{
  ""STRINGVALUE"": ""A string"",
  ""INT32VALUE"": 1,
  ""INT64VALUE"": ""2"",
  ""FLOATVALUE"": 1.2,
  ""DOUBLEVALUE"": 1.1,
  ""BOOLVALUE"": true,
  ""UINT32VALUE"": 3,
  ""UINT64VALUE"": ""4"",
  ""BYTESVALUE"": ""SGVsbG8gd29ybGQ=""
}";

        var result = AssertReadJson<HelloRequest.Types.Wrappers>(json, serializeOld: false, settings: new GrpcJsonSettings { PropertyNameCaseInsensitive = true });
        Assert.Equal("A string", result.StringValue);
    }

    [Fact]
    public void NullableWrappers_Type()
    {
        var json = @"{
  ""stringValue"": ""A string"",
  ""int32Value"": 1,
  ""int64Value"": ""2"",
  ""floatValue"": 1.2,
  ""doubleValue"": 1.1,
  ""boolValue"": true,
  ""uint32Value"": 3,
  ""uint64Value"": ""4"",
  ""bytesValue"": ""SGVsbG8gd29ybGQ=""
}";

        var result = AssertReadJson<WrappersMessage>(json, serializeOld: false);
        Assert.Equal("A string", result.StringValue.Value);
    }

    [Fact]
    public void NullValue_Default_Null()
    {
        var json = @"{ ""nullValue"": null }";

        AssertReadJson<NullValueContainer>(json);
    }

    [Fact]
    public void NullValue_Default_String()
    {
        var json = @"{ ""nullValue"": ""NULL_VALUE"" }";

        AssertReadJson<NullValueContainer>(json);
    }

    [Fact]
    public void NullValue_NonDefaultValue_Int()
    {
        var json = @"{ ""nullValue"": 1 }";

        AssertReadJson<NullValueContainer>(json);
    }

    [Fact]
    public void NullValue_NonDefaultValue_String()
    {
        var json = @"{ ""nullValue"": ""MONKEY"" }";

        AssertReadJsonError<NullValueContainer>(json, ex => Assert.Equal("Invalid enum value: MONKEY for enum type: google.protobuf.NullValue", ex.Message));
    }

    [Fact]
    public void FieldMask_Nested()
    {
        var json = @"{ ""fieldMaskValue"": ""value1,value2,value3.nestedValue"" }";

        AssertReadJson<HelloRequest>(json);
    }

    [Fact]
    public void FieldMask_Root()
    {
        var json = @"""value1,value2,value3.nestedValue""";

        AssertReadJson<FieldMask>(json);
    }

    [Fact]
    public void NullableWrapper_Root_Int32()
    {
        var json = @"1";

        AssertReadJson<Int32Value>(json);
    }

    [Fact]
    public void NullableWrapper_Root_Int64()
    {
        var json = @"""1""";

        AssertReadJson<Int64Value>(json);
    }

    [Fact]
    public void Enum_Imported()
    {
        var json = @"{""name"":"""",""country"":""ALPHA_3_COUNTRY_CODE_AFG""}";

        AssertReadJson<SayRequest>(json);
    }

    // See See https://github.com/protocolbuffers/protobuf/issues/11987
    [Fact]
    public void JsonNamePriority_JsonName()
    {
        var json = @"{""b"":10,""a"":20,""d"":30}";

        var m = AssertReadJson<Issue047349Message>(json);

        Assert.Equal(10, m.A);
        Assert.Equal(20, m.B);
        Assert.Equal(30, m.C);
    }

    [Fact]
    public void JsonNamePriority_CaseInsensitive_JsonName()
    {
        var json = @"{""B"":10,""A"":20,""D"":30}";

        var m = AssertReadJson<Issue047349Message>(json, serializeOld: false, settings: new GrpcJsonSettings { PropertyNameCaseInsensitive = true });

        Assert.Equal(10, m.A);
        Assert.Equal(20, m.B);
        Assert.Equal(30, m.C);
    }

    [Fact]
    public void JsonNamePriority_FieldNameFallback()
    {
        var json = @"{""b"":10,""a"":20,""c"":30}";

        var m = AssertReadJson<Issue047349Message>(json);

        Assert.Equal(10, m.A);
        Assert.Equal(20, m.B);
        Assert.Equal(30, m.C);
    }

    [Fact]
    public void JsonNamePriority_CaseInsensitive_FieldNameFallback()
    {
        var json = @"{""B"":10,""A"":20,""C"":30}";

        var m = AssertReadJson<Issue047349Message>(json, serializeOld: false, settings: new GrpcJsonSettings { PropertyNameCaseInsensitive = true });

        Assert.Equal(10, m.A);
        Assert.Equal(20, m.B);
        Assert.Equal(30, m.C);
    }

    [Fact]
    public void FieldNameCase_Success()
    {
        var json = @"{""a"":10,""A"":20}";

        var m = AssertReadJson<FieldNameCaseMessage>(json);

        Assert.Equal(10, m.A);
        Assert.Equal(20, m.B);
    }

    [Fact]
    public void FieldNameCase_CaseInsensitive_Failure()
    {
        var json = @"{""a"":10,""A"":20}";

        AssertReadJsonError<FieldNameCaseMessage>(json, ex => Assert.Equal("The JSON property name for 'Transcoding.FieldNameCaseMessage.A' collides with another property.", ex.Message), deserializeOld: false, settings: new GrpcJsonSettings { PropertyNameCaseInsensitive = true });
    }

    [Fact]
    public void Any_NestedAny_DoesNotRentSubtreeBuffersPerLevel()
    {
        const int levels = 20;
        var name = new string('a', 128 * 1024);
        var json = System.Text.Encoding.UTF8.GetBytes(CreateNestedAnyJson(levels, name));
        var descriptorRegistry = new DescriptorRegistry();
        descriptorRegistry.RegisterFileDescriptor(Google.Protobuf.WellKnownTypes.Any.Descriptor.File);
        var typeRegistry = TypeRegistry.FromFiles(HelloRequest.Descriptor.File, Timestamp.Descriptor.File);
        var options = CreateSerializerOptions(settings: null, typeRegistry, descriptorRegistry);
        JsonSerializer.Deserialize<Any>(CreateNestedAnyJson(levels, "warmup"), options);

        using var rentals = new ArrayPoolRentalListener();
        rentals.MeasuringThread = Environment.CurrentManagedThreadId;
        var control = System.Buffers.ArrayPool<byte>.Shared.Rent(16);
        System.Buffers.ArrayPool<byte>.Shared.Return(control);
        Assert.True(rentals.RentedLength >= 16, "The rental listener must observe the control rental.");
        var initialRentedLength = rentals.RentedLength;
        var any = JsonSerializer.Deserialize<Any>(json, options)!;
        rentals.MeasuringThread = 0;
        var rentedLength = rentals.RentedLength - initialRentedLength;

        for (var i = 1; i < levels; i++)
        {
            any = any.Unpack<Any>();
        }

        Assert.Equal(name, any.Unpack<HelloRequest>().Name);
        _output.WriteLine($"Rented {rentedLength} elements while reading {json.Length} bytes.");
        Assert.True(rentedLength < json.Length * 4L,
            $"Rented {rentedLength} elements while reading {json.Length} bytes.");
    }

    private sealed class ArrayPoolRentalListener : EventListener
    {
        public int MeasuringThread { get; set; }
        public long RentedLength { get; private set; }

        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (eventSource.Name == "System.Buffers.ArrayPoolEventSource")
            {
                EnableEvents(eventSource, EventLevel.Verbose);
            }
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            if (eventData.EventId == 1 && MeasuringThread == Environment.CurrentManagedThreadId)
            {
                RentedLength += (int)eventData.Payload![1]!;
            }
        }
    }

    private static string CreateNestedAnyJson(int levels, string name)
    {
        var json = $@"{{""@type"":""type.googleapis.com/transcoding.HelloRequest"",""name"":""{name}""}}";
        for (var i = 1; i < levels; i++)
        {
            json = $@"{{""@type"":""type.googleapis.com/google.protobuf.Any"",""value"":{json}}}";
        }

        return json;
    }

    private sealed class SmallReadStream : MemoryStream
    {
        private readonly int _bytesPerRead;

        public SmallReadStream(byte[] buffer, int bytesPerRead) : base(buffer)
        {
            _bytesPerRead = bytesPerRead;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            return base.ReadAsync(buffer.Slice(0, Math.Min(buffer.Length, _bytesPerRead)), cancellationToken);
        }
    }

    private TValue AssertReadJson<TValue>(string value, GrpcJsonSettings? settings = null, DescriptorRegistry? descriptorRegistry = null, bool serializeOld = true) where TValue : IMessage, new()
    {
        var typeRegistery = TypeRegistry.FromFiles(
            HelloRequest.Descriptor.File,
            Timestamp.Descriptor.File);

        TValue? objectOld = default;

        if (serializeOld)
        {
            var formatter = new JsonParser(new JsonParser.Settings(
                recursionLimit: int.MaxValue,
                typeRegistery));

            objectOld = formatter.Parse<TValue>(value);
        }

        descriptorRegistry ??= new DescriptorRegistry();
        descriptorRegistry.RegisterFileDescriptor(TestHelpers.GetMessageDescriptor(typeof(TValue)).File);
        var jsonSerializerOptions = CreateSerializerOptions(settings, typeRegistery, descriptorRegistry);

        var objectNew = JsonSerializer.Deserialize<TValue>(value, jsonSerializerOptions)!;

        _output.WriteLine("New:");
        _output.WriteLine(objectNew.ToString());

        if (serializeOld)
        {
            Debug.Assert(objectOld != null);

            _output.WriteLine("Old:");
            _output.WriteLine(objectOld.ToString());

            Assert.True(objectNew.Equals(objectOld));
        }

        return objectNew;
    }

    private void AssertReadJsonError<TValue>(string value, Action<Exception> assertException, GrpcJsonSettings? settings = null, DescriptorRegistry? descriptorRegistry = null, bool deserializeOld = true) where TValue : IMessage, new()
    {
        var typeRegistery = TypeRegistry.FromFiles(
            HelloRequest.Descriptor.File,
            Timestamp.Descriptor.File);

        descriptorRegistry ??= new DescriptorRegistry();
        descriptorRegistry.RegisterFileDescriptor(TestHelpers.GetMessageDescriptor(typeof(TValue)).File);
        var jsonSerializerOptions = CreateSerializerOptions(settings, typeRegistery, descriptorRegistry);

        var ex = Assert.ThrowsAny<Exception>(() => JsonSerializer.Deserialize<TValue>(value, jsonSerializerOptions));
        assertException(ex);

        if (deserializeOld)
        {
            var formatter = new JsonParser(new JsonParser.Settings(
                recursionLimit: int.MaxValue,
                typeRegistery));

            ex = Assert.ThrowsAny<Exception>(() => formatter.Parse<TValue>(value));
            assertException(ex);
        }
    }

    internal static JsonSerializerOptions CreateSerializerOptions(GrpcJsonSettings? settings, TypeRegistry? typeRegistery, DescriptorRegistry descriptorRegistry)
    {
        var context = new JsonContext(
            settings ?? new GrpcJsonSettings(),
            typeRegistery ?? TypeRegistry.Empty,
            descriptorRegistry);

        return JsonConverterHelper.CreateSerializerOptions(context);
    }
}
