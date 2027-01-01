// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace SlimBuilderTestApp;

/// <summary>
/// An app that uses <c>WebApplication.CreateSlimBuilder</c>, like the Blazor gateway and Native AOT apps. The slim builder
/// doesn't run hosting startups.
/// </summary>
public class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateSlimBuilder(args);
        builder.Services.AddSingleton(new Greeting("app"));

        var app = builder.Build();

        // The page shows every registered greeting, in the order of registration, so tests can see the greetings that
        // their service overrides add.
        app.MapGet("/", async (HttpContext context) =>
        {
            var names = context.RequestServices.GetServices<Greeting>().Select(greeting => greeting.Name);
            context.Response.ContentType = "text/html";
            await context.Response.WriteAsync($"<!DOCTYPE html><html><body><p id=\"greeting\">Hello, {string.Join(", ", names)}!</p></body></html>");
        });

        app.Run();
    }
}

/// <summary>
/// A greeting that the page shows. Tests add greetings with service overrides.
/// </summary>
public sealed record Greeting(string Name);
