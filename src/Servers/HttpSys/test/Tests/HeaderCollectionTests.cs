// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.HttpSys.Internal;
using Microsoft.Extensions.Primitives;

namespace Microsoft.AspNetCore.Server.HttpSys.Tests;

public class HeaderCollectionTests
{
    [Theory]
    [InlineData("Server:")]
    [InlineData("X-Custom: Set-Cookie")]
    [InlineData("Set-Cookie: session=abc; path=/;")]
    [InlineData("Server ")]
    [InlineData(" Server")]
    [InlineData("Ser ver")]
    [InlineData("Ser\tver")]
    [InlineData("Server\"")]
    [InlineData("Server(")]
    [InlineData("Server)")]
    [InlineData("Server,")]
    [InlineData("Server/")]
    [InlineData("Server;")]
    [InlineData("Server<")]
    [InlineData("Server=")]
    [InlineData("Server>")]
    [InlineData("Server?")]
    [InlineData("Server@")]
    [InlineData("Server[")]
    [InlineData("Server\\")]
    [InlineData("Server]")]
    [InlineData("Server{")]
    [InlineData("Server}")]
    [InlineData("Ser\u0080ver")]
    [InlineData("Ser™ver")]
    [InlineData("šerver")]
    [InlineData("Server\r\n")]
    [InlineData("Ser\0ver")]
    [InlineData("Server\u007F")]
    [InlineData("")]
    [InlineData(null)]
    public void AddingInvalidHeaderNameThrows(string key)
    {
        var headers = new HeaderCollection();

        Assert.Throws<InvalidOperationException>(() => headers[key] = "Data");
        Assert.Throws<InvalidOperationException>(() => headers[key] = new StringValues(["valid", "Data"]));
        Assert.Throws<InvalidOperationException>(() => ((IDictionary<string, StringValues>)headers)[key] = "Data");
        Assert.Throws<InvalidOperationException>(() => headers.Add(new KeyValuePair<string, StringValues>(key, "Data")));
        Assert.Throws<InvalidOperationException>(() => headers.Add(key, "Data"));
        Assert.Throws<InvalidOperationException>(() => headers.Append(key, "Data"));
    }

    [Fact]
    public void ValidTokenHeaderNameAndFieldValuesAreAccepted()
    {
        var headers = new HeaderCollection();
        const string validTokenName = "!#$%&'*+-.^_`|~0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

        headers[validTokenName] = "value: with colon, spaces,\ttab, and extended™";

        Assert.Equal("value: with colon, spaces,\ttab, and extended™", headers[validTokenName]);
    }
}
