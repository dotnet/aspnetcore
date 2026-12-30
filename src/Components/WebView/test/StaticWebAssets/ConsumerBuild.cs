// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit.Abstractions;

namespace Microsoft.AspNetCore.Components.WebView.StaticWebAssets;

/// <summary>
/// Creates a throwaway solution on disk that references the locally-built WebView package and runs
/// the SDK selected by the test build to build/publish it. Used to validate that consuming the package produces
/// the expected static web asset endpoints (issue #67374).
///
/// Working folders live under the repo's artifacts/tmp directory (not the system temp folder), and
/// every build/publish captures a binary log under artifacts/log so failures can be diagnosed from
/// CI. The working folder is preserved when a build fails and removed on success.
/// </summary>
internal sealed class ConsumerBuild : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _root;
    private readonly string _packagesFolder;
    private readonly string _id;
    private bool _preserve;

    public ConsumerBuild(ITestOutputHelper output, bool isolateNuGetFeeds = true, [CallerMemberName] string testName = "")
    {
        _output = output;
        _id = $"{testName}-{Guid.NewGuid():N}";
        _root = Path.Combine(StaticWebAssetsTestData.ArtifactsTmpDir, "ComponentsWebViewStaticWebAssetsTests", _id);
        Directory.CreateDirectory(_root);
        _packagesFolder = Path.Combine(_root, ".nuget-packages");

        // Isolate the build from the repo and from any other test run while carrying the minimum
        // bootstrap SDK workarounds needed to build the repo's future target framework.
        File.WriteAllText(Path.Combine(_root, "Directory.Build.props"), """
            <Project>
              <PropertyGroup>
                <NETCoreAppMaximumVersion>99.9</NETCoreAppMaximumVersion>
                <LoadPrunePackageDataFromNearestFramework>true</LoadPrunePackageDataFromNearestFramework>
                <AllowMissingPrunePackageData>true</AllowMissingPrunePackageData>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(_root, "Directory.Build.targets"), """
            <Project>
              <ItemGroup>
                <KnownAppHostPack Include="@(KnownAppHostPack->WithMetadataValue('TargetFramework', 'net11.0'))"
                                  TargetFramework="$(TargetFramework)"
                                  Condition="!(@(KnownAppHostPack->AnyHaveMetadataValue('TargetFramework', '$(TargetFramework)')))" />
                <KnownRuntimePack Include="@(KnownRuntimePack->WithMetadataValue('TargetFramework', 'net11.0'))"
                                  TargetFramework="$(TargetFramework)"
                                  Condition="!(@(KnownRuntimePack->AnyHaveMetadataValue('TargetFramework', '$(TargetFramework)')))" />
                <KnownFrameworkReference Include="@(KnownFrameworkReference->WithMetadataValue('TargetFramework', 'net11.0'))"
                                         TargetFramework="$(TargetFramework)"
                                         Condition="!(@(KnownFrameworkReference->AnyHaveMetadataValue('TargetFramework', '$(TargetFramework)')))" />
              </ItemGroup>
            </Project>
            """);

        if (!isolateNuGetFeeds)
        {
            // ProjectReference (P2P) mode: the app references the WebView source project, so it needs
            // no package feed of its own. Inherit the repo's NuGet.config (the working folder lives
            // under the repo's artifacts) so the referenced project's dependencies resolve.
            return;
        }

        // Use an isolated global-packages folder so the freshly-built package under test is never
        // served stale from a shared cache, while adding the repo's package cache as a read-only
        // fallback so the exact transitive package versions the repo restored (which may not be
        // published to public feeds yet) can still be resolved.
        var repoCache = StaticWebAssetsTestData.NuGetPackageRoot.TrimEnd('\\', '/');
        File.WriteAllText(Path.Combine(_root, "NuGet.config"), $"""
            <configuration>
              <config>
                <add key="globalPackagesFolder" value="{_packagesFolder}" />
              </config>
              <fallbackPackageFolders>
                <clear />
                <add key="repo-cache" value="{repoCache}" />
              </fallbackPackageFolders>
              <packageSources>
                <clear />
                <add key="local-shipping" value="{StaticWebAssetsTestData.ShippingPackagesDir.TrimEnd('\\', '/')}" />
                <add key="local-nonshipping" value="{StaticWebAssetsTestData.NonShippingPackagesDir.TrimEnd('\\', '/')}" />
                <add key="dotnet-public" value="https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json" />
                <add key="nuget" value="https://api.nuget.org/v3/index.json" />
              </packageSources>
            </configuration>
            """);
    }

    public string Root => _root;

    public string CreateProject(string relativeDir, string fileName, string content)
    {
        var dir = Path.Combine(_root, relativeDir);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, fileName);
        File.WriteAllText(path, content);
        return path;
    }

    public void CreateFile(string relativePath, string content)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    /// <param name="verb">The dotnet verb plus its options, e.g. "publish -c Release".</param>
    /// <param name="projectPath">Project to build, absolute or relative to the working folder.</param>
    /// <param name="evictWebViewPackage">Whether the build needs the freshly packed WebView package.</param>
    public ProcessResult Run(string verb, string projectPath, bool evictWebViewPackage = true)
    {
        // The package version under test is constant (e.g. 12.0.0-dev). Make sure a previously
        // extracted copy in the shared repo cache (used as a fallback folder) can't shadow the
        // freshly built package; restore will then pull it from the local feed.
        if (evictWebViewPackage)
        {
            EvictFromFallbackCache("Microsoft.AspNetCore.Components.WebView");
        }

        // Capture a binary log under artifacts/log so CI uploads it and failures can be analyzed.
        var verbName = verb.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "build";
        var binlogPath = Path.Combine(StaticWebAssetsTestData.ArtifactsLogDir, $"WebViewStaticWebAssets-{_id}-{verbName}.binlog");
        Directory.CreateDirectory(StaticWebAssetsTestData.ArtifactsLogDir);

        var dotNetHost = StaticWebAssetsTestData.DotNetHost;
        var dotNetRoot = Path.GetDirectoryName(dotNetHost)!;
        var targetingPackRoot = StaticWebAssetsTestData.NetCoreTargetingPackRoot;
        if (string.IsNullOrEmpty(targetingPackRoot) || !Directory.Exists(targetingPackRoot))
        {
            targetingPackRoot = Path.Combine(dotNetRoot, "packs");
        }

        var arguments = $"{verb} \"{Path.Combine(_root, projectPath)}\" -p:NetCoreTargetingPackRoot=\"{targetingPackRoot.TrimEnd('\\', '/')}\" -bl:\"{binlogPath}\"";
        var psi = new ProcessStartInfo(dotNetHost)
        {
            Arguments = arguments,
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            InheritedHandles = [],
        };

        // Keep the runtime root aligned with the selected SDK host.
        psi.Environment["DOTNET_ROOT"] = dotNetRoot;
        psi.Environment["DOTNET_MULTILEVEL_LOOKUP"] = "0";
        psi.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";
        psi.Environment["DOTNET_NOLOGO"] = "1";
        psi.Environment.Remove("MSBuildSDKsPath");

        _output.WriteLine($"> dotnet {arguments}");

        var output = new StringBuilder();
        using var process = new Process { StartInfo = psi };
        process.Start();

        TimeSpan timeout = TimeSpan.FromMinutes(5);
        long startTimestamp = Stopwatch.GetTimestamp();
        ProcessExitStatus status;
        try
        {
            foreach (ProcessOutputLine line in process.ReadAllLines(timeout))
            {
                output.AppendLine(line.Content);
            }

            TimeSpan remaining = timeout - Stopwatch.GetElapsedTime(startTimestamp);
            if (remaining <= TimeSpan.Zero || !process.TryWaitForExitStatus(remaining, out ProcessExitStatus? exitStatus))
            {
                throw new TimeoutException();
            }

            status = exitStatus!;
        }
        catch (TimeoutException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            _preserve = true;
            throw new TimeoutException($"'dotnet {verb}' timed out. Binlog: {binlogPath}\n{output}");
        }

        var result = new ProcessResult(status.ExitCode, output.ToString(), binlogPath);

        _output.WriteLine(result.Output);
        _output.WriteLine($"Exit code: {result.ExitCode}. Binlog: {binlogPath}");
        if (!result.Succeeded)
        {
            // Leave the working folder in place so the failure can be investigated locally.
            _preserve = true;
        }

        return result;
    }

    public void Dispose()
    {
        if (_preserve)
        {
            _output.WriteLine($"Build failed; preserving working folder for investigation: {_root}");
            return;
        }

        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch
        {
            // Best effort cleanup.
        }
    }

    private static void EvictFromFallbackCache(string packageId)
    {
        var dir = Path.Combine(
            StaticWebAssetsTestData.NuGetPackageRoot,
            packageId.ToLowerInvariant(),
            StaticWebAssetsTestData.PackageVersion);

        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
            // Best effort; if it can't be removed restore may still succeed from the local feed.
        }
    }
}

internal sealed record ProcessResult(int ExitCode, string Output, string BinlogPath)
{
    public bool Succeeded => ExitCode == 0;

    /// <summary>
    /// True when the failure looks like it was caused by an inability to reach the NuGet feeds rather
    /// than a real build problem, so offline environments can skip instead of failing.
    /// </summary>
    public bool LooksLikeNetworkFailure
        => !Succeeded &&
           (Output.Contains("Unable to load the service index", StringComparison.OrdinalIgnoreCase) ||
            Output.Contains("NU1301", StringComparison.OrdinalIgnoreCase) ||
            Output.Contains("Unable to resolve", StringComparison.OrdinalIgnoreCase) && Output.Contains("nuget", StringComparison.OrdinalIgnoreCase) ||
            Output.Contains("The remote name could not be resolved", StringComparison.OrdinalIgnoreCase) ||
            Output.Contains("No such host is known", StringComparison.OrdinalIgnoreCase));
}
