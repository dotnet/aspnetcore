// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.CodeAnalysis;

namespace Microsoft.AspNetCore.Components.Testing.Generators;

internal static class DiagnosticDescriptors
{
    internal static readonly DiagnosticDescriptor MethodNotFound = new(
        "E2E001",
        "Service override method not found",
        "Method '{0}' with parameter '(IServiceCollection)' was not found on type '{1}'",
        "Microsoft.AspNetCore.Components.Testing",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor NonConstantMethodName = new(
        "E2E002",
        "Non-constant method name in ConfigureServices",
        "The method name argument to ConfigureServices must be a compile-time constant (string literal or nameof). The override will fall back to reflection at runtime.",
        "Microsoft.AspNetCore.Components.Testing",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor MethodMustBeStatic = new(
        "E2E003",
        "Service override method must be static",
        "Method '{0}' on type '{1}' must be static to be used as a service override",
        "Microsoft.AspNetCore.Components.Testing",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor ServiceOverrideCapturesState = new(
        "E2E004",
        "Service override captures state",
        "The service override captures {0}, but it runs in the app's process, which can't use the test's state. Use a static lambda or a static method.",
        "Microsoft.AspNetCore.Components.Testing",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    // E2E005 has a message for each reason why a test class doesn't run with the test infrastructure.
    internal static readonly DiagnosticDescriptor TestClassNotMarked = new(
        "E2E005",
        "Test class doesn't run with the test infrastructure",
        "'{0}' has test methods, but without [UITest] they don't run with the test infrastructure. Mark '{0}' with [UITest] and make it partial, or make it abstract.",
        "Microsoft.AspNetCore.Components.Testing",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor TestClassNotPartial = new(
        "E2E005",
        "Test class doesn't run with the test infrastructure",
        "'{0}' is marked with [UITest], so the test infrastructure generates its test framework binding into it, which needs '{1}' to be partial. Make '{1}' partial.",
        "Microsoft.AspNetCore.Components.Testing",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor ServerOptionWithoutApp = new(
        "E2E006",
        "Server option on a test without an app",
        "[{0}] configures the test's server, but '{1}' has no app that the test infrastructure starts. Derive from ContextTest<TApp> or PageTest<TApp>.",
        "Microsoft.AspNetCore.Components.Testing",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor TestOptionHasNoEffect = new(
        "E2E007",
        "Test option has no effect",
        "[{0}] has no effect on '{1}', because only ContextTest and PageTest apply the options that tests declare. Derive from one of them, or set the option in code.",
        "Microsoft.AspNetCore.Components.Testing",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor FromParameterNotFound = new(
        "E2E008",
        "Test option takes its value from a parameter that the test doesn't have",
        "[{0}] takes its value from parameter '{1}', but test method '{2}' has no parameter with that name",
        "Microsoft.AspNetCore.Components.Testing",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor TestOptionValueSource = new(
        "E2E009",
        "Test option needs either a value or FromParameter",
        "[{0}] needs either a value or FromParameter, but not both",
        "Microsoft.AspNetCore.Components.Testing",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor FromParameterTypeMismatch = new(
        "E2E010",
        "Test option takes its value from a parameter of the wrong type",
        "[{0}] needs a {1} value, but parameter '{2}' of test method '{3}' is a {4}",
        "Microsoft.AspNetCore.Components.Testing",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor GenericTestClass = new(
        "E2E011",
        "Test class is generic",
        "'{0}' has test methods, but the test framework can't create a generic class to run them. Make '{0}' abstract, and derive non-generic test classes from it.",
        "Microsoft.AspNetCore.Components.Testing",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor PlaywrightTestFrameworkReferenced = new(
        "E2E012",
        "Playwright's test base classes are referenced",
        "The project references {0}, whose base classes PlaywrightTest, BrowserTest, ContextTest and PageTest have the same names as those of Components.Testing. Remove the reference: Components.Testing's classes create the browser and its contexts themselves.",
        "Microsoft.AspNetCore.Components.Testing",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    internal static readonly DiagnosticDescriptor LifecycleMethodInBoundClass = new(
        "E2E013",
        "Test class has its own [TestInitialize] or [TestCleanup] method",
        "'{0}' has a [{1}] method, but the test infrastructure generates the [{1}] method of '{0}', and MSTest can't discover the project's tests when a class has two. {2}.",
        "Microsoft.AspNetCore.Components.Testing",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor TestInitializeInBaseClass = new(
        "E2E014",
        "[TestInitialize] method of a base class runs before the test starts",
        "'{0}' is a [TestInitialize] method of base class '{1}', which MSTest runs before the test infrastructure starts the test, so the test's server, browser context and page don't exist yet. {2}.",
        "Microsoft.AspNetCore.Components.Testing",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);
}
