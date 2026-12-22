// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Discovery;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Microsoft.AspNetCore.Components.Endpoints;

public class ServiceWorkerEndpointsTest
{
    [Fact]
    public void GetAssets_ListsEachAssetOnceAtItsFingerprintedUrl()
    {
        var resources = new ResourceAssetCollection(
        [
            new("app.css", [new("integrity", "sha256-app")]),
            new("app.abc123.css", [new("label", "app.css"), new("integrity", "sha256-app")]),
            new("app.abc123.css.br", [new("label", "app.css.br"), new("integrity", "sha256-app-br")]),
            new("_framework/dotnet.native.xyz.wasm", [new("integrity", "sha256-native")]),
            new("_framework/dotnet.native.xyz.wasm.gz", [new("integrity", "sha256-native-gz")]),
        ]);

        var assets = ServiceWorkerEndpoints.GetAssets(
            resources,
            new ResourceCollectionUrlMetadata("./_framework/resource-collection.rc1.js", "sha256-rc"));

        ServiceWorkerEndpoints.ServiceWorkerAsset[] expected =
        [
            new("app.abc123.css", "sha256-app", "app.css"),
            new("_framework/dotnet.native.xyz.wasm", "sha256-native", null),
            new("_framework/resource-collection.rc1.js", "sha256-rc", "_framework/resource-collection.js"),
        ];
        Assert.Equal(expected, assets);
    }

    [Theory]
    [InlineData("/", "^/?$", "/", "/other")]
    [InlineData("/Account/Login", "^/Account/Login/?$", "/account/login", "/Account/Login/x")]
    [InlineData("/Account/Manage/{*path}", "^/Account/Manage(?:/.*)?/?$", "/Account/Manage/Email/x", "/Account/Managed")]
    [InlineData("/items/{id:int?}", "^/items(?:/[^/]+)?/?$", "/items/5", "/items/5/6")]
    [InlineData("/files/{name}.{ext}", "^/files/[^/]+\\.[^/]+/?$", "/files/a.txt", "/files/a")]
    public void CreateRoutePattern_MatchesTheRouteCaseInsensitively(string route, string expectedPattern, string matchingPath, string otherPath)
    {
        var pattern = ServiceWorkerEndpoints.CreateRoutePattern(route);

        Assert.Equal(expectedPattern, pattern);
        Assert.Matches(new Regex(pattern, RegexOptions.IgnoreCase), matchingPath);
        Assert.DoesNotMatch(new Regex(pattern, RegexOptions.IgnoreCase), otherPath);
    }

    [Fact]
    public void GetServerRoutePatterns_IncludesOnlyPagesExcludedFromInteractiveRouting()
    {
        var pages = new List<PageComponentInfo>
        {
            new("Login", typeof(AppShellPage), "/Account/Login", [new ExcludeFromInteractiveRoutingAttribute()]),
            new("Counter", typeof(AppShellPage), "/counter", []),
        };

        var patterns = ServiceWorkerEndpoints.GetServerRoutePatterns(pages);

        Assert.Equal(["^/Account/Login/?$"], patterns);
    }

    [Fact]
    public void CreateAssetsManifest_VersionChangesWithAssetsApplicationAndOfflineSupport()
    {
        var applicationVersion = Guid.NewGuid();
        ServiceWorkerEndpoints.ServiceWorkerAsset[] assets = [new("app.abc123.css", "sha256-app", "app.css")];

        var (content, version) = ServiceWorkerEndpoints.CreateAssetsManifest(assets, offlineSupport: true, ["^/Account/Login/?$"], applicationVersion);
        var (_, sameVersion) = ServiceWorkerEndpoints.CreateAssetsManifest(assets, offlineSupport: true, ["^/Account/Login/?$"], applicationVersion);
        var (_, changedAssetVersion) = ServiceWorkerEndpoints.CreateAssetsManifest([new("app.def456.css", "sha256-app2", "app.css")], offlineSupport: true, ["^/Account/Login/?$"], applicationVersion);
        var (_, changedApplicationVersion) = ServiceWorkerEndpoints.CreateAssetsManifest(assets, offlineSupport: true, ["^/Account/Login/?$"], Guid.NewGuid());
        var (_, disabledOfflineSupportVersion) = ServiceWorkerEndpoints.CreateAssetsManifest(assets, offlineSupport: false, ["^/Account/Login/?$"], applicationVersion);

        Assert.Equal(version, sameVersion);
        Assert.NotEqual(version, changedAssetVersion);
        Assert.NotEqual(version, changedApplicationVersion);
        Assert.NotEqual(version, disabledOfflineSupportVersion);

        var manifest = ParseManifest(content);
        Assert.Equal(version, manifest.GetProperty("version").GetString());
        Assert.True(manifest.GetProperty("offlineSupport").GetBoolean());
        Assert.Equal("_framework/app-shell", manifest.GetProperty("appShell").GetString());
        Assert.Equal("^/Account/Login/?$", Assert.Single(manifest.GetProperty("serverRoutes").EnumerateArray()).GetString());
        var asset = Assert.Single(manifest.GetProperty("assets").EnumerateArray());
        Assert.Equal("app.abc123.css", asset.GetProperty("url").GetString());
        Assert.Equal("sha256-app", asset.GetProperty("hash").GetString());
        Assert.Equal("app.css", asset.GetProperty("label").GetString());
    }

    [Fact]
    public async Task AssetsManifestEndpoint_ServesScriptAndHonorsETag()
    {
        var (endpoint, version) = ServiceWorkerEndpoints.CreateAssetsManifestEndpoint(
            new ServiceWorkerOptions(),
            new ResourceAssetCollection([new("app.abc123.css", [new("label", "app.css"), new("integrity", "sha256-app")])]),
            resourceCollectionUrl: null,
            pages: [],
            Guid.NewGuid());

        Assert.Equal("service-worker-assets.js", ((RouteEndpoint)endpoint).RoutePattern.RawText);

        var context = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        await endpoint.RequestDelegate(context);

        Assert.Equal("text/javascript; charset=utf-8", context.Response.ContentType);
        Assert.Equal("no-cache", context.Response.Headers.CacheControl);
        Assert.Equal($"\"{version}\"", context.Response.Headers.ETag);
        var manifest = ParseManifest(((MemoryStream)context.Response.Body).ToArray());
        Assert.True(manifest.GetProperty("offlineSupport").GetBoolean());
        Assert.Equal("_framework/app-shell", manifest.GetProperty("appShell").GetString());

        var conditionalContext = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        conditionalContext.Request.Headers.IfNoneMatch = context.Response.Headers.ETag;
        await endpoint.RequestDelegate(conditionalContext);

        Assert.Equal(StatusCodes.Status304NotModified, conditionalContext.Response.StatusCode);
        Assert.Equal(0, conditionalContext.Response.Body.Length);
    }

    private static JsonElement ParseManifest(byte[] content)
    {
        var script = Encoding.UTF8.GetString(content);
        Assert.StartsWith("self.assetsManifest = ", script);
        return JsonDocument.Parse(script["self.assetsManifest = ".Length..].TrimEnd().TrimEnd(';')).RootElement;
    }
}
