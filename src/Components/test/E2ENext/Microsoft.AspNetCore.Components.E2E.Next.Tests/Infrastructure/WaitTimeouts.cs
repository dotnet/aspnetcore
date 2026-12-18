// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

// The default timeout of every wait of the suite's infrastructure, for what the page or the app does: readiness,
// navigations, events, the browser console, the server log, and locks. It's the default of Components.Testing's waits
// too, and the timeout of Playwright's assertions in the suite (see TestRoot).
internal static class WaitTimeouts
{
    internal static readonly TimeSpan Default = TimeSpan.FromSeconds(15);
}
