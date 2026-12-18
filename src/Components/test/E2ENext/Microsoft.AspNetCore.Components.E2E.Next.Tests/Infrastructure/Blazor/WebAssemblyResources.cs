// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Testing;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

// Framework details that the Interactive Auto render mode support depends on. They mirror blazor.web.js
// (WebRootComponentManager.ts) and the WebAssembly runtime's resource layout, and the library's E2E tests
// (AutoRenderModeTests) fail when they change.
internal static partial class WebAssemblyResources
{
    // blazor.web.js records the resource hash of the last WebAssembly build that it downloaded for the origin under
    // this key, and for each app under '{key}:{main assembly name}'. Auto uses Server when the origin key is missing
    // (first visit) or the app key doesn't match the current build (app update).
    public const string ResourceHashKey = "blazor-resource-hash";

    // Resources from some build of an app on the origin, but not from the app's current build. Without an entry for
    // the app, the Auto render mode treats the app as updated.
    public const string OutdatedResourceHashEntriesJson = """{"blazor-resource-hash":"components-testing-outdated-build"}""";

    public const string RemoveResourceHashEntriesScript = """
        () => {
            for (const key of Object.keys(localStorage)) {
                if (key === 'blazor-resource-hash' || key.startsWith('blazor-resource-hash:')) {
                    localStorage.removeItem(key);
                }
            }
        }
        """;

    public const string ReplaceResourceHashEntriesScript = """
        entriesJson => {
            for (const key of Object.keys(localStorage)) {
                if (key === 'blazor-resource-hash' || key.startsWith('blazor-resource-hash:')) {
                    localStorage.removeItem(key);
                }
            }
            for (const [key, value] of Object.entries(JSON.parse(entriesJson))) {
                localStorage.setItem(key, value);
            }
        }
        """;

    public const string ReadResourceHashEntriesScript = """
        () => JSON.stringify(Object.fromEntries(Object.keys(localStorage)
            .filter(key => key === 'blazor-resource-hash' || key.startsWith('blazor-resource-hash:'))
            .map(key => [key, localStorage.getItem(key)])))
        """;

    // blazor.web.js writes the origin and app entries together after the WebAssembly resources have downloaded.
    public const string AreResourcesCachedScript = """
        () => {
            const hash = localStorage.getItem('blazor-resource-hash');
            return !!hash && Object.keys(localStorage)
                .some(key => key.startsWith('blazor-resource-hash:') && localStorage.getItem(key) === hash);
        }
        """;

    public static bool IsResourceHashKey(string key)
        => key == ResourceHashKey || key.StartsWith(ResourceHashKey + ":", StringComparison.Ordinal);

    // The WebAssembly resources that the runtime downloads after it has read its boot configuration: the native
    // runtime and its JavaScript modules, assemblies (including satellite assemblies), symbols, and ICU data.
    // dotnet.js isn't included because it carries the boot configuration, which the Auto render mode needs to
    // decide that it should use Server. blazor.*.js isn't included because it starts Blazor.
    [GeneratedRegex(@"/_framework/(?:dotnet\.(?:native|runtime)\.(?:[^/?]+\.)?js|[^?]+\.(?:wasm|pdb|dat))(?:\?.*)?$")]
    public static partial Regex DownloadPattern();
}
