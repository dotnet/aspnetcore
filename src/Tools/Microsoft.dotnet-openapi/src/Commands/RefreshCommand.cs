// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Build.Evaluation;
using Microsoft.DotNet.Openapi.Tools;
using Microsoft.Extensions.CommandLineUtils;
using Microsoft.Extensions.Tools.Internal;

namespace Microsoft.DotNet.OpenApi.Commands;

internal sealed class RefreshCommand : BaseCommand
{
    private const string CommandName = "refresh";

    private const string SourceURLArgName = "source-URL";

    public RefreshCommand(Application parent, IHttpClientWrapper httpClient) : base(parent, CommandName, httpClient)
    {
        _sourceFileArg = Argument(SourceURLArgName, "The OpenAPI reference to refresh.");
    }

    internal readonly CommandArgument _sourceFileArg;

    protected override async Task<int> ExecuteCoreAsync()
    {
        ArgumentException.ThrowIfNullOrEmpty(_sourceFileArg.Value);

        var projectFile = ResolveProjectFile(ProjectFileOption);
        var sourceFile = _sourceFileArg.Value;
        var destination = FindReferenceFromUrl(projectFile, sourceFile);
        destination = GetContainedDestination(projectFile, destination);
        await DownloadToFileAsync(sourceFile, destination, overwrite: true);

        return 0;
    }

    private static string GetContainedDestination(FileInfo projectFile, string referencePath)
    {
        var projectDirectory = Path.GetFullPath(projectFile.DirectoryName);
        var fullPath = Path.GetFullPath(referencePath, projectDirectory);

        if (!IsPathWithinDirectory(fullPath, projectDirectory))
        {
            throw new ArgumentException($"The OpenAPI reference '{referencePath}' must resolve to a file within the project directory '{projectDirectory}'.");
        }

        // Reject symbolic links that redirect the write outside the project directory.
        var currentPath = projectDirectory;
        var segments = Path.GetRelativePath(projectDirectory, fullPath)
            .Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);

        for (var i = 0; i < segments.Length; i++)
        {
            currentPath = Path.Combine(currentPath, segments[i]);
            FileSystemInfo pathInfo = i == segments.Length - 1
                ? new FileInfo(currentPath)
                : new DirectoryInfo(currentPath);

            if (pathInfo.LinkTarget is null)
            {
                continue;
            }

            FileSystemInfo? resolvedTarget;
            try
            {
                resolvedTarget = pathInfo.ResolveLinkTarget(returnFinalTarget: true);
            }
            catch (IOException)
            {
                resolvedTarget = null;
            }

            if (resolvedTarget is null || !IsPathWithinDirectory(Path.GetFullPath(resolvedTarget.FullName), projectDirectory))
            {
                throw new ArgumentException($"The OpenAPI reference '{referencePath}' must not resolve through a symbolic link outside the project directory '{projectDirectory}'.");
            }
        }

        return fullPath;
    }

    private static bool IsPathWithinDirectory(string path, string directory)
    {
        var relativePath = Path.GetRelativePath(directory, path);
        return relativePath != "." &&
            relativePath != ".." &&
            !relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
            !relativePath.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal) &&
            !Path.IsPathRooted(relativePath);
    }

    private static string FindReferenceFromUrl(FileInfo projectFile, string url)
    {
        var project = LoadProject(projectFile);
        var openApiReferenceItems = project.GetItems(OpenApiReference);

        foreach (ProjectItem item in openApiReferenceItems)
        {
            var attrUrl = item.GetMetadataValue(SourceUrlAttrName);
            if (string.Equals(attrUrl, url, StringComparison.Ordinal))
            {
                return item.EvaluatedInclude;
            }
        }

        throw new ArgumentException("There was no OpenAPI reference to refresh with the given URL.");
    }

    protected override bool ValidateArguments()
    {
        ArgumentException.ThrowIfNullOrEmpty(_sourceFileArg.Value);

        if (!IsUrl(_sourceFileArg.Value))
        {
            throw new ArgumentException("'dotnet openapi refresh' must be given a URL");
        }

        return true;
    }
}
