// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json;
using Xunit.Abstractions;

namespace Microsoft.AspNetCore.Components.WebView.StaticWebAssets;

public class FrameworkAssetsBuildTests(ITestOutputHelper output)
{
    [Fact]
    public void BuildPlatformWithoutNode_GeneratesFrameworkAssetsManifest()
    {
        using var build = new ConsumerBuild(output, isolateNuGetFeeds: false, testName: "FrameworkAssets");
        var project = Path.Combine(StaticWebAssetsTestData.RepoRoot, "src", "Components", "Platform", "src",
            "Microsoft.AspNetCore.Components.Platform.csproj");
        var obj = Path.Combine(build.Root, "obj");
        var bin = Path.Combine(build.Root, "bin");
        var manifest = Path.Combine(obj, "Microsoft.AspNetCore.App.Internal.Assets", "Debug",
            StaticWebAssetsTestData.DefaultTargetFramework, "staticwebassets.build.json");

        Assert.False(File.Exists(manifest), $"Expected an isolated build with no pre-existing manifest at {manifest}.");

        // Use the repo's restored packages, but no remote feeds or shared build outputs.
        var packagesPath = StaticWebAssetsTestData.NuGetPackageRoot.TrimEnd('\\', '/');
        var result = build.Run(
            $"build -c Debug -p:BuildNodeJS=false -p:ArtifactsObjDir=\"{obj}/\" -p:ArtifactsBinDir=\"{bin}/\" "
            + $"-p:RestoreSources=\"{build.Root}\" -p:RestorePackagesPath=\"{packagesPath}\" -p:NuGetAudit=false",
            project, evictWebViewPackage: false);

        Assert.True(result.Succeeded, result.Output);
        Assert.True(File.Exists(manifest), $"The referenced framework assets project did not generate {manifest}.");
        using var json = JsonDocument.Parse(File.ReadAllText(manifest));
        Assert.Empty(json.RootElement.GetProperty("Assets").EnumerateArray());
    }
}
