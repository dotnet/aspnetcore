// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Reflection;
using Microsoft.AspNetCore.Components.Testing;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Expects errors in the browser console and in the server log, so that they don't fail the test.
/// </summary>
/// <remarks>
/// <para>
/// A test fails if the browser logs an error that the test doesn't expect (see <see cref="BrowserConsole"/>),
/// or if an app that the test started logs an error for the test's requests that the test doesn't expect (see
/// <see cref="ServerLog"/>). Blazor reports unhandled exceptions in both places, depending on where the
/// component runs. Apply this attribute to a test method, a test class, or the test assembly to expect errors that
/// contain a text, or, without a text, any error.
/// </para>
/// <para>
/// The attribute doesn't require the errors to happen. To check that an action causes an error, wait for it with
/// <see cref="BrowserConsole.WaitForErrorAsync(string, TimeSpan?)"/> or
/// <see cref="ServerLog.WaitForErrorAsync(string, TimeSpan?)"/>, which also expect it.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// [assembly: AllowErrors("Failed to load resource: the server responded with a status of 404")]
///
/// [AllowErrors("InvalidTimeZoneException")] // The scenarios throw these on purpose.
/// public partial class ErrorBoundaryTest : ScenarioTest { ... }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class AllowErrorsAttribute : Attribute
{
    /// <summary>Expects any error, which turns off the checks for unexpected errors.</summary>
    public AllowErrorsAttribute()
    {
    }

    /// <summary>Expects errors that contain <paramref name="text"/>.</summary>
    /// <param name="text">The text to find in the error.</param>
    public AllowErrorsAttribute(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Text = text;
    }

    /// <summary>Gets the text to find in the errors, or <see langword="null"/> to expect any error.</summary>
    public string? Text { get; }

    // The attributes of a test: of its assembly, its class, and its method.
    internal static IEnumerable<AllowErrorsAttribute> GetAll(Type testClass, MethodInfo testMethod)
        => testClass.Assembly.GetCustomAttributes<AllowErrorsAttribute>()
            .Concat(testClass.GetCustomAttributes<AllowErrorsAttribute>(inherit: true))
            .Concat(testMethod.GetCustomAttributes<AllowErrorsAttribute>(inherit: true));
}
