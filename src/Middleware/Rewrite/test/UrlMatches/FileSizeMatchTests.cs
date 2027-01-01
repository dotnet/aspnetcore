// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Rewrite.UrlMatches;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace Microsoft.AspNetCore.Rewrite.Tests.UrlMatches;

public class FileSizeMatchTests
{
    [Theory]
    [InlineData(true, 5, false, true)]
    [InlineData(true, 5, true, false)]
    [InlineData(true, 0, false, false)]
    [InlineData(true, 0, true, true)]
    [InlineData(false, 0, false, false)]
    [InlineData(false, 0, true, true)]
    public void FileSizeMatch_Evaluate_Negate(bool exists, long length, bool negate, bool expected)
    {
        var context = new RewriteContext
        {
            HttpContext = new DefaultHttpContext(),
            StaticFileProvider = new StubFileProvider(new StubFileInfo(exists, length)),
        };
        var match = new FileSizeMatch(negate);

        var result = match.Evaluate("file.txt", context);

        Assert.Equal(expected, result.Success);
    }

    private sealed class StubFileProvider : IFileProvider
    {
        private readonly IFileInfo _fileInfo;

        public StubFileProvider(IFileInfo fileInfo)
        {
            _fileInfo = fileInfo;
        }

        public IFileInfo GetFileInfo(string subpath) => _fileInfo;

        public IDirectoryContents GetDirectoryContents(string subpath) => throw new NotImplementedException();

        public IChangeToken Watch(string filter) => throw new NotImplementedException();
    }

    private sealed class StubFileInfo : IFileInfo
    {
        public StubFileInfo(bool exists, long length)
        {
            Exists = exists;
            Length = length;
        }

        public bool Exists { get; }

        public long Length { get; }

        public string PhysicalPath => null;

        public string Name => "file.txt";

        public DateTimeOffset LastModified => DateTimeOffset.MinValue;

        public bool IsDirectory => false;

        public Stream CreateReadStream() => throw new NotImplementedException();
    }
}
