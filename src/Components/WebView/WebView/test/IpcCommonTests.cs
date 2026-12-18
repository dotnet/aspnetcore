// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json;

namespace Microsoft.AspNetCore.Components.WebView;

public class IpcCommonTests
{
    [Fact]
    public void SerializeRenderBatch_WritesBase64WithoutEscaping()
    {
        // These bytes encode to every base64 character that is not a letter or a digit, including the padding.
        byte[] buffer = [0xfb, 0xff, 0xfe, 0xfb];

        var message = IpcCommon.SerializeRenderBatch(42, buffer, buffer.Length);

        Assert.Equal("__bwv:[\"RenderBatch\",42,\"+//++w==\"]", message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(2048)]
    [InlineData(100_000)]
    public void SerializeRenderBatch_ParsesToTheSameMessageAsSerialize(int count)
    {
        // The buffer is larger than the batch because ArrayBuilder rents its array from a pool.
        var buffer = new byte[count + 10];
        new Random(Seed: 1).NextBytes(buffer);
        var expectedMessage = IpcCommon.Serialize(
            IpcCommon.OutgoingMessageType.RenderBatch, long.MaxValue, Convert.ToBase64String(buffer, 0, count));

        var message = IpcCommon.SerializeRenderBatch(long.MaxValue, buffer, count);

        Assert.Equal(Parse(expectedMessage), Parse(message));
    }

    private static (long BatchId, string BatchData) Parse(string message)
    {
        Assert.True(IpcCommon.TryDeserializeOutgoing(message, out var messageType, out var args));
        Assert.Equal(IpcCommon.OutgoingMessageType.RenderBatch, messageType);
        Assert.Equal(2, args.Count);
        Assert.Equal(JsonValueKind.Number, args[0].ValueKind);
        return (args[0].GetInt64(), args[1].GetString());
    }
}
