// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Testing.Playwright;

/// <summary>
/// Gives the test an app instance of its own, which starts for the test and stops when it ends. Everything that the app
/// logs belongs to the test, including what it logs outside of the test's requests, such as unobserved task exceptions
/// (see <see cref="Infrastructure.ServerStartOptions.Dedicated"/>).
/// </summary>
/// <example>
/// <code>
/// [TestMethod]
/// [DedicatedApp]
/// public async Task LeavesNoUnobservedTaskException() { ... }
/// </code>
/// </example>
public sealed class DedicatedAppAttribute : TestOptionAttribute
{
    /// <inheritdoc/>
    public override void Apply(TestOptions options, UITestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.App.Dedicated = true;
    }
}
