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
        builder.Services.AddSingleton<Greeting>();

        var app = builder.Build();

        app.MapGet("/", async (HttpContext context, Greeting greeting, ILogger<Program> logger) =>
        {
            logger.LogInformation("Greeting {Name}.", greeting.Name);
            context.Response.ContentType = "text/html";
            await context.Response.WriteAsync($"<!DOCTYPE html><html><body><p id=\"greeting\">Hello, {greeting.Name}!</p></body></html>");
        });

        app.Run();
    }
}

/// <summary>
/// The service that the page greets with, which tests can replace.
/// </summary>
public class Greeting
{
    public virtual string Name => "app";
}
