// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

// Validates the tracing infrastructure.
[TestClass]
public partial class TracingTests : BrowserTest
{
    private AppInstance _server = null!;

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        _server = await StartAppAsync<App>();
    }

    [TestMethod]
    public async Task HomePage_WithTracing_DisplaysContent()
    {
        var context = await NewAppContextAsync(_server);

        var page = await context.NewPageAsync();
        await page.GotoAsync(_server.Url);

        await Expect(page).ToHaveTitleAsync("Home");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Hello, world!");
    }

    [TestMethod]
    public async Task Counter_WithTracing_IncrementsOnClick()
    {
        var context = await NewAppContextAsync(_server);
        var page = await context.NewPageAsync();

        await page.GotoAsync($"{_server.Url}/counter");

        var button = page.GetByRole(AriaRole.Button, new() { Name = "Click me" });
        await Expect(button).ToBeVisibleAsync();

        await page.Locator("button.btn-primary").First.WaitForInteractiveAsync();

        await button.ClickAsync();

        var countLocator = page.Locator("p[role='status']");
        await Expect(countLocator).ToHaveTextAsync("Current count: 1");
    }

    [TestMethod]
    public async Task NewAppContext_NavigatesRelativeToTheApp()
    {
        var context = await NewAppContextAsync(_server);

        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Hello, world!");
    }

    [TestMethod]
    public async Task NewContext_IsTraced()
    {
        if (string.Equals(Environment.GetEnvironmentVariable("PLAYWRIGHT_TRACE"), "off", StringComparison.OrdinalIgnoreCase))
        {
            Assert.Inconclusive("PLAYWRIGHT_TRACE=off turns tracing off.");
        }

        var context = await NewContextAsync();

        // Playwright rejects a second trace of the same context.
        var exception = await Assert.ThrowsExactlyAsync<PlaywrightException>(() => context.Tracing.StartAsync());
        Assert.Contains("already started", exception.Message);
    }

    [TestMethod]
    public async Task ArtifactDirectory_IsCreated_WhenTracingStarts()
    {
        var context = await NewAppContextAsync(_server);

        var expectedDir = GetArtifactDirectory();

        Assert.IsTrue(Directory.Exists(expectedDir),
            $"Expected artifact directory to exist at: {expectedDir}");

        var page = await context.NewPageAsync();
        await page.GotoAsync(_server.Url);
        await Expect(page.Locator("h1")).ToHaveTextAsync("Hello, world!");
    }

    [TestMethod]
    public async Task ServerStartupFailure_CapturesOutputArtifacts()
    {
        const string stdoutMarker = "Intentional startup failure stdout";
        const string stderrMarker = "Intentional startup failure stderr";
        var artifactRoot = GetArtifactDirectory();
        var existingFiles = Directory.Exists(artifactRoot)
            ? Directory.GetFiles(artifactRoot, "*", SearchOption.AllDirectories).ToHashSet()
            : [];

        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => StartAppAsync<App>(options => options.EnvironmentVariables["E2E_FAIL_ON_STARTUP"] = "1"));

        Assert.Contains("Intentional startup failure", exception.Message);

        var newFiles = Directory.GetFiles(artifactRoot, "*", SearchOption.AllDirectories)
            .Where(path => !existingFiles.Contains(path))
            .ToArray();
        Assert.HasCount(3, newFiles);
        Assert.IsTrue(newFiles.Any(path => path.EndsWith(".startup.log", StringComparison.Ordinal)));
        Assert.IsTrue(newFiles.Any(path =>
            path.EndsWith(".stdout.log", StringComparison.Ordinal) &&
            File.ReadAllText(path).Contains(stdoutMarker, StringComparison.Ordinal)));
        Assert.IsTrue(newFiles.Any(path =>
            path.EndsWith(".stderr.log", StringComparison.Ordinal) &&
            File.ReadAllText(path).Contains(stderrMarker, StringComparison.Ordinal)));
    }

    // The test's artifact directory: under E2E_ARTIFACTS_DIR, or else the build's E2EArtifactsPath, by the test class's
    // name without the assembly's name, and the test method's name.
    private string GetArtifactDirectory()
    {
        var root = Environment.GetEnvironmentVariable("E2E_ARTIFACTS_DIR") is { Length: > 0 } directory
            ? directory
            : Path.Combine(
                AppContext.BaseDirectory,
                typeof(TracingTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                    .Single(metadata => metadata.Key == "Microsoft.AspNetCore.Components.Testing.ArtifactsPath").Value!);
        var className = typeof(TracingTests).FullName![(typeof(TracingTests).Assembly.GetName().Name!.Length + 1)..];
        return Path.Combine(root, $"{className}.{TestContext.TestName}");
    }
}