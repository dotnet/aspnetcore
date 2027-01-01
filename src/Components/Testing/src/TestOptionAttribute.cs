// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Declares an option that a test needs from its server (see <see cref="TestOptions"/>).
/// <see cref="ContextTest{TApp}"/> and <see cref="PageTest{TApp}"/> start the test's server with the options that the
/// test declares.
/// </summary>
/// <remarks>
/// <para>
/// Apply the attribute to a test method, to a test class to apply it to every test in the class, or to the test assembly
/// to apply it to every test. Tests without an app ignore the assembly's options for a server. Method attributes override
/// class attributes with the same key, which override assembly attributes. An assembly, a class, or a method can't set the
/// same option twice. <see cref="ContextTest{TApp}.ConfigureServerAsync(TestOptions)"/> runs after the attributes.
/// </para>
/// <para>
/// For data-driven tests, an option can take its value from a test argument (<see cref="FromParameter"/>), so each data
/// row runs with the options that it needs.
/// </para>
/// <para>
/// Derive from this class to declare an option of your own: one that combines others, such as a feature flag of the app,
/// or one that is code, such as test services for the app (see
/// <see cref="ServerStartOptions.ConfigureServices(Action{Microsoft.Extensions.DependencyInjection.IServiceCollection})"/>).
/// Name it after what the test gets, so tests read as what they need, and a library can ship it for its users.
/// </para>
/// </remarks>
/// <example>
/// A fake payment gateway for every test of the assembly, and a failing one for one test:
/// <code>
/// [assembly: FakePayments]
///
/// public sealed class FakePaymentsAttribute : TestOptionAttribute
/// {
///     public override void Apply(TestOptions options, UITestCase testCase)
///         => options.Server.ConfigureServices(static services => services.AddSingleton&lt;IPaymentGateway, FakePaymentGateway&gt;());
/// }
///
/// public sealed class FailingPaymentsAttribute : TestOptionAttribute
/// {
///     public override void Apply(TestOptions options, UITestCase testCase)
///         => options.Server.ConfigureServices(static services => services.AddSingleton&lt;IPaymentGateway, FailingPaymentGateway&gt;());
/// }
///
/// [UITest]
/// public partial class CheckoutTests : PageTest&lt;App&gt;
/// {
///     [TestMethod]
///     [FailingPayments]
///     public async Task ShowsAnErrorWhenThePaymentFails() { ... }
/// }
/// </code>
/// The app applies the services of the method's attributes after those of the assembly's, so the failing gateway
/// replaces the fake one.
/// </example>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public abstract class TestOptionAttribute : Attribute
{
    /// <summary>
    /// The name of the test method parameter whose argument is the option's value. Use it instead of a value in the
    /// attribute. On a test class or assembly, every test method that it applies to needs the parameter.
    /// </summary>
    public string? FromParameter { get; set; }

    /// <summary>
    /// Adds the option to <paramref name="options"/>.
    /// </summary>
    /// <param name="options">The options to add to.</param>
    /// <param name="testCase">The running test, with its arguments.</param>
    public abstract void Apply(TestOptions options, UITestCase testCase);

    /// <summary>
    /// Gets the option's value: <paramref name="value"/>, or the argument that <see cref="FromParameter"/> names.
    /// </summary>
    /// <param name="value">The value in the attribute, or <see langword="null"/> if the attribute has none.</param>
    /// <param name="testCase">The running test, with its arguments.</param>
    /// <param name="description">The attribute, as the test's code shows it, for error messages.</param>
    /// <returns>The option's value.</returns>
    protected object GetValue(object? value, UITestCase testCase, string description)
    {
        ArgumentNullException.ThrowIfNull(testCase);

        return (value, FromParameter) switch
        {
            ({ } fixedValue, null) => fixedValue,
            (null, { } parameterName) => testCase.GetArgument<object>(parameterName),
            _ => throw new InvalidOperationException($"{description} needs either a value or {nameof(FromParameter)}, but not both."),
        };
    }
}
