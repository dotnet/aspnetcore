// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Testing;

// The default timeout of the library's waits for what the page or the app does, such as reaching a lock.
internal static class WaitTimeouts
{
    internal static readonly TimeSpan Default = TimeSpan.FromSeconds(15);
}
