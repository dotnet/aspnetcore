// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json;

namespace Microsoft.AspNetCore.Components.WebAssembly.Infrastructure;

#nullable enable

public class RootComponentJsonReaderTest
{
    // The options of the source-generated context that RootComponentJsonReader replaced, used as the reference.
    private static readonly JsonSerializerOptions ReferenceOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    [Theory]
    [InlineData("""{"batchId":3,"operations":[]}""")]
    [InlineData("""
        {"batchId":7,"operations":[
          {"type":"add","ssrComponentId":1,"marker":{"type":"webassembly","prerenderId":"p1","key":{"locationHash":"h1","formattedComponentKey":"k1"},
            "assembly":"App","typeName":"App.Counter","parameterDefinitions":"[]","parameterValues":"[]","uniqueId":5,"start":null,"extra":{"nested":[1,{"a":"b"}]}}},
          {"type":"update","ssrComponentId":2,"marker":{"type":"auto","sequence":4,"descriptor":"d","key":null,"assembly":"App","typeName":"App.Other","parameterDefinitions":"[]","parameterValues":"[]"}},
          {"type":"remove","ssrComponentId":3}
        ]}
        """)]
    [InlineData("""{"BatchId":1,"OPERATIONS":[{"Type":"Add","SsrComponentId":9,"Marker":{"TYPE":"server","Sequence":null,"Descriptor":"x"}},{"type":2,"ssrComponentId":4,"marker":null}]}""")]
    public void ReadOperationBatch_MatchesSerializer(string json)
    {
        var expected = JsonSerializer.Deserialize<RootComponentOperationBatch>(json, ReferenceOptions)!;

        var actual = RootComponentJsonReader.ReadOperationBatch(json);

        Assert.Equal(expected.BatchId, actual.BatchId);
        Assert.Equal(expected.Operations.Length, actual.Operations.Length);
        for (var i = 0; i < expected.Operations.Length; i++)
        {
            Assert.Equal(expected.Operations[i].Type, actual.Operations[i].Type);
            Assert.Equal(expected.Operations[i].SsrComponentId, actual.Operations[i].SsrComponentId);
            Assert.Equal(expected.Operations[i].Marker, actual.Operations[i].Marker);
        }
    }

    [Theory]
    [InlineData("""{"batchId":1}""")]
    [InlineData("""{"batchId":1,"operations":[]} {}""")]
    [InlineData("""{"batchId":"1","operations":[]}""")]
    [InlineData("""{"batchId":1,"operations":[{"type":"move","ssrComponentId":1}]}""")]
    [InlineData("""{"batchId":1,"operations":[{"type":"add","ssrComponentId":"1"}]}""")]
    [InlineData("""{"batchId":1,"operations":[{"type":"add","ssrComponentId":1,"marker":[]}]}""")]
    [InlineData("""{"batchId":1,"operations":[""")]
    [InlineData("""null""")]
    public void ReadOperationBatch_InvalidInput_Throws(string json)
    {
        Assert.ThrowsAny<JsonException>(() => RootComponentJsonReader.ReadOperationBatch(json));
    }

    [Theory]
    [InlineData("""[]""")]
    [InlineData("""[{"name":"Value","typeName":"System.Int32","assembly":"System.Private.CoreLib"},{"Name":"Empty","TypeName":null,"Assembly":null,"other":1}]""")]
    [InlineData("""[{"name":"a"},{"name":"b"},{"name":"c"},{"name":"d"},{"name":"e","typeName":"T","assembly":"A"},{"name":"f"}]""")]
    public void ReadParameterDefinitions_MatchesSerializer(string json)
    {
        var expected = JsonSerializer.Deserialize<ComponentParameter[]>(json, ReferenceOptions)!;

        var actual = RootComponentJsonReader.ReadParameterDefinitions(json);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""[{"name":1}]""")]
    [InlineData("""[] []""")]
    public void ReadParameterDefinitions_InvalidInput_Throws(string json)
    {
        Assert.ThrowsAny<JsonException>(() => RootComponentJsonReader.ReadParameterDefinitions(json));
    }
}
