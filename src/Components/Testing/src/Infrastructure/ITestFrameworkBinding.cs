// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Reflection;

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

/// <summary>
/// Connects a <see cref="UITest"/> to the test framework that runs it. The source generator implements it in each test
/// class, with the test framework's own APIs; tests don't use it.
/// </summary>
/// <remarks>
/// A binding calls <see cref="TestFrameworkBinding.InitializeAsync(UITest)"/> before each test and
/// <see cref="TestFrameworkBinding.CleanupAsync(UITest)"/> after it, then disposes the test through
/// <see cref="IAsyncDisposable"/> once the test's outcome is final.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface ITestFrameworkBinding
{
    /// <summary>Gets the test method that runs.</summary>
    MethodInfo TestMethod { get; }

    /// <summary>Gets the arguments of a data-driven test, in parameter order, or an empty list.</summary>
    IReadOnlyList<object?> TestArguments { get; }

    /// <summary>Gets the name that the test framework shows for the test, including the arguments of a data-driven test.</summary>
    string TestDisplayName { get; }

    /// <summary>Gets which attempt of the test runs, from 1, when the test framework retries failed tests.</summary>
    int TestAttempt { get; }

    /// <summary>Gets the outcome of the test method, which is final once the method has run.</summary>
    TestOutcome Outcome { get; }

    /// <summary>
    /// Gets the exception that failed the test's initialization or the test method, once the method has run, if any.
    /// </summary>
    Exception? TestException { get; }

    /// <summary>Gets the token that the test framework cancels when the test times out or the run stops.</summary>
    CancellationToken TestCancellation { get; }

    /// <summary>Gets the writer for the test's output.</summary>
    TextWriter Output { get; }

    /// <summary>Attaches a file, such as a trace of a failed test, to the test's result.</summary>
    /// <param name="path">The file's absolute path.</param>
    void AddResultFile(string path);

    /// <summary>
    /// Gets whether <paramref name="exception"/> is a failed assertion of the test framework, whose message says what
    /// failed, so the test's result reports the message alone.
    /// </summary>
    /// <param name="exception">The exception that failed the test or its cleanup.</param>
    /// <returns><see langword="true"/> if the exception is a failed assertion.</returns>
    bool IsAssertionFailure(Exception exception);
}

/// <summary>The outcome of a test method, as far as the test framework knows it.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public enum TestOutcome
{
    /// <summary>The test method hasn't finished.</summary>
    NotCompleted,

    /// <summary>The test method passed.</summary>
    Passed,

    /// <summary>The test method failed.</summary>
    Failed,

    /// <summary>The test method was skipped, or its result is inconclusive.</summary>
    Skipped,
}
