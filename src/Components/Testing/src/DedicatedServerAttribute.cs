// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Gives the test a server of its own, which starts for the test and stops when it ends. Everything that the server does
/// belongs to the test, including what it does outside of the test's requests (see
/// <see cref="ServerStartOptions.Dedicated"/>).
/// </summary>
/// <example>
/// <code>
/// [TestMethod]
/// [DedicatedServer]
/// public async Task CleansUpWhenTheCircuitCloses() { ... }
/// </code>
/// </example>
public sealed class DedicatedServerAttribute : TestOptionAttribute
{
    /// <inheritdoc/>
    public override void Apply(TestOptions options, UITestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Server.Dedicated = true;
    }
}
