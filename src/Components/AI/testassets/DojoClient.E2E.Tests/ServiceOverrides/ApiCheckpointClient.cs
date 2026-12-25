// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;

namespace DojoClient.E2E.Tests.ServiceOverrides;

// Releases the checkpoints at which RecordedChatClient holds the recorded responses inside the API process.
//
// The browser never talks to the API directly: DojoClient calls it server to server, and its calls
// carry the test's session. So each checkpoint is a lock that the test holds on the API's code,
// which the test gets with GetRemoteLock.
internal sealed class ApiCheckpointClient
{
    private readonly Func<string, RemoteLock> _getLock;

    public ApiCheckpointClient(Func<string, RemoteLock> getLock)
    {
        ArgumentNullException.ThrowIfNull(getLock);
        _getLock = getLock;
    }

    public Task ReleaseAsync(string lastUserMessage, string frameName)
        => _getLock(RecordedChatClient.GetLockName(lastUserMessage, frameName)).ReleaseAsync();
}
