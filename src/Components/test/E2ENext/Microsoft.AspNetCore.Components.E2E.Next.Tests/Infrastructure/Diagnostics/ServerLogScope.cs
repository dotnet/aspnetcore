// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Which entries a <see cref="ServerLog"/> reads.
/// </summary>
public enum ServerLogScope
{
    /// <summary>
    /// The entries that the app logged while it handled the test's requests and circuits. Other tests and the app's
    /// background work can't affect them, so this is the scope to assert on. In an app instance that is dedicated to the
    /// test (<see cref="AppStartOptions.Dedicated"/>), it's everything that the app logged, including its background
    /// work and finalizers.
    /// </summary>
    Test,

    /// <summary>
    /// Every entry that the app logged since the test started, including its background work and, in an instance that
    /// tests share, what earlier tests left behind. Use it to investigate a failure. To assert on what the app logs outside
    /// of requests, give the test a dedicated instance (<see cref="AppStartOptions.Dedicated"/>).
    /// </summary>
    App,
}
