// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable warnings

using System.Text;

namespace Microsoft.AspNetCore.WebUtilities;

public class MultipartReaderTests
{
    private const string Boundary = "9051914041544843365972754266";
    private const string BoundaryWithQuotes = @"""9051914041544843365972754266""";
    // Note that CRLF (\r\n) is required. You can't use multi-line C# strings here because the line breaks on Linux are just LF.
    private const string OnePartBody =
"--9051914041544843365972754266\r\n" +
"Content-Disposition: form-data; name=\"text\"\r\n" +
"\r\n" +
"text default\r\n" +
"--9051914041544843365972754266--\r\n";
    private const string OnePartBodyTwoHeaders =
"--9051914041544843365972754266\r\n" +
"Content-Disposition: form-data; name=\"text\"\r\n" +
"Custom-header: custom-value\r\n" +
"\r\n" +
"text default\r\n" +
"--9051914041544843365972754266--\r\n";
    private const string OnePartBodyWithTrailingWhitespace =
"--9051914041544843365972754266             \r\n" +
"Content-Disposition: form-data; name=\"text\"\r\n" +
"\r\n" +
"text default\r\n" +
"--9051914041544843365972754266--\r\n";
    // It's non-compliant but common to leave off the last CRLF.
    private const string OnePartBodyWithoutFinalCRLF =
"--9051914041544843365972754266\r\n" +
"Content-Disposition: form-data; name=\"text\"\r\n" +
"\r\n" +
"text default\r\n" +
"--9051914041544843365972754266--";
    private const string TwoPartBody =
"--9051914041544843365972754266\r\n" +
"Content-Disposition: form-data; name=\"text\"\r\n" +
"\r\n" +
"text default\r\n" +
"--9051914041544843365972754266\r\n" +
"Content-Disposition: form-data; name=\"file1\"; filename=\"a.txt\"\r\n" +
"Content-Type: text/plain\r\n" +
"\r\n" +
"Content of a.txt.\r\n" +
"\r\n" +
"--9051914041544843365972754266--\r\n";
    private const string TwoPartBodyWithUnicodeFileName =
"--9051914041544843365972754266\r\n" +
"Content-Disposition: form-data; name=\"text\"\r\n" +
"\r\n" +
"text default\r\n" +
"--9051914041544843365972754266\r\n" +
"Content-Disposition: form-data; name=\"file1\"; filename=\"a色.txt\"\r\n" +
"Content-Type: text/plain\r\n" +
"\r\n" +
"Content of a.txt.\r\n" +
"\r\n" +
"--9051914041544843365972754266--\r\n";
    private const string ThreePartBody =
"--9051914041544843365972754266\r\n" +
"Content-Disposition: form-data; name=\"text\"\r\n" +
"\r\n" +
"text default\r\n" +
"--9051914041544843365972754266\r\n" +
"Content-Disposition: form-data; name=\"file1\"; filename=\"a.txt\"\r\n" +
"Content-Type: text/plain\r\n" +
"\r\n" +
"Content of a.txt.\r\n" +
"\r\n" +
"--9051914041544843365972754266\r\n" +
"Content-Disposition: form-data; name=\"file2\"; filename=\"a.html\"\r\n" +
"Content-Type: text/html\r\n" +
"\r\n" +
"<!DOCTYPE html><title>Content of a.html.</title>\r\n" +
"\r\n" +
"--9051914041544843365972754266--\r\n";
    private const string TwoPartBodyIncompleteBuffer =
"--9051914041544843365972754266\r\n" +
"Content-Disposition: form-data; name=\"text\"\r\n" +
"\r\n" +
"text default\r\n" +
"--9051914041544843365972754266\r\n" +
"Content-Disposition: form-data; name=\"file1\"; filename=\"a.txt\"\r\n" +
"Content-Type: text/plain\r\n" +
"\r\n" +
"Content of a.txt.\r\n" +
"\r\n" +
"--9051914041544843365";

    private static MemoryStream MakeStream(string text)
    {
        return new MemoryStream(Encoding.UTF8.GetBytes(text));
    }

    private static string GetString(byte[] buffer, int count)
    {
        return Encoding.ASCII.GetString(buffer, 0, count);
    }

    [Fact]
    public async Task MultipartReader_ReadSinglePartBody_Success()
    {
        var stream = MakeStream(OnePartBody);
        var reader = new MultipartReader(Boundary, stream);

        var section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
        Assert.Single(section.Headers);
        Assert.Equal("form-data; name=\"text\"", section.Headers["Content-Disposition"][0]);
        var buffer = new MemoryStream();
        await section.Body.CopyToAsync(buffer);
        Assert.Equal("text default", Encoding.ASCII.GetString(buffer.ToArray()));

        Assert.Null(await reader.ReadNextSectionAsync());
    }

    [Fact]
    public async Task MultipartReader_HeaderCountExceeded_Throws()
    {
        var stream = MakeStream(OnePartBodyTwoHeaders);
        var reader = new MultipartReader(Boundary, stream)
        {
            HeadersCountLimit = 1,
        };

        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadNextSectionAsync());
        Assert.Equal("Multipart headers count limit 1 exceeded.", exception.Message);
    }

    [Fact]
    public async Task MultipartReader_MixedHeaderNamesCountExceeded_Throws()
    {
        using var stream = MakeStream($"--{Boundary}\r\n" +
            "First: one\r\nSecond: two\r\nFirst: three\r\n\r\n" +
            $"body\r\n--{Boundary}--\r\n");
        var reader = new MultipartReader(Boundary, stream)
        {
            HeadersCountLimit = 2,
        };
        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadNextSectionAsync());
        Assert.Equal("Multipart headers count limit 2 exceeded.", exception.Message);
    }
    [Theory]
    [InlineData(1, "Custom-header", "value")]
    [InlineData(1, "custom-HEADER", "value")]
    [InlineData(1, "Custom-header", "")]
    [InlineData(2, "Custom-header", "value")]
    [InlineData(3, "Custom-header", "value")]
    [InlineData(MultipartReader.DefaultHeadersCountLimit, "Custom-header", "value")]
    public async Task MultipartReader_RepeatedHeaderCountExceeded_Throws(int limit, string repeatedName, string value)
    {
        var headers = $"Custom-header: {value}\r\n" +
            string.Concat(Enumerable.Repeat($"{repeatedName}: {value}\r\n", limit));
        using var stream = MakeStream($"--{Boundary}\r\n{headers}\r\nbody\r\n--{Boundary}--\r\n");
        var reader = new MultipartReader(Boundary, stream)
        {
            HeadersCountLimit = limit,
        };
        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadNextSectionAsync());
        Assert.Equal($"Multipart headers count limit {limit} exceeded.", exception.Message);
    }
    [Theory]
    [InlineData(1, "value")]
    [InlineData(2, "value")]
    [InlineData(3, "value")]
    [InlineData(MultipartReader.DefaultHeadersCountLimit, "value")]
    [InlineData(2, "")]
    [InlineData(1, "one, two, three")]
    public async Task MultipartReader_HeaderCountAtLimit_SucceedsForEachSection(int limit, string value)
    {
        var headers = $"Custom-header: {value}\r\n" +
            string.Concat(Enumerable.Repeat($"custom-HEADER: {value}\r\n", limit - 1));
        var part = $"--{Boundary}\r\n{headers}\r\nbody\r\n";
        using var stream = MakeStream(part + part + $"--{Boundary}--\r\n");
        var reader = new MultipartReader(Boundary, stream)
        {
            HeadersCountLimit = limit,
        };
        for (var i = 0; i < 2; i++)
        {
            var section = await reader.ReadNextSectionAsync();
            Assert.NotNull(section);
            Assert.Single(section.Headers);
            Assert.Equal(Enumerable.Repeat(value, limit), section.Headers["Custom-header"].ToArray());
            using var bodyReader = new StreamReader(section.Body);
            Assert.Equal("body", await bodyReader.ReadToEndAsync());
        }
        Assert.Null(await reader.ReadNextSectionAsync());
    }
    [Fact]
    public async Task MultipartReader_ZeroHeaderCountLimit_NoHeaders_Success()
    {
        using var stream = MakeStream($"--{Boundary}\r\n\r\nbody\r\n--{Boundary}--\r\n");
        var reader = new MultipartReader(Boundary, stream)
        {
            HeadersCountLimit = 0,
        };
        var section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
        Assert.Empty(section.Headers);
        using var bodyReader = new StreamReader(section.Body);
        Assert.Equal("body", await bodyReader.ReadToEndAsync());
        Assert.Null(await reader.ReadNextSectionAsync());
    }
    [Fact]
    public async Task MultipartReader_ZeroHeaderCountLimit_WithHeader_Throws()
    {
        using var stream = MakeStream(OnePartBody);
        var reader = new MultipartReader(Boundary, stream)
        {
            HeadersCountLimit = 0,
        };
        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadNextSectionAsync());
        Assert.Equal("Multipart headers count limit 0 exceeded.", exception.Message);
    }

    [Fact]
    public async Task MultipartReader_HeadersLengthExceeded_Throws()
    {
        var stream = MakeStream(OnePartBodyTwoHeaders);
        var reader = new MultipartReader(Boundary, stream)
        {
            HeadersLengthLimit = 60,
        };

        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadNextSectionAsync());
        Assert.Equal("Line length limit 17 exceeded.", exception.Message);
    }

    [Fact]
    public async Task MultipartReader_HeadersLengthLimit_AllowsExactFitAndRejectsOneByteOver()
    {
        var body = $"--{Boundary}\r\nX-A: 01234567890\r\nX-B: 01234567890\r\n\r\nbody\r\n--{Boundary}--\r\n";
        using var exactStream = MakeStream(body);
        var exactReader = new MultipartReader(Boundary, exactStream) { HeadersLengthLimit = 32 };

        var section = await exactReader.ReadNextSectionAsync();

        Assert.NotNull(section);
        Assert.Equal("01234567890", section.Headers["X-A"].ToString());
        Assert.Equal("01234567890", section.Headers["X-B"].ToString());
        using var bodyReader = new StreamReader(section.Body);
        Assert.Equal("body", await bodyReader.ReadToEndAsync());

        using var overStream = MakeStream(body);
        var overReader = new MultipartReader(Boundary, overStream) { HeadersLengthLimit = 31 };
        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => overReader.ReadNextSectionAsync());
        Assert.Equal("Line length limit 15 exceeded.", exception.Message);
    }

    [Fact]
    public async Task MultipartReader_HeadersLengthLimit_UsesUtf8BytesForRemainingBudget()
    {
        var body = $"--{Boundary}\r\nX-A: 012345678\u00e9\r\nX-B: 0123456789012\r\n\r\nbody\r\n--{Boundary}--\r\n";
        using var stream = MakeStream(body);
        var reader = new MultipartReader(Boundary, stream) { HeadersLengthLimit = 32 };

        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadNextSectionAsync());
        Assert.Equal("Line length limit 16 exceeded.", exception.Message);
    }

    [Fact]
    public async Task MultipartReader_HeaderLineSpanningMultipleBuffers_EnforcesHeadersLengthLimit()
    {
        // A single header line that is much larger than the internal read buffer (4 KiB) and
        // the headers length limit (16 KiB), and is never terminated with a CRLF. The limit
        // must be enforced while reading the line, before the whole payload is buffered in
        // memory, rather than relying on the post-read length check.
        var body = "--9051914041544843365972754266\r\n" + new string('a', 100_000);
        var stream = MakeStream(body);
        var reader = new MultipartReader(Boundary, stream);

        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadNextSectionAsync());
        Assert.Equal("Line length limit 16384 exceeded.", exception.Message);
    }

    [Fact]
    public async Task MultipartReader_HeadersLengthExceeded_LargePreamble()
    {
        var body = $"preamble {new string('a', 17000)}\r\n" +
            "--9051914041544843365972754266\r\n" +
"\r\n" +
"text default\r\n" +
"--9051914041544843365972754266--\r\n";
        var stream = MakeStream(body);
        var reader = new MultipartReader(Boundary, stream);

        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadNextSectionAsync());
        Assert.Equal("Multipart header length limit 16384 exceeded. Too much data before the first boundary.", exception.Message);
    }

    [Fact]
    public async Task MultipartReader_HeadersLengthLimitSettable_LargePreamblePasses()
    {
        var body = $"preamble {new string('a', 100_000)}\r\n" +
            "--9051914041544843365972754266\r\n" +
"\r\n" +
"text default\r\n" +
"--9051914041544843365972754266--\r\n";
        var stream = MakeStream(body);
        var reader = new MultipartReader(Boundary, stream)
        {
            HeadersLengthLimit = 200_000,
        };

        var section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);

        var buffer = new MemoryStream();
        await section.Body.CopyToAsync(buffer);
        Assert.Equal("text default", Encoding.ASCII.GetString(buffer.ToArray()));
    }

    [Fact]
    public async Task MultipartReader_ReadSinglePartBodyWithTrailingWhitespace_Success()
    {
        var stream = MakeStream(OnePartBodyWithTrailingWhitespace);
        var reader = new MultipartReader(Boundary, stream);

        var section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
        Assert.Single(section.Headers);
        Assert.Equal("form-data; name=\"text\"", section.Headers["Content-Disposition"][0]);
        var buffer = new MemoryStream();
        await section.Body.CopyToAsync(buffer);
        Assert.Equal("text default", Encoding.ASCII.GetString(buffer.ToArray()));

        Assert.Null(await reader.ReadNextSectionAsync());
    }

    [Fact]
    public async Task MultipartReader_ReadSinglePartBodyWithoutLastCRLF_Success()
    {
        var stream = MakeStream(OnePartBodyWithoutFinalCRLF);
        var reader = new MultipartReader(Boundary, stream);

        var section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
        Assert.Single(section.Headers);
        Assert.Equal("form-data; name=\"text\"", section.Headers["Content-Disposition"][0]);
        var buffer = new MemoryStream();
        await section.Body.CopyToAsync(buffer);
        Assert.Equal("text default", Encoding.ASCII.GetString(buffer.ToArray()));

        Assert.Null(await reader.ReadNextSectionAsync());
    }

    [Fact]
    public async Task MultipartReader_ReadTwoPartBody_Success()
    {
        var stream = MakeStream(TwoPartBody);
        var reader = new MultipartReader(Boundary, stream);

        var section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
        Assert.Single(section.Headers);
        Assert.Equal("form-data; name=\"text\"", section.Headers["Content-Disposition"][0]);
        var buffer = new MemoryStream();
        await section.Body.CopyToAsync(buffer);
        Assert.Equal("text default", Encoding.ASCII.GetString(buffer.ToArray()));

        section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
        Assert.Equal(2, section.Headers.Count);
        Assert.Equal("form-data; name=\"file1\"; filename=\"a.txt\"", section.Headers["Content-Disposition"][0]);
        Assert.Equal("text/plain", section.Headers["Content-Type"][0]);
        buffer = new MemoryStream();
        await section.Body.CopyToAsync(buffer);
        Assert.Equal("Content of a.txt.\r\n", Encoding.ASCII.GetString(buffer.ToArray()));

        Assert.Null(await reader.ReadNextSectionAsync());
    }

    [Fact]
    public async Task MultipartReader_ReadTwoPartBodyWithUnicodeFileName_Success()
    {
        var stream = MakeStream(TwoPartBodyWithUnicodeFileName);
        var reader = new MultipartReader(Boundary, stream);

        var section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
        Assert.Single(section.Headers);
        Assert.Equal("form-data; name=\"text\"", section.Headers["Content-Disposition"][0]);
        var buffer = new MemoryStream();
        await section.Body.CopyToAsync(buffer);
        Assert.Equal("text default", Encoding.ASCII.GetString(buffer.ToArray()));

        section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
        Assert.Equal(2, section.Headers.Count);
        Assert.Equal("form-data; name=\"file1\"; filename=\"a色.txt\"", section.Headers["Content-Disposition"][0]);
        Assert.Equal("text/plain", section.Headers["Content-Type"][0]);
        buffer = new MemoryStream();
        await section.Body.CopyToAsync(buffer);
        Assert.Equal("Content of a.txt.\r\n", Encoding.ASCII.GetString(buffer.ToArray()));

        Assert.Null(await reader.ReadNextSectionAsync());
    }

    [Fact]
    public async Task MultipartReader_ThreePartBody_Success()
    {
        var stream = MakeStream(ThreePartBody);
        var reader = new MultipartReader(Boundary, stream);

        var section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
        Assert.Single(section.Headers);
        Assert.Equal("form-data; name=\"text\"", section.Headers["Content-Disposition"][0]);
        var buffer = new MemoryStream();
        await section.Body.CopyToAsync(buffer);
        Assert.Equal("text default", Encoding.ASCII.GetString(buffer.ToArray()));

        section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
        Assert.Equal(2, section.Headers.Count);
        Assert.Equal("form-data; name=\"file1\"; filename=\"a.txt\"", section.Headers["Content-Disposition"][0]);
        Assert.Equal("text/plain", section.Headers["Content-Type"][0]);
        buffer = new MemoryStream();
        await section.Body.CopyToAsync(buffer);
        Assert.Equal("Content of a.txt.\r\n", Encoding.ASCII.GetString(buffer.ToArray()));

        section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
        Assert.Equal(2, section.Headers.Count);
        Assert.Equal("form-data; name=\"file2\"; filename=\"a.html\"", section.Headers["Content-Disposition"][0]);
        Assert.Equal("text/html", section.Headers["Content-Type"][0]);
        buffer = new MemoryStream();
        await section.Body.CopyToAsync(buffer);
        Assert.Equal("<!DOCTYPE html><title>Content of a.html.</title>\r\n", Encoding.ASCII.GetString(buffer.ToArray()));

        Assert.Null(await reader.ReadNextSectionAsync());
    }

    [Fact]
    public void MultipartReader_BufferSizeMustBeLargerThanBoundary_Throws()
    {
        var stream = MakeStream(ThreePartBody);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            var reader = new MultipartReader(Boundary, stream, 5);
        });
    }

    [Fact]
    public async Task MultipartReader_ReadMultipartBodyWithFilesForDeferredCopy_Success()
    {
        var stream = MakeStream(ThreePartBody);
        var reader = new MultipartReader(Boundary, stream);

        await reader.ReadNextSectionAsync(); // skip text field section

        var section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
        Assert.Equal(2, section.Headers.Count);
        Assert.Equal("form-data; name=\"file1\"; filename=\"a.txt\"", section.Headers["Content-Disposition"][0]);
        Assert.Equal("text/plain", section.Headers["Content-Type"][0]);
        var stream1 = section.Body;

        section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
        Assert.Equal(2, section.Headers.Count);
        Assert.Equal("form-data; name=\"file2\"; filename=\"a.html\"", section.Headers["Content-Disposition"][0]);
        Assert.Equal("text/html", section.Headers["Content-Type"][0]);
        var stream2 = section.Body;

        Assert.Null(await reader.ReadNextSectionAsync());

        Assert.True(stream1.CanSeek);
        Assert.Equal(0, stream1.Seek(0, SeekOrigin.Begin));
        var buffer = new MemoryStream();
        await stream1.CopyToAsync(buffer);
        Assert.Equal("Content of a.txt.\r\n", Encoding.ASCII.GetString(buffer.ToArray()));

        Assert.True(stream2.CanSeek);
        Assert.Equal(0, stream2.Seek(0, SeekOrigin.Begin));
        buffer = new MemoryStream();
        await stream2.CopyToAsync(buffer);
        Assert.Equal("<!DOCTYPE html><title>Content of a.html.</title>\r\n", Encoding.ASCII.GetString(buffer.ToArray()));
    }

    [Fact]
    public async Task MultipartReader_TwoPartBodyIncompleteBuffer_TwoSectionsReadSuccessfullyThirdSectionThrows()
    {
        var stream = MakeStream(TwoPartBodyIncompleteBuffer);
        var reader = new MultipartReader(Boundary, stream);
        var buffer = new byte[128];

        //first section can be read successfully
        var section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
        Assert.Single(section.Headers);
        Assert.Equal("form-data; name=\"text\"", section.Headers["Content-Disposition"][0]);
        var read = section.Body.Read(buffer, 0, buffer.Length);
        Assert.Equal("text default", GetString(buffer, read));

        //second section can be read successfully (even though the bottom boundary is truncated)
        section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
        Assert.Equal(2, section.Headers.Count);
        Assert.Equal("form-data; name=\"file1\"; filename=\"a.txt\"", section.Headers["Content-Disposition"][0]);
        Assert.Equal("text/plain", section.Headers["Content-Type"][0]);
        read = section.Body.Read(buffer, 0, buffer.Length);
        Assert.Equal("Content of a.txt.\r\n", GetString(buffer, read));

        await Assert.ThrowsAsync<IOException>(async () =>
        {
            // we'll be unable to ensure enough bytes are buffered to even contain a final boundary
            section = await reader.ReadNextSectionAsync();
        });
    }

    [Fact]
    public async Task MultipartReader_ReadInvalidUtf8Header_ReplacementCharacters()
    {
        var body1 =
"--9051914041544843365972754266\r\n" +
"Content-Disposition: form-data; name=\"text\" filename=\"a";

        var body2 =
".txt\"\r\n" +
"\r\n" +
"text default\r\n" +
"--9051914041544843365972754266--\r\n";
        var stream = new MemoryStream();
        var bytes = Encoding.UTF8.GetBytes(body1);
        stream.Write(bytes, 0, bytes.Length);

        // Write an invalid utf-8 segment in the middle
        stream.Write(new byte[] { 0xC1, 0x21 }, 0, 2);

        bytes = Encoding.UTF8.GetBytes(body2);
        stream.Write(bytes, 0, bytes.Length);
        stream.Seek(0, SeekOrigin.Begin);
        var reader = new MultipartReader(Boundary, stream);

        var section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
        Assert.Single(section.Headers);
        Assert.Equal("form-data; name=\"text\" filename=\"a\uFFFD!.txt\"", section.Headers["Content-Disposition"][0]);
        var buffer = new MemoryStream();
        await section.Body.CopyToAsync(buffer);
        Assert.Equal("text default", Encoding.ASCII.GetString(buffer.ToArray()));

        Assert.Null(await reader.ReadNextSectionAsync());
    }

    [Fact]
    public async Task MultipartReader_ReadInvalidUtf8SurrogateHeader_ReplacementCharacters()
    {
        var body1 =
"--9051914041544843365972754266\r\n" +
"Content-Disposition: form-data; name=\"text\" filename=\"a";

        var body2 =
".txt\"\r\n" +
"\r\n" +
"text default\r\n" +
"--9051914041544843365972754266--\r\n";
        var stream = new MemoryStream();
        var bytes = Encoding.UTF8.GetBytes(body1);
        stream.Write(bytes, 0, bytes.Length);

        // Write an invalid utf-8 segment in the middle
        stream.Write(new byte[] { 0xED, 0xA0, 85 }, 0, 3);

        bytes = Encoding.UTF8.GetBytes(body2);
        stream.Write(bytes, 0, bytes.Length);
        stream.Seek(0, SeekOrigin.Begin);
        var reader = new MultipartReader(Boundary, stream);

        var section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
        Assert.Single(section.Headers);
        Assert.Equal("form-data; name=\"text\" filename=\"a\uFFFD\uFFFDU.txt\"", section.Headers["Content-Disposition"][0]);
        var buffer = new MemoryStream();
        await section.Body.CopyToAsync(buffer);
        Assert.Equal("text default", Encoding.ASCII.GetString(buffer.ToArray()));

        Assert.Null(await reader.ReadNextSectionAsync());
    }

    // MultiPartReader should strip any quotes from the boundary passed in instead of throwing an exception
    [Fact]
    public async Task MultipartReader_StripQuotesFromBoundary()
    {
        var stream = MakeStream(OnePartBody);
        var reader = new MultipartReader(BoundaryWithQuotes, stream);

        var section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
    }

    [Fact]
    public async Task SyncReadWithOffsetWorks()
    {
        var stream = MakeStream(OnePartBody);
        var reader = new MultipartReader(Boundary, stream);
        var buffer = new byte[5];

        var section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
        Assert.Single(section.Headers);
        Assert.Equal("form-data; name=\"text\"", section.Headers["Content-Disposition"][0]);

        var read = section.Body.Read(buffer, 2, buffer.Length - 2);
        Assert.Equal("\0\0tex", GetString(buffer, read + 2));

        read = section.Body.Read(buffer, 1, buffer.Length - 1);
        Assert.Equal("\0t de", GetString(buffer, read + 1));

        read = section.Body.Read(buffer, 0, buffer.Length);
        Assert.Equal("fault", GetString(buffer, read));

        Assert.Null(await reader.ReadNextSectionAsync());
    }

    [Fact]
    public async Task MultipartReader_BoundaryWithUnexpectedTrailingData_ThrowsIOException()
    {
        // Boundary line has garbage data after it that isn't "--" (final boundary marker)
        var body =
"--9051914041544843365972754266\r\n" +
"Content-Disposition: form-data; name=\"text\"\r\n" +
"\r\n" +
"text default\r\n" +
"--9051914041544843365972754266 garbage\r\n";

        var stream = MakeStream(body);
        var reader = new MultipartReader(Boundary, stream);

        var section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);

        await Assert.ThrowsAsync<IOException>(async () =>
        {
            await section.Body.CopyToAsync(new MemoryStream());
        });
    }

    [Fact]
    public async Task MultipartReader_BoundaryWithUnexpectedTrailingData_SyncRead_ThrowsIOException()
    {
        // Same as above but exercises the synchronous Read path
        var body =
"--9051914041544843365972754266\r\n" +
"Content-Disposition: form-data; name=\"text\"\r\n" +
"\r\n" +
"text default\r\n" +
"--9051914041544843365972754266 garbage\r\n";

        var stream = MakeStream(body);
        var reader = new MultipartReader(Boundary, stream);

        var section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);

        var buffer = new byte[1024];
        Assert.Throws<IOException>(() =>
        {
            // Read until the boundary with trailing garbage is encountered
            while (section.Body.Read(buffer, 0, buffer.Length) > 0) { }
        });
    }

    [Fact]
    public async Task MultipartReader_FinalBoundaryWithTrailingWhitespace_Success()
    {
        // Trailing whitespace on the final boundary line is allowed (trimmed)
        var body =
"--9051914041544843365972754266\r\n" +
"Content-Disposition: form-data; name=\"text\"\r\n" +
"\r\n" +
"text default\r\n" +
"--9051914041544843365972754266--   \r\n";

        var stream = MakeStream(body);
        var reader = new MultipartReader(Boundary, stream);

        var section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);
        var buffer = new MemoryStream();
        await section.Body.CopyToAsync(buffer);
        Assert.Equal("text default", Encoding.ASCII.GetString(buffer.ToArray()));

        Assert.Null(await reader.ReadNextSectionAsync());
    }

    [Fact]
    public async Task MultipartReader_IntermediateBoundaryWithTrailingData_ThrowsIOException()
    {
        // Non-final boundary with non-whitespace trailing data should throw
        var body =
"--9051914041544843365972754266\r\n" +
"Content-Disposition: form-data; name=\"text\"\r\n" +
"\r\n" +
"text default\r\n" +
"--9051914041544843365972754266 notwhitespace\r\n" +
"Content-Disposition: form-data; name=\"text2\"\r\n" +
"\r\n" +
"text2\r\n" +
"--9051914041544843365972754266--\r\n";

        var stream = MakeStream(body);
        var reader = new MultipartReader(Boundary, stream);

        var section = await reader.ReadNextSectionAsync();
        Assert.NotNull(section);

        await Assert.ThrowsAsync<IOException>(async () =>
        {
            await section.Body.CopyToAsync(new MemoryStream());
        });
    }
}
