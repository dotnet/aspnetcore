// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Text;

namespace Microsoft.AspNetCore.WebUtilities;

public class BufferedReadStreamTests
{
    [Fact]
    public async Task ReadLineAsync_LineWithinSingleBuffer_Succeeds()
    {
        var stream = MakeStream("hello world\r\n", bufferSize: 4096);

        var line = await stream.ReadLineAsync(lengthLimit: 100, CancellationToken.None);

        Assert.Equal("hello world", line);
    }

    [Fact]
    public async Task ReadLineAsync_LineSpanningMultipleBuffersWithinLimit_Succeeds()
    {
        var content = new string('a', 100);
        var stream = MakeStream(content + "\r\n", bufferSize: 16);

        var line = await stream.ReadLineAsync(lengthLimit: 1000, CancellationToken.None);

        Assert.Equal(content, line);
    }

    [Fact]
    public async Task ReadLineAsync_LineSpanningMultipleBuffersExceedingLimit_Throws()
    {
        // The line is larger than both the buffer size and the length limit, so it spans
        // several internal buffers before the limit is reached.
        var stream = MakeStream(new string('a', 100) + "\r\n", bufferSize: 16);

        var exception = await Assert.ThrowsAsync<InvalidDataException>(
            () => stream.ReadLineAsync(lengthLimit: 40, CancellationToken.None));
        Assert.Equal("Line length limit 40 exceeded.", exception.Message);
    }

    [Fact]
    public async Task ReadLineAsync_UnterminatedLineExceedingLimit_ThrowsInsteadOfAccumulating()
    {
        // No CRLF terminator, using the real default buffer (4 KiB) and header limit (16 KiB).
        // The limit must be enforced while reading rather than accumulating the whole payload.
        var stream = MakeStream(new string('a', 100_000), bufferSize: 1024 * 4);

        var exception = await Assert.ThrowsAsync<InvalidDataException>(
            () => stream.ReadLineAsync(lengthLimit: 1024 * 16, CancellationToken.None));
        Assert.Equal("Line length limit 16384 exceeded.", exception.Message);
    }

    [Fact]
    public void ReadLine_LineSpanningMultipleBuffersExceedingLimit_Throws()
    {
        var stream = MakeStream(new string('a', 100) + "\r\n", bufferSize: 16);

        var exception = Assert.Throws<InvalidDataException>(() => stream.ReadLine(lengthLimit: 40));
        Assert.Equal("Line length limit 40 exceeded.", exception.Message);
    }

    [Fact]
    public void ReadLine_LineSpanningMultipleBuffersWithinLimit_Succeeds()
    {
        var content = new string('a', 100);
        var stream = MakeStream(content + "\r\n", bufferSize: 16);

        var line = stream.ReadLine(lengthLimit: 1000);

        Assert.Equal(content, line);
    }

    [Fact]
    public async Task ReadLineAsync_MultipleLinesWithinSingleBuffer_ReadsEachLineAndLeavesRemainder()
    {
        var stream = MakeStream("first\r\n\r\nthird\rwith\nlone\r\nremainder", bufferSize: 4096);

        Assert.Equal("first", await stream.ReadLineAsync(lengthLimit: 100, CancellationToken.None));
        Assert.Equal("", await stream.ReadLineAsync(lengthLimit: 100, CancellationToken.None));
        Assert.Equal("third\rwith\nlone", await stream.ReadLineAsync(lengthLimit: 100, CancellationToken.None));

        var remainder = new byte[100];
        var read = await stream.ReadAsync(remainder, 0, remainder.Length);
        Assert.Equal("remainder", Encoding.UTF8.GetString(remainder, 0, read));
    }

    [Fact]
    public void ReadLine_MultipleLinesWithinSingleBuffer_ReadsEachLineAndLeavesRemainder()
    {
        var stream = MakeStream("first\r\n\r\nthird\rwith\nlone\r\nremainder", bufferSize: 4096);

        Assert.Equal("first", stream.ReadLine(lengthLimit: 100));
        Assert.Equal("", stream.ReadLine(lengthLimit: 100));
        Assert.Equal("third\rwith\nlone", stream.ReadLine(lengthLimit: 100));
        Assert.Equal("remainder", stream.ReadLine(lengthLimit: 100));
        Assert.Equal("", stream.ReadLine(lengthLimit: 100));
    }

    [Theory]
    [InlineData("abc\r\n", 4, "abc")]
    [InlineData("\r\n", 1, "")]
    [InlineData("h\u00e9llo\r\n", 7, "h\u00e9llo")]
    public async Task ReadLineAsync_LineWithinSingleBufferAtLimit_Succeeds(string text, int lengthLimit, string expected)
    {
        var stream = MakeStream(text, bufferSize: 4096);

        Assert.Equal(expected, await stream.ReadLineAsync(lengthLimit, CancellationToken.None));
        Assert.Equal(expected, MakeStream(text, bufferSize: 4096).ReadLine(lengthLimit));
    }

    [Theory]
    [InlineData("abc\r\n", 3)]
    [InlineData("\r\n", 0)]
    [InlineData("h\u00e9llo\r\n", 6)]
    public async Task ReadLineAsync_LineWithinSingleBufferExceedingLimit_Throws(string text, int lengthLimit)
    {
        var stream = MakeStream(text, bufferSize: 4096);

        var exception = await Assert.ThrowsAsync<InvalidDataException>(
            () => stream.ReadLineAsync(lengthLimit, CancellationToken.None));
        Assert.Equal($"Line length limit {lengthLimit} exceeded.", exception.Message);

        exception = Assert.Throws<InvalidDataException>(() => MakeStream(text, bufferSize: 4096).ReadLine(lengthLimit));
        Assert.Equal($"Line length limit {lengthLimit} exceeded.", exception.Message);
    }

    [Fact]
    public async Task ReadLineAsync_CrLfSplitAcrossBuffers_Succeeds()
    {
        // "abc\r" fills the first buffer and "\n" arrives in the next one.
        var stream = MakeStream("abc\r\nnext\r\n", bufferSize: 4, new ExactSizeArrayPool());

        Assert.Equal("abc", await stream.ReadLineAsync(lengthLimit: 100, CancellationToken.None));
        Assert.Equal("next", await stream.ReadLineAsync(lengthLimit: 100, CancellationToken.None));
        Assert.Equal("", await stream.ReadLineAsync(lengthLimit: 100, CancellationToken.None));

        stream = MakeStream("abc\r\nnext\r\n", bufferSize: 4, new ExactSizeArrayPool());

        Assert.Equal("abc", stream.ReadLine(lengthLimit: 100));
        Assert.Equal("next", stream.ReadLine(lengthLimit: 100));
        Assert.Equal("", stream.ReadLine(lengthLimit: 100));
    }

    [Fact]
    public void Read_Span_DrainsBufferedDataBeforeReadingInner()
    {
        // The buffer is rented from the pool, so its actual size may exceed the requested size.
        // The content is long enough that some of it always remains in the inner stream.
        const string content = "0123456789abcdefghijklmnopqrstuvwxyz0123456789abcdefghijklmnopqrstuvwxyz";
        var stream = MakeStream(content, bufferSize: 5);
        Assert.True(stream.EnsureBuffered(5));
        var buffered = stream.BufferedData.Count;
        Assert.InRange(buffered, 5, content.Length - 3);

        Span<byte> buffer = stackalloc byte[3];

        // A span smaller than the buffered data drains it partially.
        var read = stream.Read(buffer);
        Assert.Equal(3, read);
        Assert.Equal(content.Substring(0, 3), Encoding.UTF8.GetString(buffer.Slice(0, read)));
        Assert.Equal(buffered - 3, stream.BufferedData.Count);

        // Each read returns only buffered data, so the last one returns the remainder
        // rather than topping up from the inner stream.
        var consumed = read;
        while (stream.BufferedData.Count > 0)
        {
            var remaining = stream.BufferedData.Count;
            read = stream.Read(buffer);
            Assert.Equal(Math.Min(remaining, buffer.Length), read);
            Assert.Equal(content.Substring(consumed, read), Encoding.UTF8.GetString(buffer.Slice(0, read)));
            consumed += read;
        }
        Assert.Equal(buffered, consumed);

        // With the buffer drained, the read falls through to the inner stream.
        read = stream.Read(buffer);
        Assert.Equal(3, read);
        Assert.Equal(content.Substring(consumed, 3), Encoding.UTF8.GetString(buffer.Slice(0, read)));
        Assert.Equal(0, stream.BufferedData.Count);
    }

    [Fact]
    public void Read_Array_DrainsBufferedDataBeforeReadingInner()
    {
        const string content = "0123456789abcdefghijklmnopqrstuvwxyz0123456789abcdefghijklmnopqrstuvwxyz";
        var stream = MakeStream(content, bufferSize: 5);
        Assert.True(stream.EnsureBuffered(5));
        var buffered = stream.BufferedData.Count;
        Assert.InRange(buffered, 5, content.Length - 3);

        var buffer = new byte[3];

        var read = stream.Read(buffer, 0, buffer.Length);
        Assert.Equal(3, read);
        Assert.Equal(content.Substring(0, 3), Encoding.UTF8.GetString(buffer, 0, read));
        Assert.Equal(buffered - 3, stream.BufferedData.Count);

        var consumed = read;
        while (stream.BufferedData.Count > 0)
        {
            var remaining = stream.BufferedData.Count;
            read = stream.Read(buffer, 0, buffer.Length);
            Assert.Equal(Math.Min(remaining, buffer.Length), read);
            Assert.Equal(content.Substring(consumed, read), Encoding.UTF8.GetString(buffer, 0, read));
            consumed += read;
        }
        Assert.Equal(buffered, consumed);

        read = stream.Read(buffer, 0, buffer.Length);
        Assert.Equal(3, read);
        Assert.Equal(content.Substring(consumed, 3), Encoding.UTF8.GetString(buffer, 0, read));
        Assert.Equal(0, stream.BufferedData.Count);
    }

    [Fact]
    public void Write_Span_WritesToInnerStream()
    {
        var inner = new MemoryStream();
        var stream = new BufferedReadStream(inner, bufferSize: 16);

        stream.Write("hello"u8);

        Assert.Equal("hello", Encoding.UTF8.GetString(inner.ToArray()));
    }

    private static BufferedReadStream MakeStream(string text, int bufferSize)
    {
        return new BufferedReadStream(new MemoryStream(Encoding.UTF8.GetBytes(text)), bufferSize);
    }

    private static BufferedReadStream MakeStream(string text, int bufferSize, ArrayPool<byte> bytePool)
    {
        return new BufferedReadStream(new MemoryStream(Encoding.UTF8.GetBytes(text)), bufferSize, bytePool);
    }

    // ArrayPool<byte>.Shared can return larger arrays than requested, which would buffer the whole input at once.
    private sealed class ExactSizeArrayPool : ArrayPool<byte>
    {
        public override byte[] Rent(int minimumLength) => new byte[minimumLength];

        public override void Return(byte[] array, bool clearArray = false)
        {
        }
    }
}
