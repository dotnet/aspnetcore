// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

/// <summary>
/// Runs the lifecycle of a <see cref="UITest"/> for the test framework binding (see <see cref="ITestFrameworkBinding"/>).
/// The source generator calls it; tests don't use it.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class TestFrameworkBinding
{
    private static readonly ConditionalWeakTable<Exception, RecordedFailure> s_failures = new();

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
    /// Gets the failure to report for a test whose result has <paramref name="testFailure"/>: the exception in which the
    /// test framework wrapped what failed the test, with the framework's message about it. The test's result then shows
    /// the message of a failed check alone, such as of a Playwright assertion, also when the checks after the
    /// test failed it, and ends with what the test's base classes added to the message of a failed test (see
    /// <see cref="UITest"/>).
    /// </summary>
    /// <param name="testFailure">The exception of the test's result.</param>
    /// <returns>The failure to report instead, or <see langword="null"/> to report <paramref name="testFailure"/>.</returns>
    public static Exception? GetFailureToReport(Exception testFailure)
    {
        ArgumentNullException.ThrowIfNull(testFailure);

        if (testFailure.InnerException is not { } failure || !s_failures.TryGetValue(failure, out var recorded))
        {
            return null;
        }

        // The test framework wraps a failure of the cleanup in its message about the cleanup method, which isn't part of
        // a failed check.
        if (recorded.Source is FailureSource.Cleanup)
        {
            return recorded.IsCheck ? new ReportedTestFailureException(failure.Message, failure.StackTrace, failure) : null;
        }

        var reportsCheck = recorded.Source is FailureSource.TestMethod && recorded.IsCheck;
        if (!reportsCheck && recorded.MessageAdditions is null)
        {
            return null;
        }

        var message = reportsCheck ? failure.Message : testFailure.Message;
        if (recorded.MessageAdditions is { } additions)
        {
            message = message.TrimEnd() + Environment.NewLine + Environment.NewLine + additions;
        }

        return new ReportedTestFailureException(message, testFailure.StackTrace, failure);
    }

    // Records what the test infrastructure knows about an exception that failed a test, for GetFailureToReport: where it
    // came from, whether it's a failed check, and what the test's base classes add to the failure message.
    internal static void RecordFailure(Exception failure, FailureSource source, bool isCheck, string? failureMessageAdditions)
        => s_failures.AddOrUpdate(failure, new(source, isCheck, failureMessageAdditions));

    private sealed record RecordedFailure(FailureSource Source, bool IsCheck, string? MessageAdditions);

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

// The failure of a test as the test framework reports it: a message, and the stack of what failed the test, which is the
// inner exception.
internal sealed class ReportedTestFailureException(string message, string? stackTrace, Exception failure) : Exception(message, failure)
{
    public override string? StackTrace { get; } = stackTrace;
}

// The failure of a test whose method passed, from what the checks after the test reported (see UITest.ReportFailure).
// The infrastructure's own stack isn't part of it.
internal sealed class ChecksFailedException(string message) : Exception(message)
{
    public override string? StackTrace => null;
}

// Where an exception that failed a test came from.
internal enum FailureSource
{
    Initialization,
    TestMethod,
    Cleanup,
}
