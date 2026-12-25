// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Endpoints.Rendering;

internal sealed class CountingTextWriter : StringWriter
{
    public int WriteCount { get; private set; }

    public override Task WriteAsync(string value)
    {
        WriteCount++;
        return base.WriteAsync(value);
    }

    public override Task WriteAsync(ReadOnlyMemory<char> buffer, CancellationToken cancellationToken = default)
    {
        WriteCount++;
        return base.WriteAsync(buffer, cancellationToken);
    }
}
