// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.AspNetCore.Internal;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using Xunit;

namespace Microsoft.AspNetCore.SignalR.Common.Tests.Internal.Protocol;

using static HubMessageHelpers;

public class NewtonsoftJsonHubProtocolTests : JsonHubProtocolTestsBase
{
    protected override IHubProtocol JsonHubProtocol => new NewtonsoftJsonHubProtocol();

    protected override IHubProtocol GetProtocolWithOptions(bool useCamelCase, bool ignoreNullValues)
    {
        var protocolOptions = new NewtonsoftJsonHubProtocolOptions
        {
            PayloadSerializerSettings = new JsonSerializerSettings()
            {
                NullValueHandling = ignoreNullValues ? NullValueHandling.Ignore : NullValueHandling.Include,
                ContractResolver = useCamelCase ? new CamelCasePropertyNamesContractResolver() : new DefaultContractResolver()
            }
        };

        return new NewtonsoftJsonHubProtocol(Options.Create(protocolOptions));
    }

    [Theory]
    [InlineData("", "Unexpected end when reading JSON.")]
    [InlineData("42", "Unexpected JSON Token Type 'Integer'. Expected a JSON Object.")]
    [InlineData("{\"type\":\"foo\"}", "Expected 'type' to be of type Integer.")]
    [InlineData("{\"type\":3,\"invocationId\":\"42\",\"result\":true", "Unexpected end when reading JSON.")]
    [InlineData("{\"type\":8,\"sequenceId\":true}", "Expected 'sequenceId' to be of type Integer.")]
    [InlineData("{\"type\":9,\"sequenceId\":\"value\"}", "Expected 'sequenceId' to be of type Integer.")]
    public void CustomInvalidMessages(string input, string expectedMessage)
    {
        input = Frame(input);

        var binder = new TestBinder(Array.Empty<Type>(), typeof(object));
        var data = new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(input));
        var ex = Assert.Throws<InvalidDataException>(() => JsonHubProtocol.TryParseMessage(ref data, binder, out var _));
        Assert.Equal(expectedMessage, ex.Message);
    }

    [Theory]
    [MemberData(nameof(CustomProtocolTestDataNames))]
    public void CustomWriteMessage(string protocolTestDataName)
    {
        var testData = CustomProtocolTestData[protocolTestDataName];

        var expectedOutput = Frame(testData.Json);

        var protocol = GetProtocolWithOptions(testData.UseCamelCase, testData.IgnoreNullValues);

        var writer = MemoryBufferWriter.Get();
        try
        {
            protocol.WriteMessage(testData.Message, writer);
            var json = Encoding.UTF8.GetString(writer.ToArray());

            Assert.Equal(expectedOutput, json);
        }
        finally
        {
            MemoryBufferWriter.Return(writer);
        }
    }

    [Theory]
    [MemberData(nameof(CustomProtocolTestDataNames))]
    public void CustomParseMessage(string protocolTestDataName)
    {
        var testData = CustomProtocolTestData[protocolTestDataName];

        var input = Frame(testData.Json);

        var binder = new TestBinder(testData.Message);
        var data = new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(input));
        var protocol = GetProtocolWithOptions(testData.UseCamelCase, testData.IgnoreNullValues);
        protocol.TryParseMessage(ref data, binder, out var message);

        Assert.Equal(testData.Message, message, TestHubMessageEqualityComparer.Instance);
    }

    public static IDictionary<string, JsonProtocolTestData> CustomProtocolTestData => new[]
    {
            new JsonProtocolTestData("InvocationMessage_HasFloatArgument", new InvocationMessage(null, "Target", new object[] { 1, "Foo", 2.0f }), true, true, "{\"type\":1,\"target\":\"Target\",\"arguments\":[1,\"Foo\",2.0]}"),
            new JsonProtocolTestData("InvocationMessage_HasHeaders", AddHeaders(TestHeaders, new InvocationMessage("123", "Target", new object[] { 1, "Foo", 2.0f })), true, true, "{\"type\":1," + SerializedHeaders + ",\"invocationId\":\"123\",\"target\":\"Target\",\"arguments\":[1,\"Foo\",2.0]}"),

            new JsonProtocolTestData("StreamItemMessage_HasFloatItem", new StreamItemMessage("123", 2.0f), true, true, "{\"type\":2,\"invocationId\":\"123\",\"item\":2.0}"),

            new JsonProtocolTestData("CompletionMessage_HasFloatResult", CompletionMessage.WithResult("123", 2.0f), true, true, "{\"type\":3,\"invocationId\":\"123\",\"result\":2.0}"),

            new JsonProtocolTestData("StreamInvocationMessage_HasFloatArgument", new StreamInvocationMessage("123", "Target", new object[] { 1, "Foo", 2.0f }), true, true, "{\"type\":4,\"invocationId\":\"123\",\"target\":\"Target\",\"arguments\":[1,\"Foo\",2.0]}"),
        }.ToDictionary(t => t.Name);

    public static IEnumerable<object[]> CustomProtocolTestDataNames => CustomProtocolTestData.Keys.Select(name => new object[] { name });

    [Fact]
    public void DefaultOptionsExplicitlySetMaxDepth()
    {
        var options = new NewtonsoftJsonHubProtocolOptions();
        Assert.Equal(64, options.PayloadSerializerSettings.MaxDepth);

        var protocol = new NewtonsoftJsonHubProtocol();
        Assert.Equal(64, protocol.PayloadSerializer.MaxDepth);
    }

    [Theory]
    [InlineData("{\"type\":1,\"target\":\"Target\",\"arguments\":[1],\"extra\":PAYLOAD}")]
    [InlineData("{\"type\":2,\"invocationId\":\"1\",\"item\":1,\"extra\":PAYLOAD}")]
    [InlineData("{\"type\":3,\"invocationId\":\"1\",\"result\":1,\"extra\":PAYLOAD}")]
    public void MaxDepthEnforcedAfterDeserializingPayload(string messageTemplate)
    {
        var deeplyNested = new string('[', 70) + "1" + new string(']', 70);
        var input = Frame(messageTemplate.Replace("PAYLOAD", deeplyNested));

        var binder = new TestBinder(new[] { typeof(int) }, typeof(int));
        var data = new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(input));

        var ex = Assert.Throws<InvalidDataException>(() => JsonHubProtocol.TryParseMessage(ref data, binder, out _));
        Assert.Equal("Error reading JSON.", ex.Message);
        Assert.IsType<JsonReaderException>(ex.InnerException);
    }

    [Fact]
    public void MaxDepthEnforcedWhenSkippingExtraArgumentAfterDeserializingArgument()
    {
        var deeplyNested = new string('[', 70) + "1" + new string(']', 70);
        var input = Frame("{\"type\":1,\"target\":\"Target\",\"arguments\":[1," + deeplyNested + "]}");

        var binder = new TestBinder(new[] { typeof(int) });
        var data = new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(input));

        Assert.True(JsonHubProtocol.TryParseMessage(ref data, binder, out var message));
        var failure = Assert.IsType<InvocationBindingFailureMessage>(message);
        Assert.IsType<JsonReaderException>(failure.BindingFailure.SourceException.InnerException);
    }

    [Fact]
    public void CustomSmallMaxDepthRestoresEnvelopeMaxDepthDuringArgumentRecovery()
    {
        var protocol = new NewtonsoftJsonHubProtocol(Options.Create(new NewtonsoftJsonHubProtocolOptions
        {
            PayloadSerializerSettings = new JsonSerializerSettings { MaxDepth = 4 },
        }));

        var input = Frame("{\"type\":1,\"target\":\"Target\",\"arguments\":[[[[[[1]]]]],[[[[[2]]]]]]}");
        var binder = new TestBinder(new[] { typeof(object), typeof(object) });
        var data = new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(input));

        Assert.True(protocol.TryParseMessage(ref data, binder, out var message));
        var failure = Assert.IsType<InvocationBindingFailureMessage>(message);
        Assert.IsType<JsonReaderException>(failure.BindingFailure.SourceException.InnerException);
    }

    [Fact]
    public void CustomLargeMaxDepthAllowsDeeperBoundArgument()
    {
        var protocol = new NewtonsoftJsonHubProtocol(Options.Create(new NewtonsoftJsonHubProtocolOptions
        {
            PayloadSerializerSettings = new JsonSerializerSettings { MaxDepth = 80 },
        }));

        var deeplyNested = new string('[', 70) + "1" + new string(']', 70);
        var input = Frame("{\"type\":1,\"target\":\"Target\",\"arguments\":[" + deeplyNested + "]}");
        var binder = new TestBinder(new[] { typeof(object) });
        var data = new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(input));

        Assert.True(protocol.TryParseMessage(ref data, binder, out var message));
        Assert.IsType<InvocationMessage>(message);
    }

    [Fact]
    public void ExplicitNullMaxDepthDoesNotLeakToEnvelopeAfterDeserializationFailure()
    {
        var protocol = new NewtonsoftJsonHubProtocol(Options.Create(new NewtonsoftJsonHubProtocolOptions
        {
            PayloadSerializerSettings = new JsonSerializerSettings { MaxDepth = null },
        }));

        var deeplyNested = new string('[', 70) + "1" + new string(']', 70);
        var input = Frame("{\"type\":1,\"target\":\"Target\",\"arguments\":[\"notanint\"],\"extra\":" + deeplyNested + "}");
        var binder = new TestBinder(new[] { typeof(int) });
        var data = new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(input));

        var ex = Assert.Throws<InvalidDataException>(() => protocol.TryParseMessage(ref data, binder, out _));
        Assert.Equal("Error reading JSON.", ex.Message);
        Assert.IsType<JsonReaderException>(ex.InnerException);
    }

    [Fact]
    public void EnvelopeMaxDepthIsEnforcedAfterOverDepthExtraArgumentWithNullPayloadMaxDepth()
    {
        var protocol = new NewtonsoftJsonHubProtocol(Options.Create(new NewtonsoftJsonHubProtocolOptions
        {
            PayloadSerializerSettings = new JsonSerializerSettings { MaxDepth = null },
        }));

        var deeplyNested = new string('[', 70) + "1" + new string(']', 70);
        var binder = new TestBinder(new[] { typeof(int) });
        var validEnvelope = Frame("{\"type\":1,\"target\":\"Target\",\"arguments\":[1," + deeplyNested + "],\"extra\":1}");
        var data = new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(validEnvelope));
        Assert.True(protocol.TryParseMessage(ref data, binder, out var message));
        var failure = Assert.IsType<InvocationBindingFailureMessage>(message);
        Assert.IsType<JsonReaderException>(failure.BindingFailure.SourceException.InnerException);

        var invalidEnvelope = Frame("{\"type\":1,\"target\":\"Target\",\"arguments\":[1," + deeplyNested + "],\"extra\":" + deeplyNested + "}");
        data = new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(invalidEnvelope));
        var ex = Assert.Throws<InvalidDataException>(() => protocol.TryParseMessage(ref data, binder, out _));
        Assert.Equal("Error reading JSON.", ex.Message);
        Assert.IsType<JsonReaderException>(ex.InnerException);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnsetMaxDepthIsEnforcedDuringPayloadRecovery(bool completion)
    {
        var protocol = new NewtonsoftJsonHubProtocol(Options.Create(new NewtonsoftJsonHubProtocolOptions
        {
            PayloadSerializerSettings = new JsonSerializerSettings(),
        }));

        var deeplyNested = new string('[', 70) + "1" + new string(']', 70);
        var input = completion
            ? "{\"type\":3,\"invocationId\":\"1\",\"result\":{\"IntProp\":\"notanint\",\"extra\":" + deeplyNested + "}}"
            : "{\"type\":1,\"target\":\"Target\",\"arguments\":[\"notanint\"," + deeplyNested + "]}";
        var data = new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(Frame(input)));
        var binder = new TestBinder(new[] { typeof(int), typeof(object) }, typeof(CustomObject));

        var ex = Assert.Throws<InvalidDataException>(() => protocol.TryParseMessage(ref data, binder, out _));
        Assert.Equal("Error reading JSON.", ex.Message);
        Assert.IsType<JsonReaderException>(ex.InnerException);
    }

    [Theory]
    [InlineData(80)]
    [InlineData(null)]
    public void ArgumentRecoveryUsesMorePermissivePayloadMaxDepth(int? maxDepth)
    {
        var protocol = new NewtonsoftJsonHubProtocol(Options.Create(new NewtonsoftJsonHubProtocolOptions
        {
            PayloadSerializerSettings = new JsonSerializerSettings { MaxDepth = maxDepth },
        }));

        var deeplyNested = new string('[', 70) + "1" + new string(']', 70);
        var input = Frame("{\"type\":1,\"target\":\"Target\",\"arguments\":[\"notanint\"," + deeplyNested + "]}");
        var binder = new TestBinder(new[] { typeof(int), typeof(object) });
        var data = new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(input));

        Assert.True(protocol.TryParseMessage(ref data, binder, out var message));
        Assert.IsType<InvocationBindingFailureMessage>(message);
    }

    [Theory]
    [InlineData(80)]
    [InlineData(null)]
    public void CompletionRecoveryUsesMorePermissivePayloadMaxDepth(int? maxDepth)
    {
        var protocol = new NewtonsoftJsonHubProtocol(Options.Create(new NewtonsoftJsonHubProtocolOptions
        {
            PayloadSerializerSettings = new JsonSerializerSettings { MaxDepth = maxDepth },
        }));

        var deeplyNested = new string('[', 70) + "1" + new string(']', 70);
        var input = Frame("{\"type\":3,\"invocationId\":\"1\",\"result\":{\"IntProp\":\"notanint\",\"extra\":" + deeplyNested + ",\"type\":1}}");
        var binder = new TestBinder(paramTypes: null, returnType: typeof(CustomObject));
        var data = new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(input));

        Assert.True(protocol.TryParseMessage(ref data, binder, out var message));
        var completion = Assert.IsType<CompletionMessage>(message);
        Assert.StartsWith("Error trying to deserialize result to CustomObject.", completion.Error);
    }

    [Theory]
    [InlineData(80, false)]
    [InlineData(null, false)]
    [InlineData(80, true)]
    [InlineData(null, true)]
    public void EnvelopeMaxDepthIsRestoredAfterPayloadRecovery(int? maxDepth, bool completion)
    {
        var protocol = new NewtonsoftJsonHubProtocol(Options.Create(new NewtonsoftJsonHubProtocolOptions
        {
            PayloadSerializerSettings = new JsonSerializerSettings { MaxDepth = maxDepth },
        }));

        var deeplyNested = new string('[', 70) + "1" + new string(']', 70);
        var input = completion
            ? "{\"type\":3,\"invocationId\":\"1\",\"result\":{\"IntProp\":\"notanint\",\"extra\":" + deeplyNested + "},"
            : "{\"type\":1,\"target\":\"Target\",\"arguments\":[\"notanint\"," + deeplyNested + "],";
        var data = new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(Frame(input + "\"extra\":" + deeplyNested + "}")));
        var binder = new TestBinder(new[] { typeof(int), typeof(object) }, typeof(CustomObject));

        var ex = Assert.Throws<InvalidDataException>(() => protocol.TryParseMessage(ref data, binder, out _));
        Assert.Equal("Error reading JSON.", ex.Message);
        Assert.IsType<JsonReaderException>(ex.InnerException);
    }
}
