// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Discovery;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.Endpoints;

internal static partial class ServiceWorkerEndpoints
{
    internal const string AssetsManifestRoute = "service-worker-assets.js";
    internal const string AppShellRoute = "_framework/app-shell";
    internal const string AppShellVersionHeader = "Blazor-Service-Worker-Version";

    private static readonly object WebAssemblyRootComponentKey = new();

    internal static readonly PageComponentInfo AppShellPageInfo = new(
        "App shell",
        typeof(AppShellPage),
        AppShellRoute,
        [AppShellMetadata.Instance]);

    // The app shell runs the app in the browser when the server can't be reached, which requires WebAssembly.
    internal static void AssertWebAssemblyRenderModeIsConfigured(IEnumerable<IComponentRenderMode> configuredRenderModes)
    {
        foreach (var renderMode in configuredRenderModes)
        {
            // Allow for configured render modes that are subclasses of the known types.
            if (renderMode is InteractiveWebAssemblyRenderMode or InteractiveAutoRenderMode)
            {
                return;
            }
        }

        throw new InvalidOperationException(
            $"'{nameof(RazorComponentsEndpointConventionBuilderExtensions.WithServiceWorker)}' requires the interactive WebAssembly " +
            "render mode, because the app must run in the browser when the server can't be reached. When calling " +
            $"'{nameof(RazorComponentsEndpointRouteBuilderExtensions.MapRazorComponents)}', add a call to " +
            "'AddInteractiveWebAssemblyRenderMode'. For example, " +
            $"'app.{nameof(RazorComponentsEndpointRouteBuilderExtensions.MapRazorComponents)}<...>().AddInteractiveWebAssemblyRenderMode()." +
            $"{nameof(RazorComponentsEndpointConventionBuilderExtensions.WithServiceWorker)}()'.");
    }

    internal static void MarkWebAssemblyRootComponent(HttpContext context)
        => context.Items[WebAssemblyRootComponentKey] = true;

    internal static bool HasWebAssemblyRootComponent(HttpContext context)
        => context.Items.ContainsKey(WebAssemblyRootComponentKey);

    internal static (Endpoint Endpoint, string Version) CreateAssetsManifestEndpoint(
        ServiceWorkerOptions options,
        ResourceAssetCollection? resources,
        ResourceCollectionUrlMetadata? resourceCollectionUrl,
        IReadOnlyList<PageComponentInfo> pages,
        Guid applicationVersion)
    {
        var (content, version) = CreateAssetsManifest(
            GetAssets(resources, resourceCollectionUrl),
            options.EnableOfflineSupport,
            GetServerRoutePatterns(pages),
            applicationVersion);

        var etag = $"\"{version}\"";
        var builder = new RouteEndpointBuilder(
            context => WriteAssetsManifestAsync(context, content, etag),
            RoutePatternFactory.Parse(AssetsManifestRoute),
            order: -100)
        {
            DisplayName = $"Service worker assets manifest ({AssetsManifestRoute})",
        };
        builder.Metadata.Add(new HttpMethodMetadata([HttpMethods.Get, HttpMethods.Head]));
        return (builder.Build(), version);
    }

    // The app shell references the assets of the version that the server runs. The header lets a service worker cache
    // the app shell only when it matches the assets that the service worker cached, even if the server was updated
    // between the requests.
    // An app shell without a WebAssembly component can't run the app offline, for example when the app uses per-page
    // interactivity. That's logged once, for the first app shell that renders successfully without one.
    internal static Action<EndpointBuilder> CreateAppShellConvention(string version)
    {
        var reportedMissingWebAssemblyRootComponent = 0;
        return builder =>
        {
            var requestDelegate = builder.RequestDelegate!;
            builder.RequestDelegate = async context =>
            {
                context.Response.Headers[AppShellVersionHeader] = version;
                await requestDelegate(context);

                if (context.Response.StatusCode == StatusCodes.Status200OK &&
                    !HasWebAssemblyRootComponent(context) &&
                    Interlocked.Exchange(ref reportedMissingWebAssemblyRootComponent, 1) == 0)
                {
                    var loggerFactory = context.RequestServices.GetRequiredService<ILoggerFactory>();
                    Log.AppShellWithoutWebAssemblyRootComponent(loggerFactory.CreateLogger(typeof(ServiceWorkerEndpoints).FullName!));
                }
            };
        };
    }

    internal static List<ServiceWorkerAsset> GetAssets(ResourceAssetCollection? resources, ResourceCollectionUrlMetadata? resourceCollectionUrl)
    {
        var result = new List<ServiceWorkerAsset>();
        if (resources is not null)
        {
            var list = (IReadOnlyList<ResourceAsset>)resources;

            // A fingerprinted asset is exposed at its fingerprinted URL and at a URL without the fingerprint (its label).
            // List each asset once, at the fingerprinted URL, and record the label so the service worker can map both URLs.
            var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var urls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var resource in list)
            {
                urls.Add(resource.Url);
                if (GetProperty(resource, "label") is { } label)
                {
                    labels.Add(label);
                }
            }

            foreach (var resource in list)
            {
                var label = GetProperty(resource, "label");
                if ((label is null && labels.Contains(resource.Url)) || IsCompressedVariant(resource.Url, urls))
                {
                    continue;
                }

                result.Add(new(resource.Url, GetProperty(resource, "integrity"), label));
            }
        }

        if (resourceCollectionUrl is not null)
        {
            result.Add(new(
                resourceCollectionUrl.Url.StartsWith("./", StringComparison.Ordinal) ? resourceCollectionUrl.Url[2..] : resourceCollectionUrl.Url,
                resourceCollectionUrl.Integrity,
                string.Format(CultureInfo.InvariantCulture, ResourceCollectionConvention.ResourceCollectionUrlFormat, "", "")));
        }

        return result;
    }

    internal static List<string> GetServerRoutePatterns(IReadOnlyList<PageComponentInfo> pages)
    {
        var patterns = new List<string>();
        foreach (var page in pages)
        {
            foreach (var metadata in page.Metadata)
            {
                if (metadata is ExcludeFromInteractiveRoutingAttribute)
                {
                    patterns.Add(CreateRoutePattern(page.Route));
                    break;
                }
            }
        }

        patterns.Sort(StringComparer.Ordinal);
        return patterns;
    }

    // Produces a JavaScript regular expression source that matches the path of the route relative to the application
    // base path, with a leading '/'. The service worker uses it case-insensitively, like endpoint routing.
    internal static string CreateRoutePattern(string route)
    {
        var pattern = RoutePatternFactory.Parse(route);
        var builder = new StringBuilder("^");
        foreach (var segment in pattern.PathSegments)
        {
            if (segment.IsSimple && segment.Parts[0] is RoutePatternParameterPart { IsOptional: true } or RoutePatternParameterPart { IsCatchAll: true })
            {
                var parameter = (RoutePatternParameterPart)segment.Parts[0];
                builder.Append(parameter.IsCatchAll ? "(?:/.*)?" : "(?:/[^/]+)?");
                continue;
            }

            builder.Append('/');
            foreach (var part in segment.Parts)
            {
                switch (part)
                {
                    case RoutePatternLiteralPart literal:
                        AppendEscaped(builder, literal.Content);
                        break;
                    case RoutePatternSeparatorPart separator:
                        AppendEscaped(builder, separator.Content);
                        break;
                    case RoutePatternParameterPart parameter:
                        builder.Append(parameter.IsCatchAll ? ".*" : "[^/]+");
                        break;
                }
            }
        }

        builder.Append("/?$");
        return builder.ToString();

        static void AppendEscaped(StringBuilder builder, string value)
        {
            foreach (var c in value)
            {
                if (c is '\\' or '^' or '$' or '.' or '|' or '?' or '*' or '+' or '(' or ')' or '[' or ']' or '{' or '}' or '/' or '-')
                {
                    builder.Append('\\');
                }

                builder.Append(c);
            }
        }
    }

    internal static (byte[] Content, string Version) CreateAssetsManifest(
        IReadOnlyList<ServiceWorkerAsset> assets,
        bool offlineSupport,
        IReadOnlyList<string> serverRoutes,
        Guid applicationVersion)
    {
        var version = ComputeVersion(assets, offlineSupport, serverRoutes, applicationVersion);

        using var stream = new MemoryStream();
        stream.Write("self.assetsManifest = "u8);
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("version", version);
            writer.WriteBoolean("offlineSupport", offlineSupport);
            writer.WriteString("appShell", AppShellRoute);

            writer.WriteStartArray("serverRoutes");
            foreach (var route in serverRoutes)
            {
                writer.WriteStringValue(route);
            }
            writer.WriteEndArray();

            writer.WriteStartArray("assets");
            foreach (var asset in assets)
            {
                writer.WriteStartObject();
                writer.WriteString("url", asset.Url);
                if (asset.Hash is not null)
                {
                    writer.WriteString("hash", asset.Hash);
                }
                if (asset.Label is not null)
                {
                    writer.WriteString("label", asset.Label);
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        stream.Write(";\n"u8);
        return (stream.ToArray(), version);
    }

    private static string ComputeVersion(
        IReadOnlyList<ServiceWorkerAsset> assets,
        bool offlineSupport,
        IReadOnlyList<string> serverRoutes,
        Guid applicationVersion)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> guidBytes = stackalloc byte[16];
        applicationVersion.TryWriteBytes(guidBytes);
        hash.AppendData(guidBytes);
        Append(hash, offlineSupport ? "offline" : "online");
        foreach (var route in serverRoutes)
        {
            Append(hash, route);
        }

        foreach (var asset in assets)
        {
            Append(hash, asset.Url);
            Append(hash, asset.Hash);
            Append(hash, asset.Label);
        }

        Span<byte> result = stackalloc byte[32];
        hash.GetHashAndReset(result);
        return WebUtilities.WebEncoders.Base64UrlEncode(result[..9]);

        static void Append(IncrementalHash hash, string? value)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(value ?? ""));
            hash.AppendData([0]);
        }
    }

    private static async Task WriteAssetsManifestAsync(HttpContext context, byte[] content, string etag)
    {
        var response = context.Response;
        response.Headers.ETag = etag;
        response.Headers.CacheControl = "no-cache";
        if (context.Request.Headers.IfNoneMatch.ToString() == etag)
        {
            response.StatusCode = StatusCodes.Status304NotModified;
            return;
        }

        response.ContentType = "text/javascript; charset=utf-8";
        response.ContentLength = content.Length;
        if (!HttpMethods.IsHead(context.Request.Method))
        {
            await response.Body.WriteAsync(content);
        }
    }

    // Compressed files are also exposed at their own URLs, but the browser receives them through content negotiation on
    // the URL of the uncompressed asset, which is the URL the service worker caches.
    private static bool IsCompressedVariant(string url, HashSet<string> urls) =>
        (url.EndsWith(".br", StringComparison.OrdinalIgnoreCase) || url.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
        && urls.Contains(url[..^3]);

    private static string? GetProperty(ResourceAsset resource, string name)
    {
        foreach (var property in resource.Properties ?? [])
        {
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value;
            }
        }

        return null;
    }

    internal readonly record struct ServiceWorkerAsset(string Url, string? Hash, string? Label);

    private static partial class Log
    {
        [LoggerMessage(1, LogLevel.Warning,
            "The app shell at '" + AppShellRoute + "' doesn't render any component with the interactive WebAssembly or Auto render mode, " +
            "so a service worker can't use it to run the app when the server can't be reached. Service worker support requires " +
            "the app's routes to be interactive with WebAssembly or Auto, for example '<Routes @rendermode=\"InteractiveWebAssembly\" />' " +
            "in the root component.",
            EventName = "AppShellWithoutWebAssemblyRootComponent")]
        public static partial void AppShellWithoutWebAssemblyRootComponent(ILogger logger);
    }
}
