// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.DotNet.OpenApi.Tests;
using Xunit.Abstractions;

namespace Microsoft.DotNet.OpenApi.Refresh.Tests;

public class OpenApiRefreshTests : OpenApiTestBase
{
    public OpenApiRefreshTests(ITestOutputHelper output) : base(output) { }

    [Fact]
    public async Task OpenApi_Refresh_Basic()
    {
        CreateBasicProject(withOpenApi: false);

        // Add <OpenApiReference/> to the project. Ignore initial filename.json content.
        var app = GetApplication();
        var run = app.Execute(new[] { "add", "url", FakeOpenApiUrl });

        AssertNoErrors(run);

        // File will grow after the refresh.
        var expectedJsonPath = Path.Combine(_tempDir.Root, "filename.json");
        await File.WriteAllTextAsync(expectedJsonPath, "trash");

        var firstWriteTime = File.GetLastWriteTime(expectedJsonPath);

        await Task.Delay(TimeSpan.FromSeconds(1));

        app = GetApplication();
        run = app.Execute(new[] { "refresh", FakeOpenApiUrl });

        AssertNoErrors(run);

        var secondWriteTime = File.GetLastWriteTime(expectedJsonPath);
        Assert.True(firstWriteTime < secondWriteTime, $"File wasn't updated! {firstWriteTime} {secondWriteTime}");
        Assert.Equal(Content, await File.ReadAllTextAsync(expectedJsonPath), ignoreLineEndingDifferences: true);
    }

    // Regression test for #35767 scenario.
    [Fact]
    public async Task OpenApi_Refresh_MuchShorterFile()
    {
        CreateBasicProject(withOpenApi: false);

        // Add <OpenApiReference/> to the project. Ignore initial filename.json content.
        var app = GetApplication();
        var run = app.Execute(new[] { "add", "url", FakeOpenApiUrl });

        AssertNoErrors(run);

        // File will shrink after the refresh.
        var expectedJsonPath = Path.Combine(_tempDir.Root, "filename.json");
        await File.WriteAllTextAsync(expectedJsonPath, PackageUrlContent);

        var firstWriteTime = File.GetLastWriteTime(expectedJsonPath);

        await Task.Delay(TimeSpan.FromSeconds(1));

        app = GetApplication();
        run = app.Execute(new[] { "refresh", FakeOpenApiUrl });

        AssertNoErrors(run);

        var secondWriteTime = File.GetLastWriteTime(expectedJsonPath);
        Assert.True(firstWriteTime < secondWriteTime, $"File wasn't updated! {firstWriteTime} {secondWriteTime}");
        Assert.Equal(Content, await File.ReadAllTextAsync(expectedJsonPath), ignoreLineEndingDifferences: true);
    }

    [Fact]
    public async Task OpenApi_Refresh_UnchangedFile()
    {
        CreateBasicProject(withOpenApi: false);

        // Add <OpenApiReference/> to the project and write the filename.json file.
        var app = GetApplication();
        var run = app.Execute(new[] { "add", "url", FakeOpenApiUrl });

        AssertNoErrors(run);

        var expectedJsonPath = Path.Combine(_tempDir.Root, "filename.json");
        var firstWriteTime = File.GetLastWriteTime(expectedJsonPath);

        await Task.Delay(TimeSpan.FromSeconds(1));

        app = GetApplication();
        run = app.Execute(new[] { "refresh", FakeOpenApiUrl });

        AssertNoErrors(run);

        var secondWriteTime = File.GetLastWriteTime(expectedJsonPath);
        Assert.Equal(firstWriteTime, secondWriteTime);
        Assert.Equal(Content, await File.ReadAllTextAsync(expectedJsonPath));
    }

    [Fact]
    public async Task OpenApi_Refresh_RejectsAbsoluteIncludeOutsideProject()
    {
        var project = CreateBasicProject(withOpenApi: false);
        var outsidePath = Path.Combine(Path.GetTempPath(), $"openapi-refresh-{Guid.NewGuid():N}.json");
        await AddOpenApiReferenceAsync(project.Project.Path, outsidePath, FakeOpenApiUrl);

        try
        {
            var app = GetApplication();
            var run = app.Execute(new[] { "refresh", FakeOpenApiUrl });

            Assert.Equal(1, run);
            Assert.False(File.Exists(outsidePath));
            Assert.Contains("must resolve to a file within the project directory", _error.ToString());
        }
        finally
        {
            File.Delete(outsidePath);
        }
    }

    [Fact]
    public async Task OpenApi_Refresh_RejectsParentRelativeIncludeOutsideProject()
    {
        var project = CreateBasicProject(withOpenApi: false);
        var outsideName = $"openapi-refresh-{Guid.NewGuid():N}.json";
        var outsidePath = Path.Combine(_tempDir.Root, "..", outsideName);
        await AddOpenApiReferenceAsync(project.Project.Path, $"../{outsideName}", FakeOpenApiUrl);

        try
        {
            var app = GetApplication();
            var run = app.Execute(new[] { "refresh", FakeOpenApiUrl });

            Assert.Equal(1, run);
            Assert.False(File.Exists(outsidePath));
            Assert.Contains("must resolve to a file within the project directory", _error.ToString());
        }
        finally
        {
            File.Delete(outsidePath);
        }
    }

    [Fact]
    public async Task OpenApi_Refresh_RejectsSymbolicLinkOutsideProject()
    {
        var project = CreateBasicProject(withOpenApi: false);
        var outsidePath = Path.Combine(Path.GetTempPath(), $"openapi-refresh-{Guid.NewGuid():N}.json");
        var linkPath = Path.Combine(_tempDir.Root, "openapi-link.json");

        await File.WriteAllTextAsync(outsidePath, "original");
        try
        {
            try
            {
                File.CreateSymbolicLink(linkPath, outsidePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                return;
            }

            await AddOpenApiReferenceAsync(project.Project.Path, "openapi-link.json", FakeOpenApiUrl);
            var app = GetApplication();
            var run = app.Execute(new[] { "refresh", FakeOpenApiUrl });

            Assert.Equal(1, run);
            Assert.Equal("original", await File.ReadAllTextAsync(outsidePath));
            Assert.Contains("must not resolve through a symbolic link", _error.ToString());
        }
        finally
        {
            File.Delete(outsidePath);
        }
    }

    [Fact]
    public async Task OpenApi_Refresh_AllowsAbsoluteIncludeInsideProject()
    {
        var project = CreateBasicProject(withOpenApi: false);
        var expectedJsonPath = Path.Combine(_tempDir.Root, "inside.json");
        await AddOpenApiReferenceAsync(project.Project.Path, expectedJsonPath, FakeOpenApiUrl);

        var app = GetApplication();
        var run = app.Execute(new[] { "refresh", FakeOpenApiUrl });

        AssertNoErrors(run);
        Assert.Equal(Content, await File.ReadAllTextAsync(expectedJsonPath), ignoreLineEndingDifferences: true);
    }

    private static async Task AddOpenApiReferenceAsync(string projectPath, string include, string sourceUrl)
    {
        var projectContent = await File.ReadAllTextAsync(projectPath);
        projectContent = projectContent.Replace(
            "<ItemGroup>",
            $"<ItemGroup>{Environment.NewLine}    <OpenApiReference Include=\"{include}\" SourceUrl=\"{sourceUrl}\" />");
        await File.WriteAllTextAsync(projectPath, projectContent);
    }
}
