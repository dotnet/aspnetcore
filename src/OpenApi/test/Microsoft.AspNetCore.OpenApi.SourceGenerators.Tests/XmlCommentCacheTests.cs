// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net.Http;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.AspNetCore.OpenApi.SourceGenerators.Tests;

public class XmlCommentCacheTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(256, 256)]
    [InlineData(513, 256, 256, 1)]
    public void GeneratesBoundedCacheInitializationMethods(int commentCount, params int[] expectedBatchSizes)
    {
        var methodNames = Enumerable.Range(0, commentCount).Select(i => $"Method{i}").ToArray();
        var methods = string.Join("\n", methodNames.Select(name => $"""
            /// <summary>Test method.</summary>
            /// <param name="value">Test value.</param>
            void {name}(int value);
            """));
        var source = $$"""
            public interface IExample
            {
                {{methods}}
            }
            """;
        var compilation = CSharpCompilation.Create("Test", [CSharpSyntaxTree.ParseText(source)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]);
        var generator = new XmlCommentGenerator();
        var result = CSharpGeneratorDriver.Create(generator).RunGenerators(compilation).GetRunResult();

        Assert.Empty(result.Diagnostics);
        var generatedTree = Assert.Single(result.GeneratedTrees);
        Assert.Empty(generatedTree.GetDiagnostics());
        var cache = generatedTree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == "XmlCommentCache");
        var cacheMethods = cache.Members.OfType<MethodDeclarationSyntax>().ToArray();
        var batchMethods = cacheMethods.Skip(1).ToArray();
        Assert.Equal(expectedBatchSizes, batchMethods.Select(method => method.Body.Statements.Count));

        Assert.Equal("GenerateCacheEntries", cacheMethods[0].Identifier.ValueText);
        var batchCalls = cacheMethods[0].Body.Statements.OfType<ExpressionStatementSyntax>();
        Assert.Equal(batchMethods.Select(method => $"{method.Identifier.ValueText}(cache);"), batchCalls.Select(call => call.ToString()));

        var memberIds = batchMethods.SelectMany(method => method.Body.Statements)
            .Select(statement => (InvocationExpressionSyntax)((ExpressionStatementSyntax)statement).Expression)
            .Select(call => ((LiteralExpressionSyntax)call.ArgumentList.Arguments[0].Expression).Token.ValueText);
        Assert.Equal(methodNames.Select(name => $"M:IExample.{name}(System.Int32)"), memberIds);
    }

    [Fact]
    public async Task AppliesXmlCommentsFromBothCacheBatches()
    {
        // The generator emits the 256 comments from the referenced assembly before the application's comment.
        var libraryMethods = string.Join("\n", Enumerable.Range(0, 256).Select(i => $"""
            /// <summary>Referenced handler {i}.</summary>
            /// <param name="value">Referenced value {i}.</param>
            public static int Get{i}(int value) => value;
            """));
        var librarySource = $$"""
            public static class ReferencedHandlers
            {
                {{libraryMethods}}
            }
            """;
        var source = """
            using Microsoft.AspNetCore.Builder;
            using Microsoft.Extensions.DependencyInjection;

            var builder = WebApplication.CreateBuilder();
            builder.Services.AddOpenApi();
            var app = builder.Build();
            app.MapGet("/referenced", ReferencedHandlers.Get255);
            app.MapGet("/application", ApplicationHandlers.Get);
            app.Run();

            public static class ApplicationHandlers
            {
                /// <summary>Application handler.</summary>
                /// <param name="value">Application value.</param>
                public static int Get(int value) => value;
            }
            """;
        var references = new Dictionary<string, List<string>>
        {
            ["OpenApiCacheBatchHandlers"] = [librarySource]
        };

        var driver = SnapshotTestHelper.RunGenerator(source, new XmlCommentGenerator(), references, out var compilation, out var generatedAssemblies);
        Assert.Empty(driver.GetRunResult().Diagnostics);

        OpenApiDocument document = null;
        await SnapshotTestHelper.VerifyOpenApi(compilation, generatedAssemblies, result => document = result);
        Assert.NotNull(document);

        var referenced = document.Paths["/referenced"].Operations[HttpMethod.Get];
        Assert.Equal("Referenced handler 255.", referenced.Summary);
        Assert.Equal("Referenced value 255.", Assert.Single(referenced.Parameters).Description);

        var application = document.Paths["/application"].Operations[HttpMethod.Get];
        Assert.Equal("Application handler.", application.Summary);
        Assert.Equal("Application value.", Assert.Single(application.Parameters).Description);
    }
}
