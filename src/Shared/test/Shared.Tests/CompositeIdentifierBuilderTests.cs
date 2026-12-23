// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Internal;
using Microsoft.Extensions.Primitives;

namespace Microsoft.AspNetCore.Shared.Tests;

public class CompositeIdentifierBuilderTests
{
    [Fact]
    public void Add_PreservesAnUnpairedSurrogate()
    {
        var builder = new CompositeIdentifierBuilder(stackalloc char[32]);
        try
        {
            builder.Add("a", "\ud800");
            builder.Add("a", "\ufffd");

            var expectedRawValue = "\0\u0001a\u0001\u0001\ud800\u0001a\u0001\u0001\ufffd";
            var canonicalKey = builder.ToString();
            Assert.Equal("\u0001" + Convert.ToBase64String(MemoryMarshal.AsBytes(expectedRawValue.AsSpan(1))), canonicalKey);

            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            builder.GetSha256(digest);
            Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalKey)), digest.ToArray());
        }
        finally
        {
            builder.Dispose();
        }
    }

    [Fact]
    public void Add_DistinguishesMissingEmptyAndMultivaluedEntries()
    {
        var builder = new CompositeIdentifierBuilder(stackalloc char[128]);
        try
        {
            builder.Add("a", (string?)null);
            builder.Add("a", "");
            builder.Add("a", new StringValues(["", "\u00e9"]));
            builder.AddCount("c", 200);
            builder.Add("b", new byte[] { 0x00, 0xff });

            Assert.Equal(
                "\0" +
                "\u0001a\0" +
                "\u0001a\u0001\0" +
                "\u0001a\u0002\u0002\0\u0001\u00e9" +
                "\u0001c\u0004\u00c8\u0001" +
                "\u0001b\u0003\u0002\0\u00ff",
                builder.ToString());
        }
        finally
        {
            builder.Dispose();
        }
    }

    [Fact]
    public void GetSha256_BufferGrowthPreservesTheKey()
    {
        var small = new CompositeIdentifierBuilder(stackalloc char[8]);
        var large = new CompositeIdentifierBuilder(stackalloc char[512]);
        try
        {
            var value = new string('\u00e9', 300);
            small.Add("first", "value");
            small.Add("second", value);
            large.Add("first", "value");
            large.Add("second", value);

            Span<byte> smallDigest = stackalloc byte[SHA256.HashSizeInBytes];
            small.GetSha256(smallDigest);

            Assert.Equal(large.ToString(), small.ToString());
            Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(large.ToString())), smallDigest.ToArray());
        }
        finally
        {
            small.Dispose();
            large.Dispose();
        }
    }

    [Fact]
    public void Add_UsesStorageSafeLengthPrefixes()
    {
        var builder = new CompositeIdentifierBuilder(stackalloc char[512]);
        try
        {
            builder.Add("a", new string('x', 123));
            builder.Add("b", new string('y', 125));

            var key = builder.ToString();

            Assert.DoesNotContain("{", key);
            Assert.DoesNotContain("}", key);
            Assert.True(builder.WrittenSpan.IndexOf('\u0100') >= 0);
            Assert.True(builder.WrittenSpan.IndexOf('\u0101') >= 0);
        }
        finally
        {
            builder.Dispose();
        }
    }

    [Fact]
    public void Add_StringValuesBufferGrowthPreservesTheKey()
    {
        var small = new CompositeIdentifierBuilder(stackalloc char[24]);
        var large = new CompositeIdentifierBuilder(stackalloc char[512]);
        try
        {
            var values = new StringValues(["first", new string('x', 64), "last"]);
            small.Add("values", values);
            small.Add("after", "value");
            large.Add("values", values);
            large.Add("after", "value");

            Assert.Equal(large.ToString(), small.ToString());
        }
        finally
        {
            small.Dispose();
            large.Dispose();
        }
    }

    [Fact]
    public void AddUpperInvariant_PreservesFramingAndPerCharacterCasing()
    {
        var actual = new CompositeIdentifierBuilder(stackalloc char[256]);
        var expected = new CompositeIdentifierBuilder(stackalloc char[256]);
        try
        {
            actual.AddUpperInvariant("Path", new string('a', 300));
            expected.Add("Path", new string('A', 300));
            actual.AddUpperInvariant("Host", "a\u00e9\U00010428\ud800b");
            expected.Add("Host", "A\u00c9\U00010428\ud800B");

            Assert.Equal(expected.ToString(), actual.ToString());
        }
        finally
        {
            actual.Dispose();
            expected.Dispose();
        }
    }
}
