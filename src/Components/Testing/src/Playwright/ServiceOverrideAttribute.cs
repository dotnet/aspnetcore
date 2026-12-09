// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Testing.Playwright;

/// <summary>
/// Overrides services of the test's app with a static method of the test assembly (see
/// <see cref="Infrastructure.ServerStartOptions.ConfigureServices(Type, string)"/>).
/// </summary>
/// <remarks>
/// The method has the signature <c>static void Method(IServiceCollection services)</c>, and runs in the app's process
/// after the app has registered its own services. Service overrides add up: the app applies those of the test assembly,
/// the test class, and the test method, then those of <see cref="ContextTest{TApp}.ConfigureAppAsync(TestOptions)"/>.
/// </remarks>
/// <example>
/// <code>
/// [ServiceOverride(typeof(TestServices), nameof(TestServices.UseTestCatalog))]
/// public partial class CatalogTests : PageTest&lt;App&gt;
/// {
///     [TestMethod]
///     [ServiceOverride(typeof(TestServices), nameof(TestServices.UseFailingPayments))]
///     public async Task ShowsAnErrorWhenThePaymentFails() { ... }
/// }
/// </code>
/// </example>
public sealed class ServiceOverrideAttribute : TestOptionAttribute
{
    /// <summary>Overrides the app's services with the static method <paramref name="methodName"/> of <paramref name="type"/>.</summary>
    /// <param name="type">The type that declares the method.</param>
    /// <param name="methodName">The name of the method.</param>
    public ServiceOverrideAttribute(Type type, string methodName)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(methodName);
        Type = type;
        MethodName = methodName;
    }

    /// <summary>The type that declares the method.</summary>
    public Type Type { get; }

    /// <summary>The name of the method.</summary>
    public string MethodName { get; }

    /// <inheritdoc/>
    public override void Apply(TestOptions options, UITestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (FromParameter is not null)
        {
            throw new InvalidOperationException(
                $"[ServiceOverride(typeof({Type.Name}), \"{MethodName}\")] can't take a value from a parameter.");
        }

        options.App.ConfigureServices(Type, MethodName);
    }
}
