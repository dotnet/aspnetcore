// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Globalization;
using System.IO.Pipelines;
using System.Net.Http;
using System.Runtime.ExceptionServices;
using System.Text;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Internal;
using Microsoft.AspNetCore.InternalTesting;
using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http3;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Microsoft.AspNetCore.Server.Kestrel.Core.Tests;

public class Http3StreamTests : Http3TestBase
{
    [Fact]
    public async Task HelloWorldTest()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "Custom"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_echoApplication, headers);
        await requestStream.SendDataAsync(Encoding.ASCII.GetBytes("Hello world"), endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);

        var responseData = await requestStream.ExpectDataAsync();
        Assert.Equal("Hello world", Encoding.ASCII.GetString(responseData.ToArray()));
    }

    [Fact]
    public async Task UnauthorizedHttpStatusResponse()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(context =>
        {
            context.Response.StatusCode = 401;
            return Task.CompletedTask;
        }, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();
        Assert.Equal("401", responseHeaders[InternalHeaderNames.Status]);

        await requestStream.ExpectReceiveEndOfStream();
    }

    [Fact]
    public async Task EmptyMethod_Reset()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, ""),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_echoApplication, headers);
        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.ProtocolError,
            AssertExpectedErrorMessages,
            CoreStrings.FormatHttp3ErrorMethodInvalid(""));
    }

    [Fact]
    public async Task InvalidCustomMethod_Reset()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "Hello,World"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_echoApplication, headers);
        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.ProtocolError,
            AssertExpectedErrorMessages,
            CoreStrings.FormatHttp3ErrorMethodInvalid("Hello,World"));
    }

    [Fact]
    public async Task CustomMethod_Accepted()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "Custom"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_echoMethod, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal(4, responseHeaders.Count);
        Assert.Contains("date", responseHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
        Assert.Equal("Custom", responseHeaders["Method"]);
        Assert.Equal("0", responseHeaders["content-length"]);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(7)]
    public async Task NonAsciiMethodStart_Reset(int length)
    {
        var method = "\u0100" + new string('A', length - 1);
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, method),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_echoApplication, headers: null);
        var headersEnumerator = requestStream.GetHeadersEnumerator(headers);
        headersEnumerator.EncodingSelector = _ => Encoding.UTF8;
        await requestStream.SendHeadersAsync(headersEnumerator, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.ProtocolError,
            AssertExpectedErrorMessages,
            CoreStrings.FormatHttp3ErrorMethodInvalid(method));
    }

    [Fact]
    public async Task RequestHeadersMaxRequestHeaderFieldSize_EndsStream()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "Custom"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>("test", new string('a', 1024 * 32 + 1))
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_echoApplication, headers);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.InternalError,
            AssertExpectedErrorMessages,
            $"The HTTP headers length exceeded the set limit of {1024 * 32} bytes.");
    }

    [Fact]
    public async Task ConnectMethod_Accepted()
    {
        // :path and :scheme are not allowed, :authority is required
        var headers = new[] { new KeyValuePair<string, string>(InternalHeaderNames.Method, "CONNECT"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80") };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_echoMethod, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal(3, responseHeaders.Count);
        Assert.Contains("date", responseHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
        Assert.Equal("CONNECT", responseHeaders["Method"]);
    }

    [Fact]
    public async Task OptionsStar_LeftOutOfPath()
    {
        var headers = new[] { new KeyValuePair<string, string>(InternalHeaderNames.Method, "OPTIONS"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "*")};

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_echoPath, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal(5, responseHeaders.Count);
        Assert.Contains("date", responseHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
        Assert.Equal("", responseHeaders["path"]);
        Assert.Equal("*", responseHeaders["rawtarget"]);
        Assert.Equal("0", responseHeaders["content-length"]);
    }

    [Fact]
    public async Task OptionsSlash_Accepted()
    {
        var headers = new[] { new KeyValuePair<string, string>(InternalHeaderNames.Method, "OPTIONS"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/")};

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_echoPath, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal(5, responseHeaders.Count);
        Assert.Contains("date", responseHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
        Assert.Equal("/", responseHeaders["path"]);
        Assert.Equal("/", responseHeaders["rawtarget"]);
        Assert.Equal("0", responseHeaders["content-length"]);
    }

    [Fact]
    public async Task PathAndQuery_Separated()
    {
        // :path and :scheme are not allowed, :authority is optional
        var headers = new[] { new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/a/path?a&que%35ry")};

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(context =>
        {
            context.Response.Headers["path"] = context.Request.Path.Value;
            context.Response.Headers["query"] = context.Request.QueryString.Value;
            context.Response.Headers["rawtarget"] = context.Features.Get<IHttpRequestFeature>().RawTarget;
            return Task.CompletedTask;
        }, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal(6, responseHeaders.Count);
        Assert.Contains("date", responseHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
        Assert.Equal("/a/path", responseHeaders["path"]);
        Assert.Equal("?a&que%35ry", responseHeaders["query"]);
        Assert.Equal("/a/path?a&que%35ry", responseHeaders["rawtarget"]);
        Assert.Equal("0", responseHeaders["content-length"]);
    }

    [Theory]
    [InlineData("/a/path?q=a b")]
    [InlineData("/a/path?q=a\tb")]
    [InlineData("/a/path? q=a")]
    public async Task QueryWithInvalidCharacter_Reset(string path)
    {
        var headers = new[] { new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, path)};

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, headers, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.ProtocolError,
            AssertExpectedErrorMessages,
            CoreStrings.FormatHttp3StreamErrorPathInvalid(path));
    }

    // https://www.rfc-editor.org/rfc/rfc9114#section-10.3
    [Theory]
    [InlineData("/a/path?q=a\u0001b")]
    [InlineData("/a/path?q=a\u001Fb")]
    [InlineData("/a/path?q=a\u007Fb")]
    [InlineData("/a/path? ")]
    [InlineData("/a/path?\t")]
    [InlineData("/a/path ")]
    public Task PathWithInvalidFieldValue_StreamError(string path)
    {
        var headers = new[] { new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, path)};

        return HEADERS_Received_InvalidHeaderFields_StreamError(headers, CoreStrings.BadRequest_MalformedRequestInvalidHeaders);
    }

    // https://www.rfc-editor.org/rfc/rfc3986#section-3.4
    [Theory]
    [InlineData("/a/path?")]
    [InlineData("/a/path?a=b&c=d")]
    [InlineData("/a/path?q=a%20b+c/d?e")]
    [InlineData("/a/path?q=~!$'()*,;:@[]")]
    [InlineData("/a/path?q=<>\"\\^`{|}")]
    public async Task QueryWithValidCharacters_Accepted(string path)
    {
        var expectedQuery = path[path.IndexOf('?')..];

        var headers = new[] { new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, path)};

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(context =>
        {
            Assert.Equal("/a/path", context.Request.Path.Value);
            Assert.Equal(expectedQuery, context.Request.QueryString.Value);
            Assert.Equal(path, context.Features.Get<IHttpRequestFeature>().RawTarget);
            return Task.CompletedTask;
        }, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal(3, responseHeaders.Count);
        Assert.Contains("date", responseHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", responseHeaders["content-length"]);
    }

    [Theory]
    [InlineData("/", "/")]
    [InlineData("/a%5E", "/a^")]
    [InlineData("/a%E2%82%AC", "/a€")]
    [InlineData("/a%2Fb", "/a%2Fb")] // Forward slash, not decoded
    [InlineData("/a%b", "/a%b")] // Incomplete encoding, not decoded
    [InlineData("/a/b/c/../d", "/a/b/d")] // Navigation processed
    [InlineData("/a/b/c/../../../../d", "/d")] // Navigation escape prevented
    [InlineData("/a/b/c/.%2E/d", "/a/b/d")] // Decode before navigation processing
    [InlineData("/%23", "/#")]
    [InlineData("/a?q=%23", "/a", "?q=%23")]
    [InlineData("/a%3Fb%23c?q=%23", "/a?b#c", "?q=%23")]
    public async Task Path_DecodedAndNormalized(string input, string expectedPath, string expectedQuery = "")
    {
        // :path and :scheme are not allowed, :authority is optional
        var headers = new[] { new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, input)};

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(context =>
        {
            Assert.Equal(expectedPath, context.Request.Path.Value);
            Assert.Equal(expectedQuery, context.Request.QueryString.Value);
            Assert.Equal(input, context.Features.Get<IHttpRequestFeature>().RawTarget);
            return Task.CompletedTask;
        }, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal(3, responseHeaders.Count);
        Assert.Contains("date", responseHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", responseHeaders["content-length"]);
    }

    [Fact]
    public async Task FragmentInPath_AcceptedWhenEnabled()
    {
        _serviceContext.ServerOptions.AllowFragmentInRequestTarget = true;

        var headers = new[] { new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/a#b?q=v")};

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(context =>
        {
            Assert.Equal("/a#b", context.Request.Path.Value);
            Assert.Equal("?q=v", context.Request.QueryString.Value);
            Assert.Equal("/a#b?q=v", context.Features.Get<IHttpRequestFeature>().RawTarget);
            return Task.CompletedTask;
        }, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal(3, responseHeaders.Count);
        Assert.Contains("date", responseHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", responseHeaders["content-length"]);
    }

    [Theory]
    [InlineData("/#")]
    [InlineData("/a#b?q=v")]
    [InlineData("/a?q=v#")]
    [InlineData("/%61#b")]
    [InlineData("/%61?q=v#")]
    public async Task FragmentInPath_Reset(string path)
    {
        var headers = new[] { new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, path)};

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, headers, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.MessageError,
            AssertExpectedErrorMessages,
            CoreStrings.FormatHttp3StreamErrorPathInvalid(path));
    }

    [Theory]
    [InlineData("/\u0161dmin?x=1")]  // U+0161 (353), truncates to 0x61 = 'a' → "/admin?x=1"
    [InlineData("/\u0170ser")]        // U+0170 (368), truncates to 0x70 = 'p' → "/pser"
    [InlineData("/caf\u0165?q=1")]   // U+0165 (357), truncates to 0x65 = 'e' → "/cafe?q=1
    [InlineData("/a%2F\u00C2\u0080")]
    [InlineData("/a%2F\u00C2\u00A9")]
    [InlineData("/a%2F\u00C3\u00A9")]
    [InlineData("/a%2F\u00E9\u0080\u0080")]
    public async Task NonAsciiPath_Reset(string path)
    {
        await Http3Api.InitializeConnectionAsync(_noopApplication);
        Http3Api.OutboundControlStream = await Http3Api.CreateControlStream();

        var requestStream = await Http3Api.CreateRequestStream(
            headers: (IEnumerable<KeyValuePair<string, string>>)null, endStream: false);

        await requestStream.SendFrameAsync(Http3FrameType.Headers, CreateGetRequestQPackBlock(Encoding.UTF8.GetBytes(path)), endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.ProtocolError,
            AssertExpectedErrorMessages,
            CoreStrings.FormatHttp3StreamErrorPathInvalid(path));
    }

    // https://www.rfc-editor.org/rfc/rfc9114#section-10.3
    [Fact]
    public async Task PathWithInvalidFieldValueAndStaticNameReference_StreamError()
    {
        await Http3Api.InitializeConnectionAsync(_noopApplication);
        Http3Api.OutboundControlStream = await Http3Api.CreateControlStream();

        var requestStream = await Http3Api.CreateRequestStream(
            headers: (IEnumerable<KeyValuePair<string, string>>)null, endStream: false);

        await requestStream.SendFrameAsync(Http3FrameType.Headers, CreateGetRequestQPackBlock("/a\u0001b"u8.ToArray()), endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.MessageError,
            AssertExpectedErrorMessages,
            CoreStrings.BadRequest_MalformedRequestInvalidHeaders);
    }

    // The test client encodes fields as literals without name references, so this encodes :path with a static table name reference.
    private static byte[] CreateGetRequestQPackBlock(byte[] pathBytes)
    {
        var authorityBytes = Encoding.ASCII.GetBytes("localhost:80");
        var qpackBlock = new byte[8 + authorityBytes.Length + pathBytes.Length];
        qpackBlock[0] = 0x00; // Required Insert Count = 0
        qpackBlock[1] = 0x00; // Delta Base = 0
        qpackBlock[2] = 0xD1; // Indexed: :method GET (QPACK static index 17)
        qpackBlock[3] = 0xD6; // Indexed: :scheme http (QPACK static index 22)
        qpackBlock[4] = 0x50; // Literal with static name ref, index 0 (:authority)
        qpackBlock[5] = (byte)authorityBytes.Length; // Value length, no Huffman
        authorityBytes.CopyTo(qpackBlock.AsSpan(6));
        var pathOffset = 6 + authorityBytes.Length;
        qpackBlock[pathOffset] = 0x51; // Literal with static name ref, index 1 (:path)
        qpackBlock[pathOffset + 1] = (byte)pathBytes.Length; // Value length, no Huffman
        pathBytes.CopyTo(qpackBlock.AsSpan(pathOffset + 2));
        return qpackBlock;
    }

    [Theory]
    [InlineData(":path", "/")]
    [InlineData(":scheme", "http")]
    public async Task ConnectMethod_WithSchemeOrPath_Reset(string headerName, string value)
    {
        // :path and :scheme are not allowed, :authority is required
        var headers = new[] { new KeyValuePair<string, string>(InternalHeaderNames.Method, "CONNECT"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(headerName, value) };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, headers, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.ProtocolError,
            AssertExpectedErrorMessages,
            CoreStrings.Http3ErrorConnectMustNotSendSchemeOrPath);
    }

    // https://www.rfc-editor.org/rfc/rfc9114#section-4.4
    [Theory]
    [InlineData(null)]
    [InlineData("localhost:80")]
    public async Task ConnectMethod_MissingAuthority_Reset(string host)
    {
        var headers = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>(InternalHeaderNames.Method, "CONNECT") };
        if (host is not null)
        {
            headers.Add(new KeyValuePair<string, string>("Host", host));
        }

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, headers, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.MessageError,
            AssertExpectedErrorMessages,
            CoreStrings.HttpErrorMissingMandatoryPseudoHeaderFields);
    }

    // A CONNECT request with :protocol follows the :authority rules of other requests.
    // https://www.rfc-editor.org/rfc/rfc8441#section-4
    [Fact]
    public async Task ExtendedConnectMethod_MissingAuthorityAndHost_Reset()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "CONNECT"),
            new KeyValuePair<string, string>(InternalHeaderNames.Protocol, "websocket"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, headers, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.MessageError,
            AssertExpectedErrorMessages,
            CoreStrings.Http3MissingAuthorityOrHost);
    }

    [Theory]
    [InlineData("https")]
    [InlineData("ftp")]
    public async Task SchemeMismatch_Reset(string scheme)
    {
        var headers = new[] { new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, scheme) }; // Not the expected "http"

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, headers, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.ProtocolError,
            AssertExpectedErrorMessages,
            CoreStrings.FormatHttp3StreamErrorSchemeMismatch(scheme, "http"));
    }

    [Theory]
    [InlineData("https")]
    [InlineData("ftp")]
    public async Task SchemeMismatchAllowed_Processed(string scheme)
    {
        _serviceContext.ServerOptions.AllowAlternateSchemes = true;

        var headers = new[] { new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, scheme) }; // Not the expected "http"

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(context =>
        {
            Assert.Equal(scheme, context.Request.Scheme);
            return Task.CompletedTask;
        }, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal(3, responseHeaders.Count);
        Assert.Contains("date", responseHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", responseHeaders["content-length"]);
    }

    [Theory]
    [InlineData("https,http")]
    [InlineData("http://fakehost/")]
    public async Task SchemeMismatchAllowed_InvalidScheme_Reset(string scheme)
    {
        _serviceContext.ServerOptions.AllowAlternateSchemes = true;

        var headers = new[] { new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, scheme) }; // Not the expected "http"

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, headers, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.ProtocolError,
            AssertExpectedErrorMessages,
            CoreStrings.FormatHttp3StreamErrorSchemeMismatch(scheme, "http"));
    }

    // https://www.rfc-editor.org/rfc/rfc9114#section-4.3.1
    [Theory]
    [InlineData("http")]
    [InlineData("https")]
    [InlineData("HTTP")]
    public async Task MissingAuthorityAndHost_Reset(string scheme)
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, scheme),
        };

        var appInvoked = false;
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(context =>
        {
            appInvoked = true;
            return Task.CompletedTask;
        }, headers, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.MessageError,
            AssertExpectedErrorMessages,
            CoreStrings.Http3MissingAuthorityOrHost);

        await requestStream.OnStreamCompletedTask.DefaultTimeout();
        Assert.False(appInvoked);
    }

    [Fact]
    public async Task MissingAuthorityAndHost_AlternateScheme_200Status()
    {
        _serviceContext.ServerOptions.AllowAlternateSchemes = true;

        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "custom"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
    }

    // https://www.rfc-editor.org/rfc/rfc9114#section-4.3.1
    [Theory]
    [InlineData("", null)]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("", "abc")]
    [InlineData("abc", "")]
    public async Task EmptyAuthorityOrHost_Reset(string authority, string host)
    {
        var headers = new List<KeyValuePair<string, string>>
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
        };
        if (authority is not null)
        {
            headers.Add(new KeyValuePair<string, string>(InternalHeaderNames.Authority, authority));
        }
        if (host is not null)
        {
            headers.Add(new KeyValuePair<string, string>("Host", host));
        }

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, headers, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.MessageError,
            AssertExpectedErrorMessages,
            CoreStrings.FormatBadRequest_InvalidHostHeader_Detail(""));
    }

    [Fact]
    public async Task MissingAuthorityFallsBackToHost_200Status()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>("Host", "abc"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_echoHost, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal(4, responseHeaders.Count);
        Assert.Contains("date", responseHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", responseHeaders[HeaderNames.ContentLength]);
        Assert.Equal("abc", responseHeaders[HeaderNames.Host]);
    }

    [Fact]
    public async Task MissingHostFallsBackToAuthority_200Status()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "abc"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_echoHost, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal(4, responseHeaders.Count);
        Assert.Contains("date", responseHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", responseHeaders[HeaderNames.ContentLength]);
        Assert.Equal("abc", responseHeaders[HeaderNames.Host]);
    }

    [Fact]
    public async Task HostMatchesAuthority_200Status()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "abc"),
            new KeyValuePair<string, string>("Host", "abc"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_echoHost, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal(4, responseHeaders.Count);
        Assert.Contains("date", responseHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", responseHeaders[HeaderNames.ContentLength]);
        Assert.Equal("abc", responseHeaders[HeaderNames.Host]);
    }

    [Theory]
    [InlineData("def", "abc")]
    [InlineData("abc", "a=bc")]
    [InlineData("abc", "ABC")]
    [InlineData("abc:80", "abc")]
    public async Task HostDoesNotMatchAuthority_Reset(string authority, string host)
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, authority),
            new KeyValuePair<string, string>("Host", host),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, headers, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.MessageError,
            AssertExpectedErrorMessages,
            CoreStrings.FormatBadRequest_InvalidHostHeader_Detail(host));
    }

    [Fact]
    public async Task AuthorityWithTwoHosts_Reset()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "abc"),
            new KeyValuePair<string, string>("Host", "abc"),
            new KeyValuePair<string, string>("Host", "abc"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, headers, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.MessageError,
            AssertExpectedErrorMessages,
            CoreStrings.FormatBadRequest_InvalidHostHeader_Detail("abc,abc"));
    }

    [Fact]
    public async Task InvalidAuthority_Reset()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "local=host:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, headers, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.MessageError,
            AssertExpectedErrorMessages,
            CoreStrings.FormatBadRequest_InvalidHostHeader_Detail("local=host:80"));
    }

    [Fact]
    public async Task InvalidAuthorityWithValidHost_Reset()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "d=ef"),
            new KeyValuePair<string, string>("Host", "abc"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, headers, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.MessageError,
            AssertExpectedErrorMessages,
            CoreStrings.FormatBadRequest_InvalidHostHeader_Detail("d=ef"));
    }

    [Theory]
    [InlineData("host1", "host2", "host1,host2")]
    [InlineData("host1", "", "host1")]
    public async Task TwoHosts_StreamReset(string host1, string host2, string expectedHost)
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>("Host", host1),
            new KeyValuePair<string, string>("Host", host2),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, headers, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.MessageError,
            AssertExpectedErrorMessages,
            CoreStrings.FormatBadRequest_InvalidHostHeader_Detail(expectedHost));
    }

    [Fact]
    public async Task MaxRequestLineSize_Reset()
    {
        // Default 8kb limit
        // This test has to work around the HPack parser limit for incoming field sizes over 4kb. That's going to be a problem for people with long urls.
        // https://github.com/aspnet/KestrelHttpServer/issues/2872
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET" + new string('a', 1024 * 3)),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/Hello/How/Are/You/" + new string('a', 1024 * 3)),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost" + new string('a', 1024 * 3) + ":80"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, headers, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.RequestRejected,
            AssertExpectedErrorMessages,
            CoreStrings.BadRequest_RequestLineTooLong);
    }

    [Fact]
    public async Task ContentLength_Received_SingleDataFrame_Verified()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "POST"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(HeaderNames.ContentLength, "12"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            var buffer = new byte[100];
            var read = await context.Request.Body.ReadAsync(buffer, 0, buffer.Length);
            Assert.Equal(12, read);
            read = await context.Request.Body.ReadAsync(buffer, 0, buffer.Length);
            Assert.Equal(0, read);
        }, headers, endStream: false);
        await requestStream.SendDataAsync(new byte[12], endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal(3, responseHeaders.Count);
        Assert.Contains("date", responseHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", responseHeaders[HeaderNames.ContentLength]);
    }

    [Fact]
    public async Task ContentLength_Received_MultipleDataFrame_Verified()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "POST"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(HeaderNames.ContentLength, "12"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            var buffer = new byte[100];
            var read = await context.Request.Body.ReadAsync(buffer, 0, buffer.Length);
            var total = read;
            while (read > 0)
            {
                read = await context.Request.Body.ReadAsync(buffer, total, buffer.Length - total);
                total += read;
            }
            Assert.Equal(12, total);
        }, headers, endStream: false);

        await requestStream.SendDataAsync(new byte[1], endStream: false);
        await requestStream.SendDataAsync(new byte[3], endStream: false);
        await requestStream.SendDataAsync(new byte[8], endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal(3, responseHeaders.Count);
        Assert.Contains("date", responseHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", responseHeaders[HeaderNames.ContentLength]);
    }

    [Fact]
    public async Task ContentLength_Received_MultipleDataFrame_ReadViaPipe_Verified()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "POST"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(HeaderNames.ContentLength, "12"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            var readResult = await context.Request.BodyReader.ReadAsync();
            while (!readResult.IsCompleted)
            {
                context.Request.BodyReader.AdvanceTo(readResult.Buffer.Start, readResult.Buffer.End);
                readResult = await context.Request.BodyReader.ReadAsync();
            }

            Assert.Equal(12, readResult.Buffer.Length);
            context.Request.BodyReader.AdvanceTo(readResult.Buffer.End);
        }, headers, endStream: false);

        await requestStream.SendDataAsync(new byte[1], endStream: false);
        await requestStream.SendDataAsync(new byte[3], endStream: false);
        await requestStream.SendDataAsync(new byte[8], endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal(3, responseHeaders.Count);
        Assert.Contains("date", responseHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", responseHeaders[HeaderNames.ContentLength]);
    }

    [Fact]
    public async Task RemoveConnectionSpecificHeaders()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "Custom"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            var response = context.Response;

            response.Headers.Add(HeaderNames.TransferEncoding, "chunked");
            response.Headers.Add(HeaderNames.Upgrade, "websocket");
            response.Headers.Add(HeaderNames.Connection, "Keep-Alive");
            response.Headers.Add(HeaderNames.KeepAlive, "timeout=5, max=1000");
            response.Headers.Add(HeaderNames.ProxyConnection, "keep-alive");

            await response.WriteAsync("Hello world");
        }, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();
        Assert.Equal(2, responseHeaders.Count);

        var responseData = await requestStream.ExpectDataAsync();
        Assert.Equal("Hello world", Encoding.ASCII.GetString(responseData.ToArray()));

        Assert.Contains(LogMessages, m => m.Message.Equals("One or more of the following response headers have been removed because they are invalid for HTTP/2 and HTTP/3 responses: 'Connection', 'Transfer-Encoding', 'Keep-Alive', 'Upgrade' and 'Proxy-Connection'."));
    }

    [Fact]
    public async Task ContentLength_Received_NoDataFrames_Reset()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "POST"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(HeaderNames.ContentLength, "12"),
        };

        var requestDelegateCalled = false;
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(c =>
        {
            // Bad content-length + end stream means the request delegate
            // is never called by the server.
            requestDelegateCalled = true;
            return Task.CompletedTask;
        }, headers, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.ProtocolError,
            AssertExpectedErrorMessages,
            CoreStrings.Http3StreamErrorLessDataThanLength);

        Assert.False(requestDelegateCalled);
    }

    [Fact]
    public async Task EndRequestStream_ContinueReadingFromResponse()
    {
        var headersTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "POST"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var data = new byte[] { 1, 2, 3, 4, 5, 6 };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            await context.Response.BodyWriter.FlushAsync();

            await headersTcs.Task;

            for (var i = 0; i < data.Length; i++)
            {
                await Task.Delay(50);
                await context.Response.BodyWriter.WriteAsync(new byte[] { data[i] });
            }
        }, headers, endStream: true);
        await requestStream.ExpectHeadersAsync();

        headersTcs.SetResult();

        var receivedData = new List<byte>();
        while (receivedData.Count < data.Length)
        {
            var frameData = await requestStream.ExpectDataAsync();
            receivedData.AddRange(frameData.ToArray());
        }

        Assert.Equal(data, receivedData);

        await requestStream.ExpectReceiveEndOfStream();
    }

    [Fact]
    public async Task FlushPipeAsync_OnStoppedHttp3Stream_ReturnsFlushResultWithIsCompletedTrue()
    {
        var appTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requestHeaders = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/hello"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(HeaderNames.ContentType, "application/json")
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            try
            {
                context.Abort();

                var payload = Encoding.ASCII.GetBytes("hello world");
                var result = await context.Response.BodyWriter.WriteAsync(payload);

                Assert.True(result.IsCompleted);
                appTcs.SetResult();
            }
            catch (Exception ex)
            {
                appTcs.SetException(ex);
            }
        }, requestHeaders, endStream: true);

        await requestStream.ExpectReceiveEndOfStream();
        await appTcs.Task.DefaultTimeout();
    }

    [Fact]
    public async Task FlushPipeAsync_OnCanceledPendingFlush_ReturnsFlushResultWithIsCanceledTrue()
    {
        var requestHeaders = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/hello"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(HeaderNames.ContentType, "application/json")
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            context.Response.BodyWriter.CancelPendingFlush();
            var payload = Encoding.ASCII.GetBytes("hello,");
            var cancelledResult = await context.Response.BodyWriter.WriteAsync(payload);
            Assert.True(cancelledResult.IsCanceled);

            var secondPayload = Encoding.ASCII.GetBytes(" world");
            var goodResult = await context.Response.BodyWriter.WriteAsync(secondPayload);
            Assert.False(goodResult.IsCanceled);
        }, requestHeaders, endStream: true);
        await requestStream.ExpectHeadersAsync();

        var response = await requestStream.ExpectDataAsync();
        Assert.Equal("hello,", Encoding.UTF8.GetString(response.Span));

        var secondResponse = await requestStream.ExpectDataAsync();
        Assert.Equal(" world", Encoding.UTF8.GetString(secondResponse.Span));

        await requestStream.ExpectReceiveEndOfStream();
    }

    [Fact]
    public async Task ResponseTrailers_WithoutData_Sent()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "Custom"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(context =>
        {
            var trailersFeature = context.Features.Get<IHttpResponseTrailersFeature>();

            trailersFeature.Trailers.Add("Trailer1", "Value1");
            trailersFeature.Trailers.Add("Trailer2", "Value2");

            return Task.CompletedTask;
        }, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();

        var responseTrailers = await requestStream.ExpectHeadersAsync();

        Assert.Equal(2, responseTrailers.Count);
        Assert.Equal("Value1", responseTrailers["Trailer1"]);
        Assert.Equal("Value2", responseTrailers["Trailer2"]);
    }

    [Fact]
    public async Task ResponseHeaders_WithNonAscii_Throws()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "Custom"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            var trailersFeature = context.Features.Get<IHttpResponseTrailersFeature>();

            Assert.Throws<InvalidOperationException>(() => context.Response.Headers.Append("Custom你好Name", "Custom Value"));
            Assert.Throws<InvalidOperationException>(() => context.Response.ContentType = "Custom 你好 Type");
            Assert.Throws<InvalidOperationException>(() => context.Response.Headers.Append("CustomName", "Custom 你好 Value"));
            Assert.Throws<InvalidOperationException>(() => context.Response.Headers.Append("CustomName", "Custom \r Value"));
            await context.Response.WriteAsync("Hello World");
        }, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();
        var responseData = await requestStream.ExpectDataAsync();
        Assert.Equal("Hello World", Encoding.ASCII.GetString(responseData.ToArray()));

        Assert.Equal(2, responseHeaders.Count);
        Assert.Contains("date", responseHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
    }

    [Fact]
    public async Task ResponseHeaders_WithNonAsciiAndCustomEncoder_Works()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "Custom"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        _serviceContext.ServerOptions.ResponseHeaderEncodingSelector = _ => Encoding.UTF8;
        _serviceContext.ServerOptions.RequestHeaderEncodingSelector = _ => Encoding.UTF8; // Used for decoding response.

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            var trailersFeature = context.Features.Get<IHttpResponseTrailersFeature>();

            Assert.Throws<InvalidOperationException>(() => context.Response.Headers.Append("Custom你好Name", "Custom Value"));
            Assert.Throws<InvalidOperationException>(() => context.Response.Headers.Append("CustomName", "Custom \r Value"));
            context.Response.ContentType = "Custom 你好 Type";
            context.Response.Headers.Append("CustomName", "Custom 你好 Value");
            await context.Response.WriteAsync("Hello World");
        }, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();
        var responseData = await requestStream.ExpectDataAsync();
        Assert.Equal("Hello World", Encoding.ASCII.GetString(responseData.ToArray()));

        Assert.Equal(4, responseHeaders.Count);
        Assert.Contains("date", responseHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
        Assert.Equal("Custom 你好 Type", responseHeaders[HeaderNames.ContentType]);
        Assert.Equal("Custom 你好 Value", responseHeaders["CustomName"]);
    }

    [Fact]
    public async Task ResponseHeaders_WithInvalidValuesAndCustomEncoder_AbortsConnection()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "Custom"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var encoding = Encoding.GetEncoding(Encoding.Latin1.CodePage, EncoderFallback.ExceptionFallback,
            DecoderFallback.ExceptionFallback);
        _serviceContext.ServerOptions.ResponseHeaderEncodingSelector = _ => encoding;

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            context.Response.Headers.Append("CustomName", "Custom 你好 Value");
            await context.Response.WriteAsync("Hello World");
        }, headers, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.InternalError,
            AssertExpectedErrorMessages,
            "");
    }

    [Fact]
    public async Task ResponseTrailers_WithData_Sent()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "Custom"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            var trailersFeature = context.Features.Get<IHttpResponseTrailersFeature>();

            trailersFeature.Trailers.Add("Trailer1", "Value1");
            trailersFeature.Trailers.Add("Trailer2", "Value2");

            await context.Response.WriteAsync("Hello world");
        }, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();
        var responseData = await requestStream.ExpectDataAsync();
        Assert.Equal("Hello world", Encoding.ASCII.GetString(responseData.ToArray()));

        var responseTrailers = await requestStream.ExpectHeadersAsync();

        Assert.Equal(2, responseTrailers.Count);
        Assert.Equal("Value1", responseTrailers["Trailer1"]);
        Assert.Equal("Value2", responseTrailers["Trailer2"]);
    }

    [Fact]
    public async Task ResponseTrailers_WithExeption500_Cleared()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "Custom"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(context =>
        {
            var trailersFeature = context.Features.Get<IHttpResponseTrailersFeature>();

            trailersFeature.Trailers.Add("Trailer1", "Value1");
            trailersFeature.Trailers.Add("Trailer2", "Value2");

            throw new NotImplementedException("Test Exception");
        }, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();

        await requestStream.ExpectReceiveEndOfStream();
    }

    [Fact]
    public async Task ResponseTrailers_WithNonAscii_Throws()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "Custom"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            await context.Response.WriteAsync("Hello World");
            Assert.Throws<InvalidOperationException>(() => context.Response.AppendTrailer("Custom你好Name", "Custom Value"));
            Assert.Throws<InvalidOperationException>(() => context.Response.AppendTrailer("CustomName", "Custom 你好 Value"));
            Assert.Throws<InvalidOperationException>(() => context.Response.AppendTrailer("CustomName", "Custom \r Value"));
            // ETag is one of the few special cased trailers. Accept is not.
            Assert.Throws<InvalidOperationException>(() => context.Features.Get<IHttpResponseTrailersFeature>().Trailers.ETag = "Custom 你好 Tag");
            Assert.Throws<InvalidOperationException>(() => context.Features.Get<IHttpResponseTrailersFeature>().Trailers.Accept = "Custom 你好 Tag");
        }, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();
        var responseData = await requestStream.ExpectDataAsync();
        Assert.Equal("Hello World", Encoding.ASCII.GetString(responseData.ToArray()));
        await requestStream.ExpectReceiveEndOfStream();
    }

    [Fact]
    public async Task ResponseTrailers_WithNonAsciiAndCustomEncoder_Works()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "Custom"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        _serviceContext.ServerOptions.ResponseHeaderEncodingSelector = _ => Encoding.UTF8;
        _serviceContext.ServerOptions.RequestHeaderEncodingSelector = _ => Encoding.UTF8; // Used for decoding response.

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            await context.Response.WriteAsync("Hello World");
            Assert.Throws<InvalidOperationException>(() => context.Response.AppendTrailer("Custom你好Name", "Custom Value"));
            Assert.Throws<InvalidOperationException>(() => context.Response.AppendTrailer("CustomName", "Custom \r Value"));
            context.Response.AppendTrailer("CustomName", "Custom 你好 Value");
            // ETag is one of the few special cased trailers. Accept is not.
            context.Features.Get<IHttpResponseTrailersFeature>().Trailers.ETag = "Custom 你好 Tag";
            context.Features.Get<IHttpResponseTrailersFeature>().Trailers.Accept = "Custom 你好 Accept";
        }, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();
        var responseData = await requestStream.ExpectDataAsync();
        Assert.Equal("Hello World", Encoding.ASCII.GetString(responseData.ToArray()));

        var responseTrailers = await requestStream.ExpectHeadersAsync();
        Assert.Equal(3, responseTrailers.Count);
        Assert.Equal("Custom 你好 Value", responseTrailers["CustomName"]);
        Assert.Equal("Custom 你好 Tag", responseTrailers[HeaderNames.ETag]);
        Assert.Equal("Custom 你好 Accept", responseTrailers[HeaderNames.Accept]);

        await requestStream.ExpectReceiveEndOfStream();
    }

    [Fact]
    public async Task ResponseTrailers_WithInvalidValuesAndCustomEncoder_AbortsConnection()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "Custom"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var encoding = Encoding.GetEncoding(Encoding.Latin1.CodePage, EncoderFallback.ExceptionFallback,
            DecoderFallback.ExceptionFallback);
        _serviceContext.ServerOptions.ResponseHeaderEncodingSelector = _ => encoding;

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            await context.Response.WriteAsync("Hello World");
            context.Response.AppendTrailer("CustomName", "Custom 你好 Value");
        }, headers, endStream: true);

        var responseHeaders = await requestStream.ExpectHeadersAsync();
        var responseData = await requestStream.ExpectDataAsync();
        Assert.Equal("Hello World", Encoding.ASCII.GetString(responseData.ToArray()));

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.InternalError,
            AssertExpectedErrorMessages,
            "");
    }

    [Fact]
    public async Task ResetStream_ReturnStreamError()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "Custom"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(context =>
        {
            var resetFeature = context.Features.Get<IHttpResetFeature>();

            resetFeature.Reset((int)Http3ErrorCode.RequestCancelled);

            return Task.CompletedTask;
        }, headers, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.RequestCancelled,
            AssertExpectedErrorMessages,
            CoreStrings.FormatHttp3StreamResetByApplication(Http3Formatting.ToFormattedErrorCode(Http3ErrorCode.RequestCancelled)));
    }

    [Fact]
    public async Task CompleteAsync_BeforeBodyStarted_SendsHeadersWithEndStream()
    {
        var startingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var appTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clientTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            try
            {
                context.Response.OnStarting(() => { startingTcs.SetResult(); return Task.CompletedTask; });
                await context.Response.CompleteAsync().DefaultTimeout();

                Assert.True(startingTcs.Task.IsCompletedSuccessfully); // OnStarting got called.
                Assert.True(context.Response.Headers.IsReadOnly);
                Assert.True(context.Features.Get<IHttpResponseTrailersFeature>().Trailers.IsReadOnly);

                // Make sure the client gets our results from CompleteAsync instead of from the request delegate exiting.
                await clientTcs.Task.DefaultTimeout();
                appTcs.SetResult();
            }
            catch (Exception ex)
            {
                appTcs.SetException(ex);
            }
        }, headers, endStream: true);

        var decodedHeaders = await requestStream.ExpectHeadersAsync();

        clientTcs.SetResult();
        await appTcs.Task;

        Assert.Equal(3, decodedHeaders.Count);
        Assert.Contains("date", decodedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", decodedHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", decodedHeaders["content-length"]);

        await requestStream.ExpectReceiveEndOfStream();
    }

    [Fact]
    public async Task CompleteAsync_BeforeBodyStarted_WithTrailers_SendsHeadersAndTrailersWithEndStream()
    {
        var startingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var appTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clientTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            try
            {
                context.Response.OnStarting(() => { startingTcs.SetResult(); return Task.CompletedTask; });
                context.Response.AppendTrailer("CustomName", "Custom Value");

                await context.Response.CompleteAsync().DefaultTimeout();
                await context.Response.CompleteAsync().DefaultTimeout(); // Can be called twice, no-ops

                Assert.True(startingTcs.Task.IsCompletedSuccessfully); // OnStarting got called.
                Assert.True(context.Response.Headers.IsReadOnly);
                Assert.True(context.Features.Get<IHttpResponseTrailersFeature>().Trailers.IsReadOnly);

                // Make sure the client gets our results from CompleteAsync instead of from the request delegate exiting.
                await clientTcs.Task.DefaultTimeout();
                appTcs.SetResult();
            }
            catch (Exception ex)
            {
                appTcs.SetException(ex);
            }
        }, headers, endStream: true);

        var decodedHeaders = await requestStream.ExpectHeadersAsync();
        var decodedTrailers = await requestStream.ExpectHeadersAsync();

        clientTcs.SetResult();
        await appTcs.Task;

        await requestStream.ExpectReceiveEndOfStream();

        Assert.Equal(3, decodedHeaders.Count);
        Assert.Contains("date", decodedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", decodedHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", decodedHeaders["content-length"]);

        Assert.Single(decodedTrailers);
        Assert.Equal("Custom Value", decodedTrailers["CustomName"]);
    }

    [Fact]
    public async Task CompleteAsync_BeforeBodyStarted_WithTrailers_TruncatedContentLength_ThrowsAnd500()
    {
        var startingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var appTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            try
            {
                context.Response.OnStarting(() => { startingTcs.SetResult(); return Task.CompletedTask; });

                context.Response.ContentLength = 25;
                context.Response.AppendTrailer("CustomName", "Custom Value");

                var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => context.Response.CompleteAsync().DefaultTimeout());
                Assert.Equal(CoreStrings.FormatTooFewBytesWritten(0, 25), ex.Message);

                Assert.True(startingTcs.Task.IsCompletedSuccessfully);
                Assert.False(context.Response.Headers.IsReadOnly);
                Assert.False(context.Features.Get<IHttpResponseTrailersFeature>().Trailers.IsReadOnly);

                appTcs.SetResult();
            }
            catch (Exception ex)
            {
                appTcs.SetException(ex);
            }
        }, headers, endStream: true);

        var decodedHeaders = await requestStream.ExpectHeadersAsync();

        await appTcs.Task;

        await requestStream.ExpectReceiveEndOfStream();

        Assert.Equal(3, decodedHeaders.Count);
        Assert.Contains("date", decodedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("500", decodedHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", decodedHeaders[HeaderNames.ContentLength]);
    }

    [Fact]
    public async Task CompleteAsync_AfterBodyStarted_SendsBodyWithEndStream()
    {
        var startingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var appTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clientTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            try
            {
                context.Response.OnStarting(() => { startingTcs.SetResult(); return Task.CompletedTask; });

                await context.Response.WriteAsync("Hello World");
                Assert.True(startingTcs.Task.IsCompletedSuccessfully); // OnStarting got called.
                Assert.True(context.Response.Headers.IsReadOnly);

                await context.Response.CompleteAsync().DefaultTimeout();
                await context.Response.CompleteAsync().DefaultTimeout(); // Can be called twice, no-ops

                Assert.True(context.Features.Get<IHttpResponseTrailersFeature>().Trailers.IsReadOnly);

                // Make sure the client gets our results from CompleteAsync instead of from the request delegate exiting.
                await clientTcs.Task.DefaultTimeout();
                appTcs.SetResult();
            }
            catch (Exception ex)
            {
                appTcs.SetException(ex);
            }
        }, headers, endStream: true);

        var decodedHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal(2, decodedHeaders.Count);
        Assert.Contains("date", decodedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", decodedHeaders[InternalHeaderNames.Status]);

        var data = await requestStream.ExpectDataAsync();

        Assert.Equal("Hello World", Encoding.UTF8.GetString(data.Span));

        clientTcs.SetResult();
        await appTcs.Task;

        await requestStream.ExpectReceiveEndOfStream();
    }

    [Fact]
    public async Task CompleteAsync_WriteAfterComplete_Throws()
    {
        var startingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var appTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clientTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            try
            {
                context.Response.OnStarting(() => { startingTcs.SetResult(); return Task.CompletedTask; });
                await context.Response.CompleteAsync().DefaultTimeout();

                Assert.True(startingTcs.Task.IsCompletedSuccessfully); // OnStarting got called.
                Assert.True(context.Response.Headers.IsReadOnly);
                Assert.True(context.Features.Get<IHttpResponseTrailersFeature>().Trailers.IsReadOnly);

                var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => context.Response.WriteAsync("2 Hello World").DefaultTimeout());
                Assert.Equal("Writing is not allowed after writer was completed.", ex.Message);

                // Make sure the client gets our results from CompleteAsync instead of from the request delegate exiting.
                await clientTcs.Task.DefaultTimeout();
                appTcs.SetResult();
            }
            catch (Exception ex)
            {
                appTcs.SetException(ex);
            }
        }, headers, endStream: true);

        var decodedHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal(3, decodedHeaders.Count);
        Assert.Contains("date", decodedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", decodedHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", decodedHeaders[HeaderNames.ContentLength]);

        clientTcs.SetResult();
        await appTcs.Task;

        await requestStream.ExpectReceiveEndOfStream();
    }

    [Fact]
    public async Task CompleteAsync_WriteAgainAfterComplete_Throws()
    {
        var startingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var appTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clientTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            try
            {
                context.Response.OnStarting(() => { startingTcs.SetResult(); return Task.CompletedTask; });

                await context.Response.WriteAsync("Hello World").DefaultTimeout();
                Assert.True(startingTcs.Task.IsCompletedSuccessfully); // OnStarting got called.
                Assert.True(context.Response.Headers.IsReadOnly);

                await context.Response.CompleteAsync().DefaultTimeout();

                Assert.True(context.Features.Get<IHttpResponseTrailersFeature>().Trailers.IsReadOnly);

                var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => context.Response.WriteAsync("2 Hello World").DefaultTimeout());
                Assert.Equal("Writing is not allowed after writer was completed.", ex.Message);

                // Make sure the client gets our results from CompleteAsync instead of from the request delegate exiting.
                await clientTcs.Task.DefaultTimeout();
                appTcs.SetResult();
            }
            catch (Exception ex)
            {
                appTcs.SetException(ex);
            }
        }, headers, endStream: true);

        var decodedHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal(2, decodedHeaders.Count);
        Assert.Contains("date", decodedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", decodedHeaders[InternalHeaderNames.Status]);

        var data = await requestStream.ExpectDataAsync();
        Assert.Equal("Hello World", Encoding.UTF8.GetString(data.Span));

        clientTcs.SetResult();
        await appTcs.Task;

        await requestStream.ExpectReceiveEndOfStream();
    }

    [Fact]
    public async Task CompleteAsync_AdvanceAfterComplete_AdvanceThrows()
    {
        var tcs = new TaskCompletionSource();
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            var memory = context.Response.BodyWriter.GetMemory(12);
            await context.Response.CompleteAsync();
            try
            {
                context.Response.BodyWriter.Advance(memory.Length);
            }
            catch (InvalidOperationException)
            {
                tcs.SetResult();
                return;
            }

            Assert.True(false);
        }, headers, endStream: true);

        var decodedHeaders = await requestStream.ExpectHeadersAsync();

        Assert.Equal(3, decodedHeaders.Count);
        Assert.Contains("date", decodedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", decodedHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", decodedHeaders["content-length"]);

        await tcs.Task.DefaultTimeout();

        await requestStream.ExpectReceiveEndOfStream();
    }

    [Fact]
    public async Task CompleteAsync_AfterPipeWrite_WithTrailers_SendsBodyAndTrailersWithEndStream()
    {
        var startingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var appTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clientTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            try
            {
                context.Response.OnStarting(() => { startingTcs.SetResult(); return Task.CompletedTask; });

                var buffer = context.Response.BodyWriter.GetMemory();
                var length = Encoding.UTF8.GetBytes("Hello World", buffer.Span);
                context.Response.BodyWriter.Advance(length);

                Assert.False(startingTcs.Task.IsCompletedSuccessfully); // OnStarting did not get called.
                Assert.False(context.Response.Headers.IsReadOnly);

                context.Response.AppendTrailer("CustomName", "Custom Value");

                await context.Response.CompleteAsync().DefaultTimeout();
                Assert.True(startingTcs.Task.IsCompletedSuccessfully); // OnStarting got called.
                Assert.True(context.Response.Headers.IsReadOnly);

                Assert.True(context.Features.Get<IHttpResponseTrailersFeature>().Trailers.IsReadOnly);

                // Make sure the client gets our results from CompleteAsync instead of from the request delegate exiting.
                await clientTcs.Task.DefaultTimeout();
                appTcs.SetResult();
            }
            catch (Exception ex)
            {
                appTcs.SetException(ex);
            }
        }, headers, endStream: true);

        var decodedHeaders = await requestStream.ExpectHeadersAsync();
        Assert.Equal(2, decodedHeaders.Count);
        Assert.Contains("date", decodedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", decodedHeaders[InternalHeaderNames.Status]);

        var data = await requestStream.ExpectDataAsync();
        Assert.Equal("Hello World", Encoding.UTF8.GetString(data.Span));

        var decodedTrailers = await requestStream.ExpectHeadersAsync();
        Assert.Equal("Custom Value", decodedTrailers["CustomName"]);

        clientTcs.SetResult();
        await appTcs.Task;

        await requestStream.ExpectReceiveEndOfStream();
    }

    [Fact]
    public async Task CompleteAsync_AfterBodyStarted_WithTrailers_SendsBodyAndTrailersWithEndStream()
    {
        var startingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var appTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clientTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            try
            {
                context.Response.OnStarting(() => { startingTcs.SetResult(); return Task.CompletedTask; });

                await context.Response.WriteAsync("Hello World");
                Assert.True(startingTcs.Task.IsCompletedSuccessfully); // OnStarting got called.
                Assert.True(context.Response.Headers.IsReadOnly);

                context.Response.AppendTrailer("CustomName", "Custom Value");

                await context.Response.CompleteAsync().DefaultTimeout();

                Assert.True(context.Features.Get<IHttpResponseTrailersFeature>().Trailers.IsReadOnly);

                // Make sure the client gets our results from CompleteAsync instead of from the request delegate exiting.
                await clientTcs.Task.DefaultTimeout();
                appTcs.SetResult();
            }
            catch (Exception ex)
            {
                appTcs.SetException(ex);
            }
        }, headers, endStream: true);

        var decodedHeaders = await requestStream.ExpectHeadersAsync();
        Assert.Equal(2, decodedHeaders.Count);
        Assert.Contains("date", decodedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", decodedHeaders[InternalHeaderNames.Status]);

        var data = await requestStream.ExpectDataAsync();
        Assert.Equal("Hello World", Encoding.UTF8.GetString(data.Span));

        var decodedTrailers = await requestStream.ExpectHeadersAsync();
        Assert.Equal("Custom Value", decodedTrailers["CustomName"]);

        clientTcs.SetResult();
        await appTcs.Task;

        await requestStream.ExpectReceiveEndOfStream();
    }

    [Fact]
    public async Task CompleteAsync_AfterBodyStarted_WithTrailers_TruncatedContentLength_ThrowsAndReset()
    {
        var startingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var appTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clientTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            try
            {
                context.Response.OnStarting(() => { startingTcs.SetResult(); return Task.CompletedTask; });

                context.Response.ContentLength = 25;
                await context.Response.WriteAsync("Hello World");
                Assert.True(startingTcs.Task.IsCompletedSuccessfully); // OnStarting got called.
                Assert.True(context.Response.Headers.IsReadOnly);

                context.Response.AppendTrailer("CustomName", "Custom Value");

                var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => context.Response.CompleteAsync().DefaultTimeout());
                Assert.Equal(CoreStrings.FormatTooFewBytesWritten(11, 25), ex.Message);

                Assert.False(context.Features.Get<IHttpResponseTrailersFeature>().Trailers.IsReadOnly);

                // Make sure the client gets our results from CompleteAsync instead of from the request delegate exiting.
                await clientTcs.Task.DefaultTimeout();
                appTcs.SetResult();
            }
            catch (Exception ex)
            {
                appTcs.SetException(ex);
            }
        }, headers, endStream: true);

        var decodedHeaders = await requestStream.ExpectHeadersAsync();
        Assert.Equal(3, decodedHeaders.Count);
        Assert.Contains("date", decodedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", decodedHeaders[InternalHeaderNames.Status]);
        Assert.Equal("25", decodedHeaders[HeaderNames.ContentLength]);

        var data = await requestStream.ExpectDataAsync();
        Assert.Equal("Hello World", Encoding.UTF8.GetString(data.Span));

        clientTcs.SetResult();

        await requestStream.WaitForStreamErrorAsync(Http3ErrorCode.InternalError,
            expectedErrorMessage: CoreStrings.FormatTooFewBytesWritten(11, 25));

        await appTcs.Task;
    }

    [Fact]
    public async Task PipeWriterComplete_AfterBodyStarted_WithTrailers_TruncatedContentLength_ThrowsAndReset()
    {
        var startingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var appTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clientTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            try
            {
                context.Response.OnStarting(() => { startingTcs.SetResult(); return Task.CompletedTask; });

                context.Response.ContentLength = 25;
                await context.Response.WriteAsync("Hello World");
                Assert.True(startingTcs.Task.IsCompletedSuccessfully); // OnStarting got called.
                Assert.True(context.Response.Headers.IsReadOnly);

                context.Response.AppendTrailer("CustomName", "Custom Value");

                var ex = Assert.Throws<InvalidOperationException>(() => context.Response.BodyWriter.Complete());
                Assert.Equal(CoreStrings.FormatTooFewBytesWritten(11, 25), ex.Message);

                Assert.False(context.Features.Get<IHttpResponseTrailersFeature>().Trailers.IsReadOnly);

                // Make sure the client gets our results from CompleteAsync instead of from the request delegate exiting.
                await clientTcs.Task.DefaultTimeout();
                appTcs.SetResult();
            }
            catch (Exception ex)
            {
                appTcs.SetException(ex);
            }
        }, headers, endStream: true);

        var decodedHeaders = await requestStream.ExpectHeadersAsync();
        Assert.Equal(3, decodedHeaders.Count);
        Assert.Contains("date", decodedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", decodedHeaders[InternalHeaderNames.Status]);
        Assert.Equal("25", decodedHeaders[HeaderNames.ContentLength]);

        var data = await requestStream.ExpectDataAsync();
        Assert.Equal("Hello World", Encoding.UTF8.GetString(data.Span));

        clientTcs.SetResult();

        await requestStream.WaitForStreamErrorAsync(Http3ErrorCode.InternalError,
            expectedErrorMessage: CoreStrings.FormatTooFewBytesWritten(11, 25));

        await appTcs.Task;
    }

    [Fact]
    public async Task AbortAfterCompleteAsync_GETWithResponseBodyAndTrailers_ResetsAfterResponse()
    {
        var startingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var appTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clientTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            try
            {
                context.Response.OnStarting(() => { startingTcs.SetResult(); return Task.CompletedTask; });

                await context.Response.WriteAsync("Hello World");
                Assert.True(startingTcs.Task.IsCompletedSuccessfully); // OnStarting got called.
                Assert.True(context.Response.Headers.IsReadOnly);

                context.Response.AppendTrailer("CustomName", "Custom Value");

                await context.Response.CompleteAsync().DefaultTimeout();

                Assert.True(context.Features.Get<IHttpResponseTrailersFeature>().Trailers.IsReadOnly);

                // RequestAborted will no longer fire after CompleteAsync.
                Assert.False(context.RequestAborted.CanBeCanceled);
                context.Abort();

                // Make sure the client gets our results from CompleteAsync instead of from the request delegate exiting.
                await clientTcs.Task.DefaultTimeout();
                appTcs.SetResult();
            }
            catch (Exception ex)
            {
                appTcs.SetException(ex);
            }
        }, headers, endStream: true);

        var decodedHeaders = await requestStream.ExpectHeadersAsync();
        Assert.Equal(2, decodedHeaders.Count);
        Assert.Contains("date", decodedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", decodedHeaders[InternalHeaderNames.Status]);

        var data = await requestStream.ExpectDataAsync();
        Assert.Equal("Hello World", Encoding.UTF8.GetString(data.Span));

        var decodedTrailers = await requestStream.ExpectHeadersAsync();
        Assert.Equal("Custom Value", decodedTrailers["CustomName"]);

        await requestStream.WaitForStreamErrorAsync(Http3ErrorCode.InternalError, expectedErrorMessage: null);

        clientTcs.SetResult();
        await appTcs.Task;
    }

    [Fact]
    public async Task AbortAfterCompleteAsync_POSTWithResponseBodyAndTrailers_RequestBodyThrows()
    {
        var startingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var appTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clientTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "POST"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            try
            {
                var requestBodyTask = context.Request.BodyReader.ReadAsync();

                context.Response.OnStarting(() => { startingTcs.SetResult(); return Task.CompletedTask; });

                await context.Response.WriteAsync("Hello World");
                Assert.True(startingTcs.Task.IsCompletedSuccessfully); // OnStarting got called.
                Assert.True(context.Response.Headers.IsReadOnly);

                context.Response.AppendTrailer("CustomName", "Custom Value");

                await context.Response.CompleteAsync().DefaultTimeout();

                Assert.True(context.Features.Get<IHttpResponseTrailersFeature>().Trailers.IsReadOnly);

                // RequestAborted will no longer fire after CompleteAsync.
                Assert.False(context.RequestAborted.CanBeCanceled);
                context.Abort();

                await Assert.ThrowsAsync<TaskCanceledException>(async () => await requestBodyTask);
                await Assert.ThrowsAsync<ConnectionAbortedException>(async () => await context.Request.BodyReader.ReadAsync());

                // Make sure the client gets our results from CompleteAsync instead of from the request delegate exiting.
                await clientTcs.Task.DefaultTimeout();
                appTcs.SetResult();
            }
            catch (Exception ex)
            {
                appTcs.SetException(ex);
            }
        }, headers, endStream: false);

        var decodedHeaders = await requestStream.ExpectHeadersAsync();
        Assert.Equal(2, decodedHeaders.Count);
        Assert.Contains("date", decodedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", decodedHeaders[InternalHeaderNames.Status]);

        var data = await requestStream.ExpectDataAsync();
        Assert.Equal("Hello World", Encoding.UTF8.GetString(data.Span));

        var decodedTrailers = await requestStream.ExpectHeadersAsync();
        Assert.Equal("Custom Value", decodedTrailers["CustomName"]);

        await requestStream.WaitForStreamErrorAsync(Http3ErrorCode.InternalError, expectedErrorMessage: null);

        clientTcs.SetResult();
        await appTcs.Task;
    }

    [Fact]
    public async Task ResetAfterCompleteAsync_GETWithResponseBodyAndTrailers_ResetsAfterResponse()
    {
        var startingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var appTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clientTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            try
            {
                context.Response.OnStarting(() => { startingTcs.SetResult(); return Task.CompletedTask; });

                await context.Response.WriteAsync("Hello World");
                Assert.True(startingTcs.Task.IsCompletedSuccessfully); // OnStarting got called.
                Assert.True(context.Response.Headers.IsReadOnly);

                context.Response.AppendTrailer("CustomName", "Custom Value");

                await context.Response.CompleteAsync().DefaultTimeout();

                Assert.True(context.Features.Get<IHttpResponseTrailersFeature>().Trailers.IsReadOnly);

                // RequestAborted will no longer fire after CompleteAsync.
                Assert.False(context.RequestAborted.CanBeCanceled);
                var resetFeature = context.Features.Get<IHttpResetFeature>();
                Assert.NotNull(resetFeature);
                resetFeature.Reset((int)Http3ErrorCode.NoError);

                // Make sure the client gets our results from CompleteAsync instead of from the request delegate exiting.
                await clientTcs.Task.DefaultTimeout();
                appTcs.SetResult();
            }
            catch (Exception ex)
            {
                appTcs.SetException(ex);
            }
        }, headers, endStream: true);

        var decodedHeaders = await requestStream.ExpectHeadersAsync();
        Assert.Equal(2, decodedHeaders.Count);
        Assert.Contains("date", decodedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", decodedHeaders[InternalHeaderNames.Status]);

        var data = await requestStream.ExpectDataAsync();
        Assert.Equal("Hello World", Encoding.UTF8.GetString(data.Span));

        var decodedTrailers = await requestStream.ExpectHeadersAsync();
        Assert.Equal("Custom Value", decodedTrailers["CustomName"]);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.NoError,
            expectedErrorMessage: "The HTTP/3 stream was reset by the application with error code H3_NO_ERROR.");

        clientTcs.SetResult();
        await appTcs.Task;
    }

    [Fact]
    public async Task ResetAfterCompleteAsync_POSTWithResponseBodyAndTrailers_RequestBodyThrows()
    {
        var startingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var appTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clientTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "POST"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            try
            {
                var requestBodyTask = context.Request.BodyReader.ReadAsync();

                context.Response.OnStarting(() => { startingTcs.SetResult(); return Task.CompletedTask; });

                await context.Response.WriteAsync("Hello World");
                Assert.True(startingTcs.Task.IsCompletedSuccessfully); // OnStarting got called.
                Assert.True(context.Response.Headers.IsReadOnly);

                context.Response.AppendTrailer("CustomName", "Custom Value");

                await context.Response.CompleteAsync().DefaultTimeout();

                Assert.True(context.Features.Get<IHttpResponseTrailersFeature>().Trailers.IsReadOnly);

                // RequestAborted will no longer fire after CompleteAsync.
                Assert.False(context.RequestAborted.CanBeCanceled);
                var resetFeature = context.Features.Get<IHttpResetFeature>();
                Assert.NotNull(resetFeature);
                resetFeature.Reset((int)Http3ErrorCode.NoError);

                await Assert.ThrowsAsync<TaskCanceledException>(async () => await requestBodyTask);
                await Assert.ThrowsAsync<ConnectionAbortedException>(async () => await context.Request.BodyReader.ReadAsync());

                // Make sure the client gets our results from CompleteAsync instead of from the request delegate exiting.
                await clientTcs.Task.DefaultTimeout();
                appTcs.SetResult();
            }
            catch (Exception ex)
            {
                appTcs.SetException(ex);
            }
        }, headers, endStream: false);

        var decodedHeaders = await requestStream.ExpectHeadersAsync();
        Assert.Equal(2, decodedHeaders.Count);
        Assert.Contains("date", decodedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", decodedHeaders[InternalHeaderNames.Status]);

        var data = await requestStream.ExpectDataAsync();
        Assert.Equal("Hello World", Encoding.UTF8.GetString(data.Span));

        var decodedTrailers = await requestStream.ExpectHeadersAsync();
        Assert.Equal("Custom Value", decodedTrailers["CustomName"]);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.NoError,
            expectedErrorMessage: "The HTTP/3 stream was reset by the application with error code H3_NO_ERROR.");

        clientTcs.SetResult();
        await appTcs.Task;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DataBeforeHeaders_UnexpectedFrameError(bool pendingStreamsEnabled)
    {
        Http3Api._serviceContext.ServerOptions.EnableWebTransportAndH3Datagrams = pendingStreamsEnabled;

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, null);

        await (pendingStreamsEnabled ? requestStream.OnUnidentifiedStreamCreatedTask : requestStream.OnStreamCreatedTask);

        await requestStream.SendDataAsync(Encoding.UTF8.GetBytes("This is invalid."));

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.UnexpectedFrame,
            expectedErrorMessage: CoreStrings.Http3StreamErrorDataReceivedBeforeHeaders);
    }

    [Fact]
    public async Task RequestTrailers_CanReadTrailersFromRequest()
    {
        string testValue = null;

        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        var trailers = new[]
        {
                new KeyValuePair<string, string>("TestName", "TestValue"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async c =>
        {
            await c.Request.Body.DrainAsync(default);

            testValue = c.Request.GetTrailer("TestName");
        }, headers, endStream: false);
        await requestStream.SendDataAsync(Encoding.UTF8.GetBytes("Hello world"));
        await requestStream.SendHeadersAsync(trailers, endStream: true);

        await requestStream.ExpectHeadersAsync();

        Assert.Equal("TestValue", testValue);

        await requestStream.ExpectReceiveEndOfStream();
    }

    [Theory]
    [InlineData("\r")]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task RequestTrailers_ContainsNewlines(string newlineChars)
    {

        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var trailerWithNewlines = new[]
        {
            new KeyValuePair<string, string>("contains-newlines", newlineChars),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_echoApplication, headers, endStream: false);
        await requestStream.SendHeadersAsync(trailerWithNewlines, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.MessageError,
            expectedErrorMessage: CoreStrings.BadRequest_MalformedRequestInvalidHeaders);
    }

    [Fact]
    public async Task FrameAfterTrailers_UnexpectedFrameError()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        var trailers = new[]
        {
                new KeyValuePair<string, string>("TestName", "TestValue"),
            };
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async c =>
        {
            // Send headers
            await c.Response.Body.FlushAsync();

            await tcs.Task;
        }, headers, endStream: false);

        await requestStream.ExpectHeadersAsync();

        await requestStream.SendDataAsync(Encoding.UTF8.GetBytes("Hello world"));
        await requestStream.SendHeadersAsync(trailers, endStream: false);
        await requestStream.SendDataAsync(Encoding.UTF8.GetBytes("This is invalid."));

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.UnexpectedFrame,
            expectedErrorMessage: CoreStrings.FormatHttp3StreamErrorFrameReceivedAfterTrailers(Http3Formatting.ToFormattedType(Http3FrameType.Data)));

        tcs.SetResult();

        await Http3Api.WaitForConnectionErrorAsync<ConnectionAbortedException>(
            ignoreNonGoAwayFrames: false,
            expectedLastStreamId: null,
            Http3ErrorCode.UnexpectedFrame,
            null);
        MetricsAssert.Equal(ConnectionEndReason.UnexpectedFrame, Http3Api.ConnectionTags);
    }

    [Fact]
    public async Task TrailersWithoutEndingStream_ErrorAccessingTrailers()
    {
        var readTrailersTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var syncPoint = new SyncPoint();
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        var trailers = new[]
        {
                new KeyValuePair<string, string>("TestName", "TestValue"),
            };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async c =>
        {
            var data = new byte[1024];
            await c.Request.Body.ReadAsync(data);

            await syncPoint.WaitToContinue();

            try
            {
                c.Request.GetTrailer("TestName");
            }
            catch (Exception ex)
            {
                readTrailersTcs.TrySetException(ex);
                throw;
            }
        }, headers, endStream: false);
        await requestStream.SendDataAsync(Encoding.UTF8.GetBytes("Hello world"));
        await requestStream.SendHeadersAsync(trailers, endStream: false);

        await syncPoint.WaitForSyncPoint().DefaultTimeout();
        syncPoint.Continue();

        // Stream not ended after trailing headers.
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => readTrailersTcs.Task).DefaultTimeout();
        Assert.Equal("The request trailers are not available yet. They may not be available until the full request body is read.", ex.Message);
    }

    [Theory]
    [InlineData(nameof(Http3FrameType.MaxPushId), true)]
    [InlineData(nameof(Http3FrameType.Settings), true)]
    [InlineData(nameof(Http3FrameType.CancelPush), true)]
    [InlineData(nameof(Http3FrameType.GoAway), true)]
    [InlineData(nameof(Http3FrameType.MaxPushId), false)]
    [InlineData(nameof(Http3FrameType.Settings), false)]
    [InlineData(nameof(Http3FrameType.CancelPush), false)]
    [InlineData(nameof(Http3FrameType.GoAway), false)]
    public async Task UnexpectedRequestFrame(string frameType, bool pendingStreamsEnabled)
    {
        Http3Api._serviceContext.ServerOptions.EnableWebTransportAndH3Datagrams = pendingStreamsEnabled;

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_echoApplication, null);

        await (pendingStreamsEnabled ? requestStream.OnUnidentifiedStreamCreatedTask : requestStream.OnStreamCreatedTask);

        var f = Enum.Parse<Http3FrameType>(frameType);
        await requestStream.SendFrameAsync(f, Memory<byte>.Empty);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.UnexpectedFrame,
            expectedErrorMessage: CoreStrings.FormatHttp3ErrorUnsupportedFrameOnRequestStream(Http3Formatting.ToFormattedType(f)));

        await Http3Api.WaitForConnectionErrorAsync<Http3ConnectionErrorException>(
            ignoreNonGoAwayFrames: true,
            expectedLastStreamId: 4,
            expectedErrorCode: Http3ErrorCode.UnexpectedFrame,
            matchExpectedErrorMessage: AssertExpectedErrorMessages,
            expectedErrorMessage: CoreStrings.FormatHttp3ErrorUnsupportedFrameOnRequestStream(Http3Formatting.ToFormattedType(f)));
        MetricsAssert.Equal(ConnectionEndReason.UnexpectedFrame, Http3Api.ConnectionTags);
    }

    [Theory]
    [InlineData(nameof(Http3FrameType.PushPromise))]
    public async Task UnexpectedServerFrame(string frameType)
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_echoApplication, headers);

        await requestStream.OnStreamCreatedTask;

        var f = Enum.Parse<Http3FrameType>(frameType);
        await requestStream.SendFrameAsync(f, Memory<byte>.Empty);

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.UnexpectedFrame,
            expectedErrorMessage: CoreStrings.FormatHttp3ErrorUnsupportedFrameOnServer(Http3Formatting.ToFormattedType(f)));

        await Http3Api.WaitForConnectionErrorAsync<ConnectionAbortedException>(
            ignoreNonGoAwayFrames: false,
            expectedLastStreamId: null,
            Http3ErrorCode.UnexpectedFrame,
            null);
        MetricsAssert.Equal(ConnectionEndReason.UnexpectedFrame, Http3Api.ConnectionTags);
    }

    [Fact]
    public async Task RequestIncomplete()
    {
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_echoApplication, null);

        await requestStream.EndStreamAsync();

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.RequestIncomplete,
            expectedErrorMessage: CoreStrings.Http3StreamErrorRequestEndedNoHeaders);
    }

    [Fact]
    public Task HEADERS_Received_HeaderBlockContainsUnknownPseudoHeaderField_ConnectionError()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(":unknown", "0"),
        };

        return HEADERS_Received_InvalidHeaderFields_StreamError(headers, expectedErrorMessage: CoreStrings.HttpErrorUnknownPseudoHeaderField);
    }

    [Fact]
    public Task HEADERS_Received_HeaderBlockContainsResponsePseudoHeaderField_ConnectionError()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Status, "200"),
        };

        return HEADERS_Received_InvalidHeaderFields_StreamError(headers, expectedErrorMessage: CoreStrings.HttpErrorResponsePseudoHeaderField);
    }

    public static TheoryData<IEnumerable<KeyValuePair<string, string>>> DuplicatePseudoHeaderFieldData
    {
        get
        {
            var data = new TheoryData<IEnumerable<KeyValuePair<string, string>>>();
            var requestHeaders = new[]
            {
                new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
                new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
                new KeyValuePair<string, string>(InternalHeaderNames.Authority, "127.0.0.1"),
                new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            };

            foreach (var headerField in requestHeaders)
            {
                var headers = requestHeaders.Concat(new[] { new KeyValuePair<string, string>(headerField.Key, headerField.Value) });
                data.Add(headers);
            }

            return data;
        }
    }

    public static TheoryData<IEnumerable<KeyValuePair<string, string>>> ConnectMissingPseudoHeaderFieldData
    {
        get
        {
            var data = new TheoryData<IEnumerable<KeyValuePair<string, string>>>();
            var methodHeader = new KeyValuePair<string, string>(InternalHeaderNames.Method, "CONNECT");
            var authorityHeader = new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80");
            var headers = new[] { methodHeader, authorityHeader };
            data.Add(headers);

            return data;
        }
    }

    public static TheoryData<IEnumerable<KeyValuePair<string, string>>> PseudoHeaderFieldAfterRegularHeadersData
    {
        get
        {
            var data = new TheoryData<IEnumerable<KeyValuePair<string, string>>>();
            var requestHeaders = new[]
            {
                new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
                new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
                new KeyValuePair<string, string>(InternalHeaderNames.Authority, "127.0.0.1"),
                new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
                new KeyValuePair<string, string>("content-length", "0")
            };

            foreach (var headerField in requestHeaders.Where(h => h.Key.StartsWith(':')))
            {
                var headers = requestHeaders.Except(new[] { headerField }).Concat(new[] { headerField });
                data.Add(headers);
            }

            return data;
        }
    }

    public static TheoryData<IEnumerable<KeyValuePair<string, string>>> MissingPseudoHeaderFieldData
    {
        get
        {
            var data = new TheoryData<IEnumerable<KeyValuePair<string, string>>>();
            var requestHeaders = new[]
            {
                new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
                new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
                new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            };

            foreach (var headerField in requestHeaders)
            {
                var headers = requestHeaders.Except(new[] { headerField });
                data.Add(headers);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(DuplicatePseudoHeaderFieldData))]
    public Task HEADERS_Received_HeaderBlockContainsDuplicatePseudoHeaderField_ConnectionError(IEnumerable<KeyValuePair<string, string>> headers)
    {
        return HEADERS_Received_InvalidHeaderFields_StreamError(headers, expectedErrorMessage: CoreStrings.HttpErrorDuplicatePseudoHeaderField);
    }

    [Theory]
    [MemberData(nameof(ConnectMissingPseudoHeaderFieldData))]
    public async Task HEADERS_Received_HeaderBlockDoesNotContainMandatoryPseudoHeaderField_MethodIsCONNECT_NoError(IEnumerable<KeyValuePair<string, string>> headers)
    {
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, headers, endStream: true);

        await requestStream.ExpectHeadersAsync();

        await requestStream.ExpectReceiveEndOfStream();
    }

    [Theory]
    [MemberData(nameof(PseudoHeaderFieldAfterRegularHeadersData))]
    public Task HEADERS_Received_HeaderBlockContainsPseudoHeaderFieldAfterRegularHeaders_ConnectionError(IEnumerable<KeyValuePair<string, string>> headers)
    {
        return HEADERS_Received_InvalidHeaderFields_StreamError(headers, expectedErrorMessage: CoreStrings.HttpErrorPseudoHeaderFieldAfterRegularHeaders);
    }

    private async Task HEADERS_Received_InvalidHeaderFields_StreamError(IEnumerable<KeyValuePair<string, string>> headers, string expectedErrorMessage, Http3ErrorCode? errorCode = null)
    {
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, headers, endStream: true);

        await requestStream.WaitForStreamErrorAsync(
            errorCode ?? Http3ErrorCode.MessageError,
            AssertExpectedErrorMessages,
            expectedErrorMessage);
    }

    [Theory]
    [MemberData(nameof(MissingPseudoHeaderFieldData))]
    public async Task HEADERS_Received_HeaderBlockDoesNotContainMandatoryPseudoHeaderField_StreamError(IEnumerable<KeyValuePair<string, string>> headers)
    {
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, headers, endStream: true);
        await requestStream.WaitForStreamErrorAsync(
             Http3ErrorCode.MessageError,
             expectedErrorMessage: CoreStrings.HttpErrorMissingMandatoryPseudoHeaderFields);
    }

    [Fact]
    public async Task HEADERS_Received_HeaderBlockOverLimit_431()
    {
        // > 32kb
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>("a", _4kHeaderValue),
            new KeyValuePair<string, string>("b", _4kHeaderValue),
            new KeyValuePair<string, string>("c", _4kHeaderValue),
            new KeyValuePair<string, string>("d", _4kHeaderValue),
            new KeyValuePair<string, string>("e", _4kHeaderValue),
            new KeyValuePair<string, string>("f", _4kHeaderValue),
            new KeyValuePair<string, string>("g", _4kHeaderValue),
            new KeyValuePair<string, string>("h", _4kHeaderValue),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_notImplementedApp, headers, endStream: true);

        var receivedHeaders = await requestStream.ExpectHeadersAsync();

        await requestStream.ExpectReceiveEndOfStream();

        Assert.Equal(3, receivedHeaders.Count);
        Assert.Contains("date", receivedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("431", receivedHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", receivedHeaders[HeaderNames.ContentLength]);
    }

    [Fact]
    public Task HEADERS_Received_HeaderBlockOverLimitx2_ConnectionError()
    {
        // > 32kb * 2 to exceed graceful handling limit
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>("a", _4kHeaderValue),
            new KeyValuePair<string, string>("b", _4kHeaderValue),
            new KeyValuePair<string, string>("c", _4kHeaderValue),
            new KeyValuePair<string, string>("d", _4kHeaderValue),
            new KeyValuePair<string, string>("e", _4kHeaderValue),
            new KeyValuePair<string, string>("f", _4kHeaderValue),
            new KeyValuePair<string, string>("g", _4kHeaderValue),
            new KeyValuePair<string, string>("h", _4kHeaderValue),
            new KeyValuePair<string, string>("i", _4kHeaderValue),
            new KeyValuePair<string, string>("j", _4kHeaderValue),
            new KeyValuePair<string, string>("k", _4kHeaderValue),
            new KeyValuePair<string, string>("l", _4kHeaderValue),
            new KeyValuePair<string, string>("m", _4kHeaderValue),
            new KeyValuePair<string, string>("n", _4kHeaderValue),
            new KeyValuePair<string, string>("o", _4kHeaderValue),
            new KeyValuePair<string, string>("p", _4kHeaderValue),
        };

        return HEADERS_Received_InvalidHeaderFields_StreamError(headers, CoreStrings.BadRequest_HeadersExceedMaxTotalSize, Http3ErrorCode.RequestRejected);
    }

    [Fact]
    public Task HEADERS_Received_HeaderValueOverLimit_ConnectionError()
    {
        var limit = _serviceContext.ServerOptions.Limits.Http3.MaxRequestHeaderFieldSize;
        // Single header value exceeds limit
        var headers = new[]
        {
            new KeyValuePair<string, string>("a", new string('a', limit + 1)),
        };

        return HEADERS_Received_InvalidHeaderFields_StreamError(headers,
            SR.Format(SR.net_http_headers_exceeded_length, limit),
            Http3ErrorCode.InternalError);
    }

    [Fact]
    public async Task HEADERS_Received_TooManyHeaders_431()
    {
        // > MaxRequestHeaderCount (100)
        var headers = new List<KeyValuePair<string, string>>();
        headers.AddRange(new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        });
        for (var i = 0; i < 100; i++)
        {
            headers.Add(new KeyValuePair<string, string>(i.ToString(CultureInfo.InvariantCulture), i.ToString(CultureInfo.InvariantCulture)));
        }

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_notImplementedApp, headers, endStream: true);

        var receivedHeaders = await requestStream.ExpectHeadersAsync();

        await requestStream.ExpectReceiveEndOfStream();

        Assert.Equal(3, receivedHeaders.Count);
        Assert.Contains("date", receivedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("431", receivedHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", receivedHeaders[HeaderNames.ContentLength]);
    }

    [Fact]
    public Task HEADERS_Received_TooManyHeadersx2_ConnectionError()
    {
        // > MaxRequestHeaderCount (100) * 2 to exceed graceful handling limit
        var headers = new List<KeyValuePair<string, string>>();
        headers.AddRange(new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
        });
        for (var i = 0; i < 200; i++)
        {
            headers.Add(new KeyValuePair<string, string>(i.ToString(CultureInfo.InvariantCulture), i.ToString(CultureInfo.InvariantCulture)));
        }

        return HEADERS_Received_InvalidHeaderFields_StreamError(headers, CoreStrings.BadRequest_TooManyHeaders);
    }

    [Theory]
    [InlineData("Custom", "val\0ue")]
    [InlineData("custom", " value")]
    [InlineData("custom", "value ")]
    [InlineData("custom", "\tvalue")]
    [InlineData("custom", "value\t")]
    [InlineData("custom", " ")]
    [InlineData("custom", "val\u0001ue")]
    [InlineData("custom", "val\u007fue")]
    public Task HEADERS_Received_InvalidCharactersInHeaderValue_ConnectionError(string headerName, string headerValue)
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(headerName, headerValue),
        };

        return HEADERS_Received_InvalidHeaderFields_StreamError(headers, CoreStrings.BadRequest_MalformedRequestInvalidHeaders);
    }

    [Theory]
    [InlineData("Cus\0tom")]
    [InlineData("cus tom")]
    [InlineData("cus\ttom")]
    [InlineData("cus\u0001tom")]
    [InlineData("cus\u007ftom")]
    [InlineData("cus:tom")]
    [InlineData("cus\"tom")]
    public Task HEADERS_Received_InvalidCharactersInHeaderName_ConnectionError(string headerName)
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(headerName, "value"),
        };

        return HEADERS_Received_InvalidHeaderFields_StreamError(headers, CoreStrings.BadRequest_InvalidCharactersInHeaderName);
    }

    [Theory]
    [InlineData("transfer-encoding", "chunked")]
    [InlineData("keep-alive", "timeout=5, max=1000")]
    [InlineData("proxy-connection", "keep-alive")]
    [InlineData("upgrade", "websocket")]
    [InlineData("connection", "keep-alive")]
    [InlineData("te", "trailers, deflate")]
    public Task HEADERS_Received_HeaderBlockContainsConnectionSpecificHeader_StreamError(string headerName, string headerValue)
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(headerName, headerValue)
        };

        return HEADERS_Received_InvalidHeaderFields_StreamError(headers, CoreStrings.HttpErrorConnectionSpecificHeaderField);
    }

    [Fact]
    public async Task HEADERS_Received_HeaderBlockContainsTEHeader_ValueIsTrailers_NoError()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>("te", "trailers")
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, headers, endStream: true);

        await requestStream.ExpectHeadersAsync();

        await requestStream.ExpectReceiveEndOfStream();
    }

    [Fact]
    public async Task MaxRequestBodySize_ContentLengthUnder_200()
    {
        _serviceContext.ServerOptions.Limits.MaxRequestBodySize = 15;
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "POST"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(HeaderNames.ContentLength, "12"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            var buffer = new byte[100];
            var read = await context.Request.Body.ReadAsync(buffer, 0, buffer.Length);
            Assert.Equal(12, read);
            read = await context.Request.Body.ReadAsync(buffer, 0, buffer.Length);
            Assert.Equal(0, read);
        }, headers, endStream: false);
        await requestStream.SendDataAsync(new byte[12], endStream: true);

        var receivedHeaders = await requestStream.ExpectHeadersAsync();

        await requestStream.ExpectReceiveEndOfStream();

        Assert.Equal(3, receivedHeaders.Count);
        Assert.Contains("date", receivedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", receivedHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", receivedHeaders[HeaderNames.ContentLength]);
    }

    [Fact]
    public async Task MaxRequestBodySize_ContentLengthOver_413()
    {
#pragma warning disable CS0618 // Type or member is obsolete
        BadHttpRequestException exception = null;
#pragma warning restore CS0618 // Type or member is obsolete
        _serviceContext.ServerOptions.Limits.MaxRequestBodySize = 10;
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "POST"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(HeaderNames.ContentLength, "12"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
#pragma warning disable CS0618 // Type or member is obsolete
            exception = await Assert.ThrowsAsync<BadHttpRequestException>(async () =>
#pragma warning restore CS0618 // Type or member is obsolete
            {
                var buffer = new byte[100];
                while (await context.Request.Body.ReadAsync(buffer, 0, buffer.Length) > 0) { }
            });
            ExceptionDispatchInfo.Capture(exception).Throw();
        }, headers, endStream: false);

        var receivedHeaders = await requestStream.ExpectHeadersAsync();

        await requestStream.ExpectReceiveEndOfStream();

        await requestStream.OnStreamCompletedTask.DefaultTimeout();

        Assert.Contains(LogMessages, m => m.Message.Contains("the application completed without reading the entire request body."));
        Assert.Equal("The application completed without reading the entire request body.", requestStream.AbortReadException.Message);

        Assert.Equal(3, receivedHeaders.Count);
        Assert.Contains("date", receivedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("413", receivedHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", receivedHeaders[HeaderNames.ContentLength]);

        Assert.NotNull(exception);
    }

    [Fact]
    public async Task MaxRequestBodySize_NoContentLength_Under_200()
    {
        _serviceContext.ServerOptions.Limits.MaxRequestBodySize = 15;
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "POST"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            var buffer = new byte[100];
            var read = await context.Request.Body.ReadAsync(buffer, 0, buffer.Length);
            Assert.Equal(12, read);
            read = await context.Request.Body.ReadAsync(buffer, 0, buffer.Length);
            Assert.Equal(0, read);
        }, headers, endStream: false);
        await requestStream.SendDataAsync(new byte[12], endStream: true);

        var receivedHeaders = await requestStream.ExpectHeadersAsync();

        await requestStream.ExpectReceiveEndOfStream();

        Assert.Equal(3, receivedHeaders.Count);
        Assert.Contains("date", receivedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", receivedHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", receivedHeaders[HeaderNames.ContentLength]);
    }

    [Fact]
    public async Task MaxRequestBodySize_NoContentLength_Over_413()
    {
#pragma warning disable CS0618 // Type or member is obsolete
        BadHttpRequestException exception = null;
#pragma warning restore CS0618 // Type or member is obsolete
        _serviceContext.ServerOptions.Limits.MaxRequestBodySize = 10;
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "POST"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
#pragma warning disable CS0618 // Type or member is obsolete
            exception = await Assert.ThrowsAsync<BadHttpRequestException>(async () =>
#pragma warning restore CS0618 // Type or member is obsolete
            {
                var buffer = new byte[100];
                while (await context.Request.Body.ReadAsync(buffer, 0, buffer.Length) > 0) { }
            });
            ExceptionDispatchInfo.Capture(exception).Throw();
        }, headers, endStream: false);
        await requestStream.SendDataAsync(new byte[6], endStream: false);
        await requestStream.SendDataAsync(new byte[6], endStream: false);

        var receivedHeaders = await requestStream.ExpectHeadersAsync();

        await requestStream.ExpectReceiveEndOfStream();

        await requestStream.OnStreamCompletedTask.DefaultTimeout();
        Assert.Contains(LogMessages, m => m.Message.Contains("the application completed without reading the entire request body."));

        Assert.Equal(3, receivedHeaders.Count);
        Assert.Contains("date", receivedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("413", receivedHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", receivedHeaders[HeaderNames.ContentLength]);

        Assert.NotNull(exception);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MaxRequestBodySize_AppCanLowerLimit(bool includeContentLength)
    {
#pragma warning disable CS0618 // Type or member is obsolete
        BadHttpRequestException exception = null;
#pragma warning restore CS0618 // Type or member is obsolete
        _serviceContext.ServerOptions.Limits.MaxRequestBodySize = 20;
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "POST"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        if (includeContentLength)
        {
            headers.Concat(new[]
                {
                        new KeyValuePair<string, string>(HeaderNames.ContentLength, "18"),
                    });
        }
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            Assert.False(context.Features.Get<IHttpMaxRequestBodySizeFeature>().IsReadOnly);
            context.Features.Get<IHttpMaxRequestBodySizeFeature>().MaxRequestBodySize = 17;
#pragma warning disable CS0618 // Type or member is obsolete
            exception = await Assert.ThrowsAsync<BadHttpRequestException>(async () =>
#pragma warning restore CS0618 // Type or member is obsolete
            {
                var buffer = new byte[100];
                while (await context.Request.Body.ReadAsync(buffer, 0, buffer.Length) > 0) { }
            });
            Assert.True(context.Features.Get<IHttpMaxRequestBodySizeFeature>().IsReadOnly);
            ExceptionDispatchInfo.Capture(exception).Throw();
        }, headers, endStream: false);
        await requestStream.SendDataAsync(new byte[6], endStream: false);
        await requestStream.SendDataAsync(new byte[6], endStream: false);
        await requestStream.SendDataAsync(new byte[6], endStream: false);

        var receivedHeaders = await requestStream.ExpectHeadersAsync();

        await requestStream.ExpectReceiveEndOfStream();

        await requestStream.OnStreamCompletedTask.DefaultTimeout();
        Assert.Contains(LogMessages, m => m.Message.Contains("the application completed without reading the entire request body."));

        Assert.Equal(3, receivedHeaders.Count);
        Assert.Contains("date", receivedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("413", receivedHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", receivedHeaders[HeaderNames.ContentLength]);

        Assert.NotNull(exception);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MaxRequestBodySize_AppCanRaiseLimit(bool includeContentLength)
    {
        _serviceContext.ServerOptions.Limits.MaxRequestBodySize = 10;
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "POST"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        if (includeContentLength)
        {
            headers.Concat(new[]
                {
                    new KeyValuePair<string, string>(HeaderNames.ContentLength, "12"),
                });
        }
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            Assert.False(context.Features.Get<IHttpMaxRequestBodySizeFeature>().IsReadOnly);
            context.Features.Get<IHttpMaxRequestBodySizeFeature>().MaxRequestBodySize = 12;
            var buffer = new byte[100];
            var read = await context.Request.Body.ReadAsync(buffer, 0, buffer.Length);
            Assert.Equal(12, read);
            Assert.True(context.Features.Get<IHttpMaxRequestBodySizeFeature>().IsReadOnly);
            read = await context.Request.Body.ReadAsync(buffer, 0, buffer.Length);
            Assert.Equal(0, read);
        }, headers, endStream: false);
        await requestStream.SendDataAsync(new byte[12], endStream: true);

        var receivedHeaders = await requestStream.ExpectHeadersAsync();

        await requestStream.ExpectReceiveEndOfStream();

        Assert.Equal(3, receivedHeaders.Count);
        Assert.Contains("date", receivedHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", receivedHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", receivedHeaders[HeaderNames.ContentLength]);
    }

    [Fact]
    public Task HEADERS_Received_RequestLineLength_Error()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, new string('A', 8192 / 2)),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/" + new string('A', 8192 / 2)),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http")
        };

        return HEADERS_Received_InvalidHeaderFields_StreamError(headers, CoreStrings.BadRequest_RequestLineTooLong, Http3ErrorCode.RequestRejected);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(int.MaxValue)]
    public async Task UnsupportedControlStreamType(int typeId)
    {
        await Http3Api.InitializeConnectionAsync(_noopApplication);

        var outboundControlStream = await Http3Api.CreateControlStream().DefaultTimeout();
        await outboundControlStream.SendSettingsAsync(new List<Http3PeerSetting>());

        var inboundControlStream = await Http3Api.GetInboundControlStream();
        await inboundControlStream.ExpectSettingsAsync();

        // Create unsupported control stream
        var invalidStream = await Http3Api.CreateControlStream(typeId).DefaultTimeout();
        await invalidStream.WaitForStreamErrorAsync(
            Http3ErrorCode.StreamCreationError,
            AssertExpectedErrorMessages,
            CoreStrings.FormatHttp3ControlStreamErrorUnsupportedType(typeId)).DefaultTimeout();

        // Connection is still alive and available for requests
        var requestStream = await Http3Api.CreateRequestStream(new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        }, endStream: true).DefaultTimeout();

        await requestStream.ExpectHeadersAsync().DefaultTimeout();
        await requestStream.ExpectReceiveEndOfStream().DefaultTimeout();
    }

    [Fact]
    public async Task HEADERS_ExceedsClientMaxFieldSectionSize_ErrorOnServer()
    {
        await Http3Api.InitializeConnectionAsync(context =>
        {
            context.Response.Headers["BigHeader"] = new string('!', 100);
            return Task.CompletedTask;
        });

        var outboundcontrolStream = await Http3Api.CreateControlStream();
        await outboundcontrolStream.SendSettingsAsync(new List<Http3PeerSetting>
            {
                new Http3PeerSetting(Core.Internal.Http3.Http3SettingType.MaxFieldSectionSize, 100)
            });

        var maxFieldSetting = await Http3Api.ServerReceivedSettingsReader.ReadAsync().DefaultTimeout();

        Assert.Equal(Core.Internal.Http3.Http3SettingType.MaxFieldSectionSize, maxFieldSetting.Key);
        Assert.Equal(100, maxFieldSetting.Value);

        var requestStream = await Http3Api.CreateRequestStream(new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        }, endStream: true).DefaultTimeout();

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.InternalError,
            AssertExpectedErrorMessages,
            "The encoded HTTP headers length exceeds the limit specified by the peer of 100 bytes.");
    }

    [Fact]
    public async Task PostRequest_ServerReadsPartialAndFinishes_SendsBodyWithEndStream()
    {
        var startingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var appTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clientTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            var buffer = new byte[1024];
            try
            {
                // Read 100 bytes
                var readCount = 0;
                while (readCount < 100)
                {
                    readCount += await context.Request.Body.ReadAsync(buffer.AsMemory(readCount, 100 - readCount));
                }

                await context.Response.Body.WriteAsync(buffer.AsMemory(0, 100));
                await clientTcs.Task.DefaultTimeout();
                appTcs.SetResult();
            }
            catch (Exception ex)
            {
                appTcs.SetException(ex);
            }
        }, new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "POST"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        });

        var sourceData = new byte[1024];
        for (var i = 0; i < sourceData.Length; i++)
        {
            sourceData[i] = (byte)(i % byte.MaxValue);
        }

        await requestStream.SendDataAsync(sourceData);
        var decodedHeaders = await requestStream.ExpectHeadersAsync();
        Assert.Equal(2, decodedHeaders.Count);
        Assert.Equal("200", decodedHeaders[InternalHeaderNames.Status]);

        var data = await requestStream.ExpectDataAsync();

        Assert.Equal(sourceData.AsMemory(0, 100).ToArray(), data.ToArray());

        clientTcs.SetResult();
        await appTcs.Task;

        await requestStream.ExpectReceiveEndOfStream();

        await requestStream.OnStreamCompletedTask.DefaultTimeout();

        Assert.Contains(LogMessages, m => m.Message.Contains("the application completed without reading the entire request body."));
        Assert.Equal("The application completed without reading the entire request body.", requestStream.AbortReadException.Message);
    }

    [Fact]
    public async Task HEADERS_WriteLargeResponseHeaderSection_Success()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var headerText = string.Create(6 * 1024, new object(), (chars, state) =>
        {
            for (var i = 0; i < chars.Length; i++)
            {
                chars[i] = (char)('0' + i % 10);
            }
        });

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(c =>
        {
            for (var i = 0; i < 10; i++)
            {
                c.Response.Headers["Header" + i] = i + "-" + headerText;
            }

            return Task.CompletedTask;
        }, headers);

        var responseHeaders = await requestStream.ExpectHeadersAsync();
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);

        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(i + "-" + headerText, responseHeaders["Header" + i]);
        }

        await requestStream.ExpectReceiveEndOfStream();
    }

    [Fact]
    public async Task HEADERS_WriteLargeResponseHeaderSectionTrailers_Success()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var headerText = string.Create(6 * 1024, new object(), (chars, state) =>
        {
            for (var i = 0; i < chars.Length; i++)
            {
                chars[i] = (char)('0' + i % 10);
            }
        });

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(c =>
        {
            for (var i = 0; i < 10; i++)
            {
                c.Response.AppendTrailer("Header" + i, i + "-" + headerText);
            }

            return Task.CompletedTask;
        }, headers);

        var responseHeaders = await requestStream.ExpectHeadersAsync();
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);

        var responseTrailers = await requestStream.ExpectHeadersAsync();
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(i + "-" + headerText, responseTrailers["Header" + i]);
        }

        await requestStream.ExpectReceiveEndOfStream();
    }

    [Fact]
    public async Task HEADERS_NoResponseBody_RequestEndsOnHeaders()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(c =>
        {
            return Task.CompletedTask;
        }, headers);

        var responseHeaders = await requestStream.ExpectHeadersAsync(expectEnd: true);
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(4096)]
    [InlineData(8000)] // Greater than the default max pool size (4096)
    public async Task GetMemory_AfterAbort_GetsFakeMemory(int sizeHint)
    {
        var tcs = new TaskCompletionSource();
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async context =>
        {
            context.Abort();

            var memory = context.Response.BodyWriter.GetMemory(sizeHint);

            Assert.True(memory.Length >= sizeHint);
            await context.Response.CompleteAsync();
            context.Response.BodyWriter.Advance(memory.Length);
        }, headers);
    }

    [Fact]
    public async Task ControlStream_CloseBeforeSendingSettings()
    {
        await Http3Api.InitializeConnectionAsync(_noopApplication);

        var outboundcontrolStream = await Http3Api.CreateControlStream();

        await outboundcontrolStream.EndStreamAsync();

        await outboundcontrolStream.ReceiveEndAsync();
    }

    [Fact]
    public async Task ControlStream_PartialFrameThenClose()
    {
        await Http3Api.InitializeConnectionAsync(_noopApplication);

        var outboundcontrolStream = await Http3Api.CreateControlStream();

        var settings = new List<Http3PeerSetting>
        {
            new Http3PeerSetting(Internal.Http3.Http3SettingType.MaxFieldSectionSize, 100),
            new Http3PeerSetting(Internal.Http3.Http3SettingType.EnableWebTransport, 1),
            new Http3PeerSetting(Internal.Http3.Http3SettingType.H3Datagram, 1)
        };
        var len = Http3FrameWriter.CalculateSettingsSize(settings);

        Http3FrameWriter.WriteHeader(Http3FrameType.Settings, len, outboundcontrolStream.Pair.Application.Output);

        var parameterLength = VariableLengthIntegerHelper.WriteInteger(outboundcontrolStream.Pair.Application.Output.GetSpan(), (long)Internal.Http3.Http3SettingType.MaxFieldSectionSize);
        outboundcontrolStream.Pair.Application.Output.Advance(parameterLength);
        await outboundcontrolStream.Pair.Application.Output.FlushAsync();

        await outboundcontrolStream.EndStreamAsync();

        await outboundcontrolStream.ReceiveEndAsync();
    }

    [Fact]
    public async Task SendDataObservesBackpressureFromApp()
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "Custom"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        // Http3Stream hardcodes a 64k size for the RequestBodyPipe there is also the transport Pipe which we can influence with MaxRequestBufferSize
        // So we need to send enough to fill up the 64k Pipe as well as the 100 byte Pipe.
        var sendSize = 1024 * 65;
        _serviceContext.ServerOptions.Limits.MaxRequestBufferSize = 100;
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var startedReadingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(async c =>
        {
            // Read a single byte to make sure data has gotten here before we start verifying backpressure in the test code
            var res = await c.Request.BodyReader.ReadAsync();
            Assert.Equal(sendSize, res.Buffer.Length);
            c.Request.BodyReader.AdvanceTo(res.Buffer.Slice(1).Start);
            startedReadingTcs.SetResult();

            await tcs.Task;
            res = await c.Request.BodyReader.ReadAsync();
            Assert.Equal(sendSize - 1, res.Buffer.Length);
            c.Request.BodyReader.AdvanceTo(res.Buffer.End);
        }, headers);

        var sendTask = requestStream.SendDataAsync(Encoding.ASCII.GetBytes(new string('a', sendSize)));

        // Wait for "app" code to start reading to ensure it has gotten bytes before we start verifying backpressure
        await startedReadingTcs.Task;
        Assert.False(sendTask.IsCompleted);
        tcs.SetResult();

        await sendTask;

        var responseHeaders = await requestStream.ExpectHeadersAsync();
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);

        await requestStream.ExpectReceiveEndOfStream();
    }

    [Fact]
    public async Task Request_FrameParsingSingleByteAtATimeWorks()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var total = 0;
        var trailerValue = string.Empty;
        await Http3Api.InitializeConnectionAsync(async context =>
        {
            var buffer = new byte[100];
            var read = await context.Request.Body.ReadAsync(buffer, 0, buffer.Length);
            var captureTcs = tcs;
            tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            captureTcs.SetResult();
            Assert.Equal(1, read);
            total = read;
            while (read > 0)
            {
                read = await context.Request.Body.ReadAsync(buffer, total, buffer.Length - total);
                captureTcs = tcs;
                tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                captureTcs.SetResult();
                total += read;
                if (read == 0)
                {
                    break;
                }
                Assert.Equal(1, read);
            }

            trailerValue = context.Request.GetTrailer("TestName");
        });

        // Use Inline scheduling and buffer size of 1 to guarantee each write will wait for the parsing loop to complete before writing more data
        _serviceContext.ServerOptions.Limits.MaxRequestBufferSize = 1;
        var stream = await Http3Api.CreateRequestStream(headers: [], clientWriterScheduler: PipeScheduler.Inline);

        // Use local pipe to write frames so we can get the entire buffer in order to write it one byte at a time
        var bufferPipe = new Pipe();
        Http3FrameWriter.WriteHeader(Http3FrameType.Headers, frameLength: 63, bufferPipe.Writer);

        var headersTotalSize = 0;
        var headers = new Http3HeadersEnumerator();
        headers.Initialize(new Dictionary<string, StringValues>() {
            { InternalHeaderNames.Method, "POST" },
            { InternalHeaderNames.Path, "/" },
            { InternalHeaderNames.Scheme, "http" },
            { InternalHeaderNames.Authority, "localhost:80" }, });

        var mem = bufferPipe.Writer.GetMemory();
        var done = QPackHeaderWriter.BeginEncodeHeaders(headers, mem.Span, ref headersTotalSize, out var length);
        Assert.True(done);
        bufferPipe.Writer.Advance(length);
        await bufferPipe.Writer.FlushAsync();

        // Write header frame one byte at a time
        await WriteOneByteAtATime(bufferPipe.Reader, stream.Pair.Application.Output);

        Http3FrameWriter.WriteHeader(Http3FrameType.Data, frameLength: 12, bufferPipe.Writer);
        await bufferPipe.Writer.FlushAsync();

        // Write data header one byte at a time
        await WriteOneByteAtATime(bufferPipe.Reader, stream.Pair.Application.Output);

        bufferPipe.Writer.Write(new byte[12]);
        await bufferPipe.Writer.FlushAsync();

        // Write data in data frame one byte at a time
        // Don't use WriteOneByteAtATime() as we want to wait on the TCS after every flush to make sure app code consumed the data
        // before we send another byte
        var res = await bufferPipe.Reader.ReadAsync();
        for (var i = 0; i < res.Buffer.Length; i++)
        {
            mem = stream.Pair.Application.Output.GetMemory();
            mem.Span[0] = res.Buffer.Slice(i).FirstSpan[0];
            stream.Pair.Application.Output.Advance(1);
            // Use TCS to make sure app can read data before we send more
            var capturedTcs = tcs;
            await stream.Pair.Application.Output.FlushAsync();
            await capturedTcs.Task;
        }
        bufferPipe.Reader.AdvanceTo(res.Buffer.End);

        var trailers = new Http3HeadersEnumerator();
        trailers.Initialize(new Dictionary<string, StringValues>()
        {
            { "TestName", "TestValue" }
        });

        Http3FrameWriter.WriteHeader(Http3FrameType.Headers, frameLength: 22, bufferPipe.Writer);
        mem = bufferPipe.Writer.GetMemory();
        done = QPackHeaderWriter.BeginEncodeHeaders(trailers, mem.Span, ref headersTotalSize, out length);
        Assert.True(done);
        bufferPipe.Writer.Advance(length);
        await bufferPipe.Writer.FlushAsync();

        // Write trailer frame one byte at a time
        await WriteOneByteAtATime(bufferPipe.Reader, stream.Pair.Application.Output);

        await stream.EndStreamAsync();

        var responseHeaders = await stream.ExpectHeadersAsync();
        Assert.Equal(3, responseHeaders.Count);
        Assert.Contains("date", responseHeaders.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);
        Assert.Equal("0", responseHeaders["content-length"]);

        await stream.ExpectReceiveEndOfStream();

        Assert.Equal(12, total);
        Assert.Equal("TestValue", trailerValue);
    }

    [Fact]
    public async Task Control_FrameParsingSingleByteAtATimeWorks()
    {
        await Http3Api.InitializeConnectionAsync(_noopApplication);

        // Use Inline scheduling and buffer size of 1 to guarantee each write will wait for the parsing loop to complete before writing more data
        _serviceContext.ServerOptions.Limits.MaxRequestBufferSize = 1;
        var outboundcontrolStream = await Http3Api.CreateControlStream(clientWriterScheduler: PipeScheduler.Inline);

        // Use local pipe to write frames so we can get the entire buffer in order to write it one byte at a time
        var bufferPipe = new Pipe();

        var settings = new List<Http3PeerSetting>
        {
            new Http3PeerSetting(Internal.Http3.Http3SettingType.MaxFieldSectionSize, 100),
            new Http3PeerSetting(Internal.Http3.Http3SettingType.EnableWebTransport, 1),
            new Http3PeerSetting(Internal.Http3.Http3SettingType.H3Datagram, 1)
        };
        var len = Http3FrameWriter.CalculateSettingsSize(settings);

        Http3FrameWriter.WriteHeader(Http3FrameType.Settings, len, bufferPipe.Writer);
        var mem = bufferPipe.Writer.GetMemory();
        Http3FrameWriter.WriteSettings(settings, mem.Span);

        bufferPipe.Writer.Advance(len);
        await bufferPipe.Writer.FlushAsync();

        // Write Settings frame one byte at a time
        await WriteOneByteAtATime(bufferPipe.Reader, outboundcontrolStream.Pair.Application.Output);

        var fieldSetting = await Http3Api.ServerReceivedSettingsReader.ReadAsync().DefaultTimeout();

        Assert.Equal(Internal.Http3.Http3SettingType.MaxFieldSectionSize, fieldSetting.Key);
        Assert.Equal(100, fieldSetting.Value);

        fieldSetting = await Http3Api.ServerReceivedSettingsReader.ReadAsync().DefaultTimeout();
        Assert.Equal(Internal.Http3.Http3SettingType.EnableWebTransport, fieldSetting.Key);
        Assert.Equal(1, fieldSetting.Value);

        fieldSetting = await Http3Api.ServerReceivedSettingsReader.ReadAsync().DefaultTimeout();
        Assert.Equal(Internal.Http3.Http3SettingType.H3Datagram, fieldSetting.Key);
        Assert.Equal(1, fieldSetting.Value);

        // Frames must be well-formed otherwise we close the connection with a frame error
        Http3FrameWriter.WriteHeader(Http3FrameType.CancelPush, frameLength: 2, bufferPipe.Writer);
        var idLength = VariableLengthIntegerHelper.WriteInteger(bufferPipe.Writer.GetSpan(), longToEncode: 1026);
        bufferPipe.Writer.Advance(idLength);
        await bufferPipe.Writer.FlushAsync();

        // Write CancelPush frame one byte at a time
        await WriteOneByteAtATime(bufferPipe.Reader, outboundcontrolStream.Pair.Application.Output);

        // Frames must be well-formed otherwise we close the connection with a frame error
        Http3FrameWriter.WriteHeader(Http3FrameType.GoAway, frameLength: 4, bufferPipe.Writer);
        idLength = VariableLengthIntegerHelper.WriteInteger(bufferPipe.Writer.GetSpan(), longToEncode: 100026);
        bufferPipe.Writer.Advance(idLength);
        await bufferPipe.Writer.FlushAsync();

        try
        {
            // Write GoAway frame one byte at a time
            await WriteOneByteAtATime(bufferPipe.Reader, outboundcontrolStream.Pair.Application.Output);
        }
        // As soon as the GOAWAY frame identifier is processed we initiate the connection close process.
        // That means it's possible to still be writing to the stream when we close the
        // connection which would result in an exception. We'll just ignore the exception in this case.
        catch (Exception) { }

        await outboundcontrolStream.EndStreamAsync();

        // Check that connection is closed.
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Http3Api.MultiplexedConnectionContext.ConnectionClosed.Register(() => tcs.TrySetResult());
        await tcs.Task;

        await outboundcontrolStream.ReceiveEndAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CanHaveBody_ReturnsFalseWithoutRequestBody(bool endstream)
    {
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(context =>
        {
            Assert.NotEqual(endstream, context.Features.Get<IHttpRequestBodyDetectionFeature>().CanHaveBody);
            context.Response.StatusCode = 200;
            return Task.CompletedTask;
        }, headers, endStream: endstream);

        var responseHeaders = await requestStream.ExpectHeadersAsync();
        Assert.Equal("200", responseHeaders[InternalHeaderNames.Status]);

        await requestStream.ExpectReceiveEndOfStream();
    }

    private async Task WriteOneByteAtATime(PipeReader reader, PipeWriter writer)
    {
        var res = await reader.ReadAsync();
        try
        {
            for (var i = 0; i < res.Buffer.Length; i++)
            {
                var mem = writer.GetMemory();
                mem.Span[0] = res.Buffer.Slice(i).FirstSpan[0];
                writer.Advance(1);
                await writer.FlushAsync();
            }
        }
        finally
        {
            reader.AdvanceTo(res.Buffer.End);
        }
    }
}
