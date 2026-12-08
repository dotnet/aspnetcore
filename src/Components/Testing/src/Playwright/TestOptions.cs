// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Reflection;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;

namespace Microsoft.AspNetCore.Components.Testing.Playwright;

/// <summary>
/// What a test needs from its app and its browser context, which it declares with <see cref="TestOptionAttribute"/>
/// attributes or sets in <see cref="ContextTest{TApp}.ConfigureAppAsync(TestOptions)"/>.
/// </summary>
/// <remarks>
/// Each distinct set of app options runs in its own app instance, which every test with the same options shares, unless
/// the test asks for an instance of its own (<see cref="ServerStartOptions.Dedicated"/>). A test never changes an app
/// that another test uses, so tests don't depend on the order they run in.
/// </remarks>
public sealed class TestOptions
{
    /// <summary>What the test needs from the app process.</summary>
    public ServerStartOptions App { get; } = new();

    /// <summary>How the test's pages start Blazor.</summary>
    public BlazorStartOptions BlazorStart { get; } = new();

    /// <inheritdoc/>
    public override string ToString()
        => string.Join(", ", new[] { App.ToString(), BlazorStart.ToString() }.Where(text => text.Length > 0));

    internal void Override(TestOptions other)
    {
        App.Override(other.App);
        BlazorStart.Override(other.BlazorStart);
    }

    internal IEnumerable<string> GetKeys() => App.GetKeys().Concat(BlazorStart.GetKeys());

    // The options that the attributes of the test's assembly, class and method declare. The class's options override the
    // assembly's, and the method's override the class's. One of them can't set the same option twice. A test without an
    // app leaves out the app options of the assembly, which are for the assembly's tests with an app.
    internal static TestOptions Resolve(Type testClass, UITestCase testCase, bool withAssemblyAppOptions = true)
    {
        var options = new TestOptions();
        var assemblyOptions = Collect(
            testClass.Assembly.GetCustomAttributes<TestOptionAttribute>(),
            testCase,
            $"Assembly '{testClass.Assembly.GetName().Name}'");
        if (withAssemblyAppOptions)
        {
            options.Override(assemblyOptions);
        }
        else
        {
            options.BlazorStart.Override(assemblyOptions.BlazorStart);
        }

        options.Override(Collect(testClass.GetCustomAttributes<TestOptionAttribute>(inherit: true), testCase, testClass.Name));
        options.Override(Collect(
            testCase.Method.GetCustomAttributes<TestOptionAttribute>(inherit: true),
            testCase,
            $"{testClass.Name}.{testCase.Method.Name}"));
        return options;
    }

    private static TestOptions Collect(IEnumerable<TestOptionAttribute> attributes, UITestCase testCase, string declaringMember)
    {
        var options = new TestOptions();
        foreach (var attribute in attributes)
        {
            var option = new TestOptions();
            attribute.Apply(option, testCase);
            if (option.GetKeys().Intersect(options.GetKeys()).FirstOrDefault() is { } key)
            {
                throw new InvalidOperationException($"{declaringMember} sets the {key} more than once.");
            }

            options.Override(option);
        }

        return options;
    }
}
