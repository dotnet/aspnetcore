// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.BrowserTesting;
using Microsoft.AspNetCore.Internal;
using Microsoft.Extensions.CommandLineUtils;
using Microsoft.Playwright;
using Templates.Test.Helpers;
using Microsoft.AspNetCore.InternalTesting;
using Xunit.Abstractions;

namespace BlazorTemplates.Tests;

#pragma warning disable xUnit1041 // Fixture arguments to test classes must have fixture sources

public class WebWorkerTemplateE2ETest(ProjectFactoryFixture projectFactory) : BlazorTemplateTest(projectFactory)
{
    public override string ProjectType => "blazorwasm";

    private static readonly string TestAssetsPath = Path.Combine(
        Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),
        "TestAssets",
        "WebWorker");

    private static Project _sharedHostProject;
    private static bool _hostInitialized;

    protected override async Task InitializeCoreAsync(TestContext context)
    {
        await base.InitializeCoreAsync(context);

        if (!_hostInitialized)
        {
            _sharedHostProject = await CreateBuildPublishAsync(onlyCreate: true);
            CopyTestAssets(_sharedHostProject);
            AddHostProjectSettings(_sharedHostProject);
            _hostInitialized = true;
        }
    }

    [Theory]
    [InlineData(BrowserKind.Chromium)]
    public async Task WebWorkerTemplate_CanInvokeMethods(BrowserKind browserKind)
    {
        await using var testRun = await SetupWorkerLibAndBuild(_sharedHostProject);

        using var aspNetProcess = _sharedHostProject.StartBuiltProjectAsync();
        Assert.False(
            aspNetProcess.Process.HasExited,
            ErrorMessages.GetFailedProcessMessageOrEmpty("Run built project", _sharedHostProject, aspNetProcess.Process));

        await aspNetProcess.AssertStatusCode("/", HttpStatusCode.OK, "text/html");
        await TestWebWorkerInteraction(browserKind, aspNetProcess.ListeningUri.AbsoluteUri + "webworker-test");
    }

    [Theory]
    [InlineData(BrowserKind.Chromium)]
    public Task WebWorkerTemplate_DefaultWorkerCanInvokeAppExport(BrowserKind browserKind)
        => TestAppExportAsync(browserKind, includeWorkerExports: true);

    [Theory]
    [InlineData(BrowserKind.Chromium)]
    public Task WebWorkerTemplate_DefaultWorkerCanInvokeAppExportWithoutLibraryExports(BrowserKind browserKind)
        => TestAppExportAsync(browserKind, includeWorkerExports: false);

    [Theory]
    [InlineData(BrowserKind.Chromium)]
    public Task WebWorkerTemplate_AppExportRespectsAssemblySelectionAfterPublish(BrowserKind browserKind)
        => TestAppExportAsync(browserKind, includeWorkerExports: true, publish: true);

    private async Task TestAppExportAsync(BrowserKind browserKind, bool includeWorkerExports, bool publish = false)
    {
        if (!BrowserManager.IsAvailable(browserKind))
        {
            EnsureBrowserAvailable(browserKind);
            return;
        }

        var hostExportsPath = Path.Combine(_sharedHostProject.TemplateOutputDir, "TestAppMethods.cs");
        File.Copy(Path.Combine(TestAssetsPath, "TestAppMethods.cs"), hostExportsPath);
        try
        {
            if (publish)
            {
                await using var publishedTestRun = await SetupWorkerLibAndPublish(_sharedHostProject);
                var (serveProcess, listeningUri) = _sharedHostProject.ServePublishedStandaloneApp(Output);
                using (serveProcess)
                {
                    await using var publishedBrowser = await BrowserManager.GetBrowserInstance(browserKind, BrowserContextInfo);
                    var defaultPage = await publishedBrowser.NewPageAsync();
                    await NavigateToWorkerTestAsync(defaultPage, listeningUri, clientRoute: "webworker-test");
                    await AssertAppExportAsync(defaultPage);
                    await defaultPage.CloseAsync();

                    var explicitPage = await publishedBrowser.NewPageAsync();
                    await NavigateToWorkerTestAsync(explicitPage, listeningUri, clientRoute: "webworker-test");
                    await explicitPage.ClickAsync("#btn-init-library");
                    await WaitForWorkerInit(explicitPage);
                    await explicitPage.ClickAsync("#btn-add");
                    await WaitForElementText(explicitPage, "#add-result", "8", timeout: 30000);
                    await explicitPage.ClickAsync("#btn-app-add");
                    await WaitForElementText(explicitPage, "#app-add-result", "Caught expected missing app method", timeout: 30000);
                }

                return;
            }

            await using var testRun = await SetupWorkerLibAndBuild(_sharedHostProject, includeWorkerExports);
            using var aspNetProcess = _sharedHostProject.StartBuiltProjectAsync();
            await aspNetProcess.AssertStatusCode("/", HttpStatusCode.OK, "text/html");

            await using var browser = await BrowserManager.GetBrowserInstance(browserKind, BrowserContextInfo);
            var page = await browser.NewPageAsync();
            await page.GotoAsync(aspNetProcess.ListeningUri.AbsoluteUri + "webworker-test", new() { WaitUntil = WaitUntilState.NetworkIdle });
            await AssertAppExportAsync(page);
        }
        finally
        {
            File.Delete(hostExportsPath);
        }
    }

    private async Task AssertAppExportAsync(IPage page)
    {
        await page.ClickAsync("#btn-init");
        await WaitForWorkerInit(page);

        await page.ClickAsync("#btn-app-add");
        await WaitForElementText(page, "#app-add-result", "8", timeout: 30000);
    }

    [Theory]
    [InlineData(BrowserKind.Chromium)]
    public async Task WebWorkerTemplate_HandlesErrors(BrowserKind browserKind)
    {
        await using var testRun = await SetupWorkerLibAndBuild(_sharedHostProject);

        using var aspNetProcess = _sharedHostProject.StartBuiltProjectAsync();
        Assert.False(
            aspNetProcess.Process.HasExited,
            ErrorMessages.GetFailedProcessMessageOrEmpty("Run built project", _sharedHostProject, aspNetProcess.Process));

        await aspNetProcess.AssertStatusCode("/", HttpStatusCode.OK, "text/html");
        await TestWebWorkerErrorHandling(browserKind, aspNetProcess.ListeningUri.AbsoluteUri + "webworker-test");
    }

    [Theory]
    [InlineData(BrowserKind.Chromium)]
    public async Task WebWorkerTemplate_CanDisposeWorker(BrowserKind browserKind)
    {
        await using var testRun = await SetupWorkerLibAndBuild(_sharedHostProject);

        using var aspNetProcess = _sharedHostProject.StartBuiltProjectAsync();
        Assert.False(
            aspNetProcess.Process.HasExited,
            ErrorMessages.GetFailedProcessMessageOrEmpty("Run built project", _sharedHostProject, aspNetProcess.Process));

        await aspNetProcess.AssertStatusCode("/", HttpStatusCode.OK, "text/html");
        await TestWebWorkerDisposal(browserKind, aspNetProcess.ListeningUri.AbsoluteUri + "webworker-test");
    }

    [Theory]
    [InlineData(BrowserKind.Chromium)]
    public async Task WebWorkerTemplate_CanInvokeMethodsAfterPublish(BrowserKind browserKind)
    {
        await using var testRun = await SetupWorkerLibAndPublish(_sharedHostProject);

        var (serveProcess, listeningUri) = _sharedHostProject.ServePublishedStandaloneApp(Output);
        using (serveProcess)
        {
            await TestWebWorkerInteraction(browserKind, listeningUri, clientRoute: "webworker-test");
            await TestWebWorkerErrorHandling(browserKind, listeningUri, clientRoute: "webworker-test");
        }
    }

    private async Task<WorkerLibTestRun> SetupWorkerLibAndPublish(Project hostProject)
    {
        var parentDir = Path.GetDirectoryName(hostProject.TemplateOutputDir);
        var workerLibDir = Path.Combine(parentDir, "WorkerLib");

        if (Directory.Exists(workerLibDir))
        {
            Directory.Delete(workerLibDir, recursive: true);
        }
        Directory.CreateDirectory(workerLibDir);

        await CreateWebWorkerLibrary(workerLibDir);
        await AddWorkerLibReferenceAsync(hostProject);
        await hostProject.RunDotNetPublishAsync(noRestore: false);

        LogBuildDiagnostics(hostProject, "publish");

        return new WorkerLibTestRun(workerLibDir, hostProject, Output);
    }

    private async Task<WorkerLibTestRun> SetupWorkerLibAndBuild(Project hostProject, bool includeWorkerExports = true)
    {
        var parentDir = Path.GetDirectoryName(hostProject.TemplateOutputDir);
        var workerLibDir = Path.Combine(parentDir, "WorkerLib");

        if (Directory.Exists(workerLibDir))
        {
            Directory.Delete(workerLibDir, recursive: true);
        }
        Directory.CreateDirectory(workerLibDir);

        await CreateWebWorkerLibrary(workerLibDir, includeWorkerExports);
        await AddWorkerLibReferenceAsync(hostProject);
        await hostProject.RunDotNetBuildAsync();

        LogBuildDiagnostics(hostProject, "build");

        return new WorkerLibTestRun(workerLibDir, hostProject, Output);
    }

    private sealed class WorkerLibTestRun(string workerLibDir, Project hostProject, ITestOutputHelper output) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            using var result = ProcessEx.Run(
                output,
                hostProject.TemplateOutputDir,
                DotNetMuxer.MuxerPathOrDefault(),
                "remove reference ../WorkerLib/WorkerLib.csproj",
                envVarToRemove: "MSBuildSDKsPath");
            await result.Exited;

            if (Directory.Exists(workerLibDir))
            {
                try { Directory.Delete(workerLibDir, recursive: true); }
                catch { /* Best effort cleanup */ }
            }
        }
    }

    private async Task CreateWebWorkerLibrary(string workerLibDir, bool includeWorkerExports = true)
    {
        var hiveArg = $"--debug:disable-sdk-templates --debug:custom-hive \"{TemplatePackageInstaller.CustomHivePath}\"";
        var args = $"new blazorwebworker {hiveArg} -n WorkerLib -o \"{workerLibDir}\"";

        using var result = ProcessEx.Run(
            Output,
            AppContext.BaseDirectory,
            DotNetMuxer.MuxerPathOrDefault(),
            args,
            envVarToRemove: "MSBuildSDKsPath");
        await result.Exited;
        Assert.True(result.ExitCode == 0, $"Failed to create blazorwebworker template: {result.Output}\n{result.Error}");

        if (includeWorkerExports)
        {
            CopyWorkerMethods(workerLibDir);
        }
        else
        {
            File.Delete(Path.Combine(workerLibDir, "WorkerMethods.cs"));
        }

        using var restoreResult= ProcessEx.Run(
            Output,
            workerLibDir,
            DotNetMuxer.MuxerPathOrDefault(),
            "restore",
            envVarToRemove: "MSBuildSDKsPath");
        await restoreResult.Exited;
        Assert.True(restoreResult.ExitCode == 0, $"Failed to restore blazorwebworker library: {restoreResult.Output}\n{restoreResult.Error}");
    }

    private static void AddHostProjectSettings(Project hostProject)
    {
        var csprojPath = Path.Combine(hostProject.TemplateOutputDir, $"{hostProject.ProjectName}.csproj");
        var content = File.ReadAllText(csprojPath);

        var settings = @"
  <PropertyGroup>
    <BlazorWebAssemblyLoadAllGlobalizationData>true</BlazorWebAssemblyLoadAllGlobalizationData>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
  </PropertyGroup>
  <ItemGroup>
    <SupportedPlatform Include=""browser"" />
  </ItemGroup>
";
        content = content.Replace("</Project>", settings + "</Project>");
        File.WriteAllText(csprojPath, content);
    }

    private async Task AddWorkerLibReferenceAsync(Project hostProject)
    {
        using var result = ProcessEx.Run(
            Output,
            hostProject.TemplateOutputDir,
            DotNetMuxer.MuxerPathOrDefault(),
            "add reference ../WorkerLib/WorkerLib.csproj",
            envVarToRemove: "MSBuildSDKsPath");
        await result.Exited;
        Assert.True(result.ExitCode == 0, $"Failed to add WorkerLib reference: {result.Output}\n{result.Error}");
    }

    private void CopyTestAssets(Project hostProject)
    {
        var testComponentSource = Path.Combine(TestAssetsPath, "WebWorkerTest.razor");
        var testComponentContent = File.ReadAllText(testComponentSource);

        var pagesDir = Path.Combine(hostProject.TemplateOutputDir, "Components", "Pages");
        if (!Directory.Exists(pagesDir))
        {
            pagesDir = Path.Combine(hostProject.TemplateOutputDir, "Pages");
        }
        File.WriteAllText(
            Path.Combine(pagesDir, "WebWorkerTest.razor"),
            testComponentContent);
    }

    private static void CopyWorkerMethods(string workerLibDir)
    {
        var workerMethodsSource = Path.Combine(TestAssetsPath, "TestWorkerMethods.cs");
        File.Copy(workerMethodsSource, Path.Combine(workerLibDir, "TestWorkerMethods.cs"), overwrite: true);
    }

    private void LogBuildDiagnostics(Project hostProject, string buildKind)
    {
        // Log the processed index.html to check if fingerprints resolved correctly.
        // The #[.{fingerprint}] placeholder should be replaced with an actual hash.
        // If it resolves to empty, the script tag will reference the unfingerprinted
        // 'blazor.webassembly.js' which returns 404 from the dev server.
        var objDirectory = Path.Combine(hostProject.TemplateOutputDir, "obj");
        var processedHtmlFiles = Array.Empty<string>();
        if (!Directory.Exists(objDirectory))
        {
            Output.WriteLine($"[Diagnostics:{buildKind}] WARNING: Build obj directory not found at {objDirectory}");
        }
        else
        {
            processedHtmlFiles = Directory.GetFiles(objDirectory, "*.html", SearchOption.AllDirectories);
        }

        Output.WriteLine($"[Diagnostics:{buildKind}] Processed HTML files found: {processedHtmlFiles.Length}");
        foreach (var htmlFile in processedHtmlFiles)
        {
            var scriptLines = File.ReadLines(htmlFile)
                .Where(l => l.Contains("blazor.webassembly", StringComparison.OrdinalIgnoreCase))
                .Select(l => l.Trim())
                .ToList();
            if (scriptLines.Count > 0)
            {
                Output.WriteLine($"[Diagnostics:{buildKind}] {htmlFile}");
                foreach (var line in scriptLines)
                {
                    Output.WriteLine($"[Diagnostics:{buildKind}]   {line}");
                }
            }
        }

        // Log endpoints manifest routes for blazor.webassembly to verify route registration.
        // Use TemplateBuildDir for build, TemplatePublishDir for publish to match actual output paths.
        var outputDir = buildKind == "publish" ? hostProject.TemplatePublishDir : hostProject.TemplateBuildDir;
        var endpointsManifest = Path.Combine(outputDir,
            $"{hostProject.ProjectName}.staticwebassets.endpoints.json");
        if (File.Exists(endpointsManifest))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(endpointsManifest));
                var endpoints = doc.RootElement.GetProperty("Endpoints");
                Output.WriteLine($"[Diagnostics:{buildKind}] Endpoints manifest blazor.webassembly routes:");
                foreach (var endpoint in endpoints.EnumerateArray())
                {
                    var route = endpoint.GetProperty("Route").GetString();
                    if (route?.Contains("blazor.webassembly", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        var assetFile = endpoint.GetProperty("AssetFile").GetString();
                        Output.WriteLine($"[Diagnostics:{buildKind}]   Route: {route} -> AssetFile: {assetFile}");
                    }
                }
            }
            catch (Exception ex)
            {
                Output.WriteLine($"[Diagnostics:{buildKind}] Failed to parse endpoints manifest: {ex}");
            }
        }
        else
        {
            Output.WriteLine($"[Diagnostics:{buildKind}] WARNING: Endpoints manifest not found at {endpointsManifest}");
        }

        // Log the original index.html to check the raw source state.
        var sourceHtml = Path.Combine(hostProject.TemplateOutputDir, "wwwroot", "index.html");
        if (File.Exists(sourceHtml))
        {
            var scriptLines = File.ReadLines(sourceHtml)
                .Where(l => l.Contains("blazor.webassembly", StringComparison.OrdinalIgnoreCase))
                .Select(l => l.Trim())
                .ToList();
            Output.WriteLine($"[Diagnostics:{buildKind}] Source wwwroot/index.html blazor.webassembly references:");
            foreach (var line in scriptLines)
            {
                Output.WriteLine($"[Diagnostics:{buildKind}]   {line}");
            }
        }
    }

    private async Task TestWebWorkerInteraction(BrowserKind browserKind, string baseUri, string clientRoute = null)
    {
        if (!BrowserManager.IsAvailable(browserKind))
        {
            EnsureBrowserAvailable(browserKind);
            return;
        }

        await using var browser = await BrowserManager.GetBrowserInstance(browserKind, BrowserContextInfo);
        var page = await browser.NewPageAsync();

        await NavigateToWorkerTestAsync(page, baseUri, clientRoute);

        await page.ClickAsync("#btn-init");
        await WaitForWorkerInit(page);

        await page.ClickAsync("#btn-add");
        await WaitForElementText(page, "#add-result", "8", timeout: 30000);

        await page.ClickAsync("#btn-echo");
        await WaitForElementText(page, "#echo-result", "Hello Worker", timeout: 30000);

        await page.ClickAsync("#btn-dispose");
        await WaitForElementText(page, "#dispose-status", "Disposed");

        await page.CloseAsync();
    }

    private static async Task NavigateToWorkerTestAsync(IPage page, string baseUri, string clientRoute)
    {
        await page.GotoAsync(baseUri, new() { WaitUntil = WaitUntilState.NetworkIdle });
        if (clientRoute != null)
        {
            // Static file servers (e.g., dotnet serve) don't support SPA fallback,
            // so use Blazor's client-side navigation instead of a full page navigation.
            await page.EvaluateAsync($"Blazor.navigateTo('{clientRoute}')");
        }
        await page.WaitForSelectorAsync("#webworker-test", new() { Timeout = 15000 });
    }

    private async Task TestWebWorkerErrorHandling(BrowserKind browserKind, string baseUri, string clientRoute = null)
    {
        if (!BrowserManager.IsAvailable(browserKind))
        {
            EnsureBrowserAvailable(browserKind);
            return;
        }

        await using var browser = await BrowserManager.GetBrowserInstance(browserKind, BrowserContextInfo);
        var page = await browser.NewPageAsync();

        await NavigateToWorkerTestAsync(page, baseUri, clientRoute);

        await page.ClickAsync("#btn-init");
        await WaitForWorkerInit(page);

        await page.ClickAsync("#btn-error");
        await WaitForElementText(page, "#error-result", "Caught expected error", timeout: 30000);

        await page.ClickAsync("#btn-missing");
        await WaitForElementText(
            page,
            "#missing-result",
            "Caught expected missing method",
            timeout: 30000);

        await page.ClickAsync("#btn-dispose");
        await WaitForElementText(page, "#dispose-status", "Disposed");

        await page.CloseAsync();
    }

    private async Task TestWebWorkerDisposal(BrowserKind browserKind, string baseUri)
    {
        if (!BrowserManager.IsAvailable(browserKind))
        {
            EnsureBrowserAvailable(browserKind);
            return;
        }

        await using var browser = await BrowserManager.GetBrowserInstance(browserKind, BrowserContextInfo);
        var page = await browser.NewPageAsync();

        await page.GotoAsync(baseUri);
        await page.WaitForSelectorAsync("#webworker-test", new() { Timeout = 15000 });

        await page.ClickAsync("#btn-init");
        await WaitForWorkerInit(page);

        await page.ClickAsync("#btn-dispose");
        await WaitForElementText(page, "#dispose-status", "Disposed");

        await page.CloseAsync();
    }

    private async Task WaitForElementText(IPage page, string selector, string expectedText, int timeout = 5000)
    {
        try
        {
            await page.WaitForFunctionAsync(
                $"() => document.querySelector('{selector}')?.textContent === '{expectedText}'",
                new PageWaitForFunctionOptions { Timeout = timeout });
        }
        catch (TimeoutException)
        {
            var actualText = await page.EvaluateAsync<string>($"document.querySelector('{selector}')?.textContent ?? 'element not found'");
            throw new TimeoutException($"Timeout waiting for '{selector}' to have text '{expectedText}'. Actual text: '{actualText}'");
        }
    }

    private async Task WaitForWorkerInit(IPage page, int timeout = 60000)
    {
        try
        {
            await page.WaitForFunctionAsync(
                """
                () => {
                    const status = document.querySelector('#init-status')?.textContent;
                    return status === 'Ready' || (status && status.startsWith('Error:'));
                }
                """,
                new PageWaitForFunctionOptions { Timeout = timeout });
        }
        catch (TimeoutException)
        {
            var actualStatus = await page.EvaluateAsync<string>("document.querySelector('#init-status')?.textContent ?? 'element not found'");
            throw new TimeoutException($"Worker initialization timed out after {timeout}ms. Init status: '{actualStatus}'");
        }

        var initStatus = await page.EvaluateAsync<string>("document.querySelector('#init-status')?.textContent");
        if (initStatus?.StartsWith("Error:", StringComparison.Ordinal) == true)
        {
            throw new InvalidOperationException($"Worker initialization failed: {initStatus}");
        }

        Output.WriteLine($"Worker initialized successfully. Status: {initStatus}");
    }
}
