// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using Microsoft.AspNetCore.SignalR;

namespace BlazorE2E.ApiServer;

/// <summary>
/// The API that the HTTP and SignalR client scenarios call from WebAssembly, on another origin, with CORS. From the
/// Selenium suite's CorsStartup, its controllers, and its ChatHub. It's also the weather API and the OpenTelemetry
/// collector of the gateway tests.
/// </summary>
public class Program
{
    private const string CorsPolicy = "Scenarios";
    private const string CounterCookie = "test-counter-cookie";

    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddCors(options => options.AddPolicy(CorsPolicy, policy => policy
            // Requests with credentials need the origin itself rather than a wildcard. The test apps run on loopback.
            .SetIsOriginAllowed(origin => new Uri(origin).IsLoopback)
            .AllowAnyHeader()
            .WithExposedHeaders("MyCustomHeader")
            .AllowAnyMethod()
            .AllowCredentials()));
        builder.Services.AddSignalR();

        var app = builder.Build();
        app.UseCors(CorsPolicy);

        var api = app.MapGroup("api");

        api.MapGet("person", (HttpResponse response) =>
        {
            response.Headers["MyCustomHeader"] = "My custom value";
            return new[] { "value1", "value2" };
        });
        api.MapPost("person", async (HttpRequest request) =>
        {
            using var reader = new StreamReader(request.Body);
            return $"You posted: {await reader.ReadToEndAsync()}";
        });
        api.MapPut("person", (Person person) => person);
        api.MapDelete("person", (HttpRequest request) => "REQUEST HEADERS:\n" + string.Concat(
            request.Headers.Select(header => FormattableString.Invariant($"{header.Key}: {string.Join(",", header.Value.ToArray())}\n"))));

        // 256 bytes with the values 0 to 255. A post returns them in the order that they arrived after it checks that
        // they arrived reversed.
        api.MapGet("data", () => Results.File(Enumerable.Range(0, 256).Select(value => (byte)value).ToArray(), "application/octet-stream"));
        api.MapPost("data", async (HttpRequest request) =>
        {
            using var body = new MemoryStream();
            await request.Body.CopyToAsync(body);
            var bytes = body.ToArray();
            Array.Reverse(bytes);
            return bytes.Length == 256 && bytes.Select((value, index) => value == index).All(matches => matches)
                ? Results.File(bytes, "application/octet-stream")
                : Results.BadRequest();
        });

        api.MapGet("cookie/reset", (HttpResponse response) =>
        {
            response.Cookies.Delete(CounterCookie);
            return "Reset completed";
        });
        api.MapGet("cookie/increment", (HttpRequest request, HttpResponse response) =>
        {
            var counter = request.Cookies.TryGetValue(CounterCookie, out var value) ? int.Parse(value, CultureInfo.InvariantCulture) : 0;
            counter++;
            response.Cookies.Append(CounterCookie, counter.ToString(CultureInfo.InvariantCulture));
            return $"Counter value is {counter}";
        });

        app.MapHub<ChatHub>("/chathub");

        // The weather API that BlazorE2E.GatewayClient calls through service discovery.
        app.MapGet("weatherforecast", (ILogger<Program> logger) =>
        {
            logger.LogInformation("Weather forecast requested.");
            return new WeatherForecast[]
            {
                new("2026-01-01", 25, "Warm"),
                new("2026-01-02", 30, "Hot"),
                new("2026-01-03", 15, "Cool"),
            };
        });

        // A collector for the OpenTelemetry data that BlazorE2E.GatewayClient exports through the gateway's reverse
        // proxy. It logs each export, so tests can wait for it in the server log. The exporter adds the gRPC method's
        // path to the signal's endpoint.
        app.MapPost("v1/{signal}/{**method}", async (string signal, HttpRequest request, ILogger<Program> logger) =>
        {
            using var body = new MemoryStream();
            await request.Body.CopyToAsync(body);
            logger.LogInformation("OTLP {Signal} export received ({Length} bytes).", signal, body.Length);
            return Results.Ok();
        });

        app.Run();
    }

    internal sealed record WeatherForecast(string Date, int TemperatureC, string Summary);

    internal sealed class Person
    {
        public int Id { get; set; }

        public string? Name { get; set; }
    }

    internal sealed class ChatHub : Hub
    {
        // Replies to the caller only: tests share the instance, and each test expects its own message.
        public Task SendMessage(string user, string message) => Clients.Caller.SendAsync("ReceiveMessage", user, message);

        public string GetHeaderValue(string headerName)
        {
            var context = Context.GetHttpContext() ?? throw new InvalidOperationException("The connection has no HttpContext.");
            return context.Request.Headers[headerName].ToString();
        }
    }
}
