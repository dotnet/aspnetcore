// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace BlazorE2E.ClassicHost;

/// <summary>
/// Hosts Blazor the ways that apps did before .NET 8, at fixed paths: Razor pages that render components with the
/// component tag helper, interactive with Blazor Server (<c>blazor.server.js</c>) or WebAssembly, and Blazor WebAssembly
/// apps that the server hosts with <c>UseBlazorFrameworkFiles</c> and <c>MapFallbackToFile</c>. Like the apps of that
/// time, it configures its pipeline in a <see cref="Startup"/> class.
/// </summary>
public class Program
{
    public static void Main(string[] args)
    {
        Host.CreateDefaultBuilder(args)
            .ConfigureWebHostDefaults(webBuilder => webBuilder.UseStartup<Startup>())
            .Build()
            .Run();
    }
}
