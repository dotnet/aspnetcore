// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// What a test needs from its server, which it sets in <see cref="ContextTest{TApp}.ConfigureServerAsync(TestOptions)"/>.
/// </summary>
/// <remarks>
/// Each distinct set of server options runs in its own server, which every test with the same options shares, unless the
/// test asks for a server of its own (<see cref="ServerStartOptions.Dedicated"/>).
/// </remarks>
public sealed class TestOptions
{
    /// <summary>The options that the test's server starts with.</summary>
    public ServerStartOptions Server { get; } = new();
}
