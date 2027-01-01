// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Reflection;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// What a test needs from its server, which it declares with <see cref="TestOptionAttribute"/> attributes or sets in
/// <see cref="ContextTest{TApp}.ConfigureServerAsync(TestOptions)"/>.
/// </summary>
/// <remarks>
/// Each distinct set of server options runs in its own server, which every test with the same options shares, unless the
/// test asks for a server of its own (<see cref="ServerStartOptions.Dedicated"/>). A test never changes a server that
/// another test uses, so tests don't depend on the order they run in.
/// </remarks>
public sealed class TestOptions
{
    /// <summary>The options that the test's server starts with.</summary>
    public ServerStartOptions Server { get; } = new();

    /// <summary>
    /// Options for the test's own infrastructure, such as its base classes, by key.
    /// </summary>
    /// <remarks>
    /// Attributes that derive from <see cref="TestOptionAttribute"/> can set them, like the server options: a method's
    /// attribute replaces the value of a class's attribute with the same key, which replaces an assembly's. The test
    /// infrastructure doesn't read them; the test's base classes do, through <see cref="ContextTest{TApp}.Options"/>, for
    /// example to configure each browser context in <see cref="ContextTest.GetContextOptions"/>.
    /// </remarks>
    public IDictionary<string, object?> Properties { get; } = new SortedDictionary<string, object?>(StringComparer.Ordinal);

    /// <inheritdoc/>
    public override string ToString()
        => string.Join(", ", new[] { Server.ToString() }
            .Concat(Properties.Select(entry => $"{entry.Key}={entry.Value}"))
            .Where(text => text.Length > 0));

    internal void Override(TestOptions other)
    {
        Server.Override(other.Server);
        OverrideProperties(other);
    }

    private void OverrideProperties(TestOptions other)
    {
        foreach (var (key, value) in other.Properties)
        {
            Properties[key] = value;
        }
    }

    internal IEnumerable<string> GetKeys() => Server.GetKeys().Concat(Properties.Keys.Select(key => $"option '{key}'"));

    // The options that the attributes of the test's assembly, class and method declare. The class's options override the
    // assembly's, and the method's override the class's. One of them can't set the same option twice. A test without an
    // app leaves out the server options of the assembly, which are for the assembly's tests with an app.
    internal static TestOptions Resolve(Type testClass, UITestCase testCase, bool withAssemblyServerOptions = true)
    {
        var options = new TestOptions();
        var assemblyOptions = Collect(
            testClass.Assembly.GetCustomAttributes<TestOptionAttribute>(),
            testCase,
            $"Assembly '{testClass.Assembly.GetName().Name}'");
        if (withAssemblyServerOptions)
        {
            options.Override(assemblyOptions);
        }
        else
        {
            options.OverrideProperties(assemblyOptions);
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
