// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
using System.Text;
using Microsoft.AspNetCore.Http.RequestDelegateGenerator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Microsoft.AspNetCore.Http.Generators.Tests;

public partial class CompileTimeCreationTests
{
    [Fact]
    public async Task EmitsDiagnosticForReturnTypesWithTypeParameters()
    {
        var source = """
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

public static class RouteBuilderExtensions
{
    public static IEndpointRouteBuilder MapTestEndpoints<T>(this IEndpointRouteBuilder app) where T : class
    {
        app.MapGet("/wrapper", () => new Wrapper<T>());
        app.MapGet("/list", () => new List<T>());
        app.MapGet("/array", () => new T[0]);
        return app;
    }
}

file class Wrapper<T> : IResult
{
    public Task ExecuteAsync(HttpContext context) => Task.CompletedTask;
}
""";
        var result = await RunGeneratorForSourceAsync(source);

        // Every endpoint is skipped, so nothing is generated for any of them
        Assert.Empty(result.GeneratedSources);
        AssertTypeParameterDiagnostics(result, 3);
    }

    [Fact]
    public async Task EmitsDiagnosticForTypeParametersNestedInArraysAndContainingTypes()
    {
        // The type parameter can sit below the first level of type arguments, in an array element
        // type, or on the containing type of a nested type. All of these shapes fail to compile
        // when the generator emits them, so each one has to be reported as RDG011.
        var source = """
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

public static class RouteBuilderExtensions
{
    public static IEndpointRouteBuilder MapTestEndpoints<T>(this IEndpointRouteBuilder app) where T : class
    {
        app.MapGet("/box-box-return", () => new Box<Box<T>>());
        app.MapGet("/outer-inner-return", () => new Outer<T>.Inner());
        app.MapPost("/from-services-array", ([FromServices] T[] services) => "ok");
        app.MapPost("/from-services-box-box", ([FromServices] Box<Box<T>> box) => "ok");
        app.MapPost("/from-services-box-array", ([FromServices] Box<T[]> box) => "ok");
        app.MapPost("/from-services-outer-inner", ([FromServices] Outer<T>.Inner inner) => "ok");
        return app;
    }
}

public class Box<T>
{
}

public class Outer<T>
{
    public class Inner
    {
    }
}
""";
        var result = await RunGeneratorForSourceAsync(source);

        Assert.Empty(result.GeneratedSources);
        AssertTypeParameterDiagnostics(result, 6);
    }

    private async Task<GeneratorRunResult> RunGeneratorForSourceAsync(string source)
    {
        var project = CreateProject();
        project = project.AddDocument("TestMapActions.cs", SourceText.From(source, Encoding.UTF8)).Project;
        var compilation = await project.GetCompilationAsync();

        var generator = new RequestDelegateGenerator.RequestDelegateGenerator().AsSourceGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(generators: new[]
            {
                generator
            },
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true),
            parseOptions: ParseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _,
            out _);
        var generatorRunResult = driver.GetRunResult();

        return Assert.IsType<GeneratorRunResult>(Assert.Single(generatorRunResult.Results));
    }

    private static void AssertTypeParameterDiagnostics(GeneratorRunResult result, int expectedCount)
    {
        Assert.Equal(expectedCount, result.Diagnostics.Length);
        Assert.All(result.Diagnostics, diagnostic =>
        {
            Assert.Equal(DiagnosticDescriptors.TypeParametersNotSupported.Id, diagnostic.Id);
            Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        });
    }
}
