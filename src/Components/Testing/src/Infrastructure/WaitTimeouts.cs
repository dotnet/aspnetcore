// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

// The default timeout of every wait of the library, for what the page or the app does: readiness, navigations, events,
// the browser console, the server log, and locks.
internal static class WaitTimeouts
{
    internal static readonly TimeSpan Default = TimeSpan.FromSeconds(15);
}
