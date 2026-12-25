// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace BlazorE2E.Scenarios.Media;

/// <summary>
/// The bytes of a media source, which the stream yields once a gate opens, so that a test can observe the component
/// while it loads.
/// </summary>
public sealed class GatedStream(byte[] content, Func<Task> waitForGate) : MemoryStream(content)
{
    private Task? gate;

    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        await (gate ??= waitForGate());
        return await base.ReadAsync(buffer, offset, count, cancellationToken);
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        await (gate ??= waitForGate());
        return await base.ReadAsync(buffer, cancellationToken);
    }
}

/// <summary>A media source whose bytes can't be read, as when the source fails.</summary>
public sealed class FailingStream : MemoryStream
{
    public const string Message = "The media source failed on purpose.";

    public override int Read(byte[] buffer, int offset, int count) => throw new IOException(Message);

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => throw new IOException(Message);

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        => throw new IOException(Message);
}
