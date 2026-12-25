// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net.Http;

namespace Microsoft.AspNetCore.OpenApi.SourceGenerators.Tests;

[UsesVerify]
public class XmlCommentLineEndingTests
{
    [Fact]
    public async Task MultiLineXmlCommentsUseLfLineEndings()
    {
        var source = """
using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

var builder = WebApplication.CreateBuilder();

builder.Services.AddOpenApi();

var app = builder.Build();

app.MapGet("/multi-line", RouteHandlerExtensionMethods.MultiLine);

app.Run();

public static class RouteHandlerExtensionMethods
{
    /// <summary>
    /// First summary line.
    /// Second summary line.
    /// </summary>
    /// <remarks>
    /// First remarks line.
    ///
    /// Second remarks line.
    /// </remarks>
    public static string MultiLine()
    {
        return "Hello, World!";
    }
}
""";

        var generator = new XmlCommentGenerator();
        await SnapshotTestHelper.Verify(source, generator, out var compilation);
        await SnapshotTestHelper.VerifyOpenApi(compilation, document =>
        {
            var operation = document.Paths["/multi-line"].Operations[HttpMethod.Get];

            Assert.Equal("First summary line.\nSecond summary line.", operation.Summary);
            Assert.Equal("First remarks line.\n\nSecond remarks line.", operation.Description);
        });
    }
}
