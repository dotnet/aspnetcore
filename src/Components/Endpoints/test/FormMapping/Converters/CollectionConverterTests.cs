// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using Microsoft.AspNetCore.Components.Endpoints.FormMapping;
using Microsoft.Extensions.Primitives;

namespace Microsoft.AspNetCore.Components.Endpoints.Tests.FormMapping;

public class CollectionConverterTests
{
    [Fact]
    public void TryRead_ArrayWithInputSelectMarkerAndNoValues_ReturnsEmptyArray()
    {
        var values = new Dictionary<FormKey, StringValues>
        {
            [new FormKey("items.__InputSelect".AsMemory())] = new StringValues("true")
        };
        var buffer = new char[64];
        var reader = new FormDataReader(values, CultureInfo.InvariantCulture, buffer.AsMemory())
        {
            ErrorHandler = (_, _, _) => { }
        };
        reader.PushPrefix("items");

        var converter = new CollectionConverter<
            string[],
            ArrayPoolBufferAdapter<string[], ArrayCollectionFactory<string>, string>,
            ArrayPoolBufferAdapter<string[], ArrayCollectionFactory<string>, string>.PooledBuffer,
            string>(new ParsableConverter<string>());

        var succeeded = converter.TryRead(ref reader, typeof(string[]), default, out var result, out var found);

        Assert.True(succeeded);
        Assert.True(found);
        Assert.NotNull(result);
        Assert.Empty(result);
    }

    [Fact]
    public void TryRead_ArrayWithoutInputSelectMarkerAndNoValues_ReturnsNotFound()
    {
        var values = new Dictionary<FormKey, StringValues>();
        var buffer = new char[64];
        var reader = new FormDataReader(values, CultureInfo.InvariantCulture, buffer.AsMemory())
        {
            ErrorHandler = (_, _, _) => { }
        };
        reader.PushPrefix("items");

        var converter = new CollectionConverter<string[], ArrayCollectionPolicy<string[]>, List<string>, string>(new StringConverter());

        var succeeded = converter.TryRead(ref reader, typeof(string[]), default, out var result, out var found);

        Assert.True(succeeded);
        Assert.False(found);
        Assert.Null(result);
    }
}
