// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Rewrite;
using Microsoft.AspNetCore.Rewrite.UrlMatches;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.FileProviders.Physical;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace Microsoft.AspNetCore.Rewrite.Tests;

public class IsDirectoryMatchTests
{
    [Theory]
    [InlineData("/existing-dir", false, true)]
    [InlineData("/existing-dir", true, false)]
    [InlineData("/existing-dir/", false, true)]
    [InlineData("/existing-dir/", true, false)]
    [InlineData("/existing-file.txt", false, false)]
    [InlineData("/existing-file.txt", true, true)]
    [InlineData("/missing", false, false)]
    [InlineData("/missing", true, true)]
    public void Evaluate_PhysicalFileProvider(string pattern, bool negate, bool expected)
    {
        var root = Path.Combine(Path.GetTempPath(), "IsDirectoryMatchTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "existing-dir"));
        File.WriteAllText(Path.Combine(root, "existing-file.txt"), "test");

        try
        {
            var context = new RewriteContext
            {
                HttpContext = new DefaultHttpContext(),
                StaticFileProvider = new PhysicalFileProvider(root),
            };

            var result = new IsDirectoryMatch(negate).Evaluate(pattern, context);

            Assert.Equal(expected, result.Success);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Evaluate_FallsBackToGetFileInfo(bool negate, bool expected)
    {
        var context = new RewriteContext
        {
            HttpContext = new DefaultHttpContext(),
            StaticFileProvider = new GetFileInfoOnlyFileProvider(),
        };

        var result = new IsDirectoryMatch(negate).Evaluate("/directory", context);

        Assert.Equal(expected, result.Success);
    }

    private sealed class GetFileInfoOnlyFileProvider : IFileProvider
    {
        public IDirectoryContents GetDirectoryContents(string subpath) => NotFoundDirectoryContents.Singleton;

        public IFileInfo GetFileInfo(string subpath) => new DirectoryFileInfo();

        public IChangeToken Watch(string filter) => NullChangeToken.Singleton;
    }

    private sealed class DirectoryFileInfo : IFileInfo
    {
        public bool Exists => true;

        public bool IsDirectory => true;

        public DateTimeOffset LastModified => DateTimeOffset.UtcNow;

        public long Length => 0;

        public string Name => "directory";

        public string? PhysicalPath => null;

        public Stream CreateReadStream() => throw new NotSupportedException();
    }
}
