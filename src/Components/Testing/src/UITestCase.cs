// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Reflection;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// The test method that a <see cref="UITest"/> runs, with its arguments for data-driven tests.
/// </summary>
/// <remarks>
/// Base classes use it to set up a test from the test's own attributes and arguments, for example to start the server
/// that a data row needs.
/// </remarks>
public sealed class UITestCase
{
    internal UITestCase(MethodInfo method, IReadOnlyList<object?> arguments)
    {
        Method = method;
        Arguments = arguments;
    }

    /// <summary>Gets the test method.</summary>
    public MethodInfo Method { get; }

    /// <summary>Gets the arguments of a data-driven test, in parameter order, or an empty list.</summary>
    public IReadOnlyList<object?> Arguments { get; }

    /// <summary>
    /// Gets the argument for the parameter named <paramref name="parameterName"/>.
    /// </summary>
    /// <typeparam name="T">The parameter's type.</typeparam>
    /// <param name="parameterName">The parameter's name.</param>
    /// <returns>The argument.</returns>
    public T GetArgument<T>(string parameterName)
    {
        ArgumentNullException.ThrowIfNull(parameterName);

        var parameter = Method.GetParameters().FirstOrDefault(parameter => parameter.Name == parameterName)
            ?? throw new InvalidOperationException($"Test '{DisplayName}' has no parameter named '{parameterName}'.");

        if (parameter.Position >= Arguments.Count)
        {
            throw new InvalidOperationException($"Test '{DisplayName}' has no argument for parameter '{parameterName}'.");
        }

        return Arguments[parameter.Position] is T argument
            ? argument
            : throw new InvalidOperationException(
                $"The argument for parameter '{parameterName}' of test '{DisplayName}' isn't a {typeof(T).Name}.");
    }

    private string DisplayName => $"{Method.DeclaringType?.Name}.{Method.Name}";
}
