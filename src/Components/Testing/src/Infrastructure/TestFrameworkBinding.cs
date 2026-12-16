// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Linq;
using System.Reflection;

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

/// <summary>
/// Runs the lifecycle of a <see cref="UITest"/> for the test framework binding (see <see cref="ITestFrameworkBinding"/>).
/// The source generator calls it; tests don't use it.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class TestFrameworkBinding
{
    /// <summary>
    /// Initializes <paramref name="test"/> before the test method runs. Later calls for the same test do nothing.
    /// </summary>
    /// <param name="test">The test.</param>
    public static Task InitializeAsync(UITest test)
    {
        ArgumentNullException.ThrowIfNull(test);
        return test.RunInitializeAsync();
    }

    /// <summary>
    /// Checks and cleans up <paramref name="test"/> after the test method ran, including after an initialization that
    /// failed part way. Later calls for the same test, and calls for a test that didn't start initializing, do nothing.
    /// </summary>
    /// <param name="test">The test.</param>
    public static Task CleanupAsync(UITest test)
    {
        ArgumentNullException.ThrowIfNull(test);
        return test.RunCleanupAsync();
    }

    /// <summary>
    /// Gets the failure to report for a test whose result has <paramref name="testFailure"/>, when the test framework
    /// wrapped the failure of the checks that the test infrastructure runs after the test, such as for errors that the
    /// test didn't expect. The test's result then shows the checks' message alone.
    /// </summary>
    /// <param name="testFailure">The exception of the test's result.</param>
    /// <returns>The failure to report instead, or <see langword="null"/> to report <paramref name="testFailure"/>.</returns>
    public static Exception? GetFailureToReport(Exception testFailure)
    {
        ArgumentNullException.ThrowIfNull(testFailure);

        // The new exception has no stack trace: the infrastructure's own isn't part of the test's failure.
        return testFailure.InnerException is UnexpectedErrorsException { AfterTest: true } unexpectedErrors
            ? new UnexpectedErrorsException(unexpectedErrors.Message, afterTest: true)
            : null;
    }

    /// <summary>
    /// Finds the test method for a test framework that identifies it by name: the public instance method of
    /// <paramref name="testClass"/> named <paramref name="methodName"/> with an attribute of type
    /// <paramref name="testMethodAttribute"/>. The arguments choose between overloads.
    /// </summary>
    /// <param name="testClass">The test class.</param>
    /// <param name="methodName">The name of the test method.</param>
    /// <param name="arguments">The arguments of a data-driven test, or an empty list.</param>
    /// <param name="testMethodAttribute">The test framework's attribute for test methods.</param>
    /// <returns>The test method.</returns>
    public static MethodInfo FindTestMethod(Type testClass, string methodName, IReadOnlyList<object?> arguments, Type testMethodAttribute)
    {
        ArgumentNullException.ThrowIfNull(testClass);
        ArgumentNullException.ThrowIfNull(methodName);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(testMethodAttribute);

        var candidates = testClass
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(method => method.Name == methodName && method.IsDefined(testMethodAttribute, inherit: true))
            .ToArray();
        if (candidates.Length == 1)
        {
            return candidates[0];
        }

        var matches = candidates.Where(method => Accepts(method, arguments)).ToArray();
        return matches.Length == 1
            ? matches[0]
            : throw new InvalidOperationException(
                $"Could not find a single test method named '{methodName}' on '{testClass.Name}' that takes the test's {arguments.Count} arguments.");
    }

    // Whether the method can take the arguments, by count and type.
    private static bool Accepts(MethodInfo method, IReadOnlyList<object?> arguments)
    {
        var parameters = method.GetParameters();
        if (arguments.Count > parameters.Length)
        {
            return false;
        }

        for (var i = 0; i < parameters.Length; i++)
        {
            if (i >= arguments.Count)
            {
                if (!parameters[i].IsOptional)
                {
                    return false;
                }

                continue;
            }

            var type = parameters[i].ParameterType;
            if (arguments[i] is { } argument
                ? !type.IsInstanceOfType(argument)
                : type.IsValueType && Nullable.GetUnderlyingType(type) is null)
            {
                return false;
            }
        }

        return true;
    }
}
