// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using Microsoft.AspNetCore.SignalR;

namespace BlazorE2E.WebApp;

/// <summary>
/// The Blazor Web App as the API origin of the HTTP and SignalR client scenarios, when a test starts an instance with
/// <see cref="ConfigurationKey"/>. The scenarios call it from WebAssembly, on another origin, with CORS. From the Selenium
/// suite's CorsStartup, its controllers, and its ChatHub.
/// </summary>
public static class ApiOrigin
{
    public const string ConfigurationKey = "Scenarios:ApiOrigin";

    private const string CorsPolicy = "ApiOrigin";
    private const string CounterCookie = "test-counter-cookie";

    public static bool IsEnabled(IConfiguration configuration) => configuration.GetValue<bool>(ConfigurationKey);

    public static void AddApiOrigin(this IServiceCollection services)
    {
        services.AddCors(options => options.AddPolicy(CorsPolicy, policy => policy
            // Requests with credentials need the origin itself rather than a wildcard. The test apps run on loopback.
            .SetIsOriginAllowed(origin => new Uri(origin).IsLoopback)
            .AllowAnyHeader()
            .WithExposedHeaders("MyCustomHeader")
            .AllowAnyMethod()
            .AllowCredentials()));
        services.AddSignalR();
    }

    public static void UseApiOrigin(this WebApplication app)
    {
        app.UseCors(CorsPolicy);
    }

    public static void MapApiOrigin(this WebApplication app)
    {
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
    }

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
