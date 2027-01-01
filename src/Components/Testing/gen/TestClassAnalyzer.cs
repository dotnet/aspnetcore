// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Microsoft.AspNetCore.Components.Testing.Generators;

/// <summary>
/// Reports UI test classes whose declarations the test infrastructure ignores or rejects when the tests run.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
internal sealed class TestClassAnalyzer : DiagnosticAnalyzer
{
    private const string InitializeHint = "Override InitializeCoreAsync, and call base.InitializeCoreAsync() first";
    private const string CleanupHint = "Override CleanupCoreAsync, and call base.CleanupCoreAsync() last";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(
            DiagnosticDescriptors.TestClassNotMarked,
            DiagnosticDescriptors.TestClassNotPartial,
            DiagnosticDescriptors.GenericTestClass,
            DiagnosticDescriptors.PlaywrightTestFrameworkReferenced,
            DiagnosticDescriptors.ServerOptionWithoutApp,
            DiagnosticDescriptors.TestOptionHasNoEffect,
            DiagnosticDescriptors.FromParameterNotFound,
            DiagnosticDescriptors.TestOptionValueSource,
            DiagnosticDescriptors.FromParameterTypeMismatch,
            DiagnosticDescriptors.LifecycleMethodInBoundClass,
            DiagnosticDescriptors.TestInitializeInBaseClass);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static context =>
        {
            if (UITestClassModel.Create(context.Compilation) is { } classModel)
            {
                var testInitializeAttribute = context.Compilation.GetTypeByMetadataName("Microsoft.VisualStudio.TestTools.UnitTesting.TestInitializeAttribute");
                var testCleanupAttribute = context.Compilation.GetTypeByMetadataName("Microsoft.VisualStudio.TestTools.UnitTesting.TestCleanupAttribute");
                context.RegisterSymbolAction(
                    symbolContext => AnalyzeType(symbolContext, classModel, testInitializeAttribute, testCleanupAttribute),
                    SymbolKind.NamedType);
            }

            if (TestOptionTypes.Create(context.Compilation) is { } optionTypes)
            {
                context.RegisterSymbolAction(symbolContext => AnalyzeTestOptions(symbolContext, optionTypes), SymbolKind.NamedType);

                // Playwright's packages for MSTest (Microsoft.Playwright.MSTest, and .v4) have base classes with the same
                // names, which agents add out of habit.
                if (context.Compilation.ReferencedAssemblyNames.FirstOrDefault(assembly =>
                    assembly.Name.StartsWith("Microsoft.Playwright.MSTest", System.StringComparison.Ordinal)) is { } playwrightTestFramework)
                {
                    context.RegisterCompilationEndAction(endContext => endContext.ReportDiagnostic(Diagnostic.Create(
                        DiagnosticDescriptors.PlaywrightTestFrameworkReferenced, Location.None, playwrightTestFramework.Name)));
                }
            }
        });
    }

    private static void AnalyzeType(
        SymbolAnalysisContext context,
        UITestClassModel classModel,
        INamedTypeSymbol? testInitializeAttribute,
        INamedTypeSymbol? testCleanupAttribute)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.TypeKind != TypeKind.Class || !UITestClassModel.InheritsFrom(type, classModel.UITest))
        {
            return;
        }

        // The classes that the test framework runs get a generated binding if they're marked with [UITest] (see
        // UITestGenerator). Without it, MSTest doesn't discover them, or runs them without the test infrastructure.
        if (classModel.IsTestClass(type))
        {
            if (UITestClassModel.IsGeneric(type))
            {
                context.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.GenericTestClass, type.Locations[0], type.Name));
            }
            else if (classModel.NeedsBinding(type) || classModel.NeedsTestClassAttribute(type))
            {
                if (!classModel.IsMarked(type))
                {
                    context.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.TestClassNotMarked, type.Locations[0], type.Name));
                }
                else if (UITestClassModel.GetNonPartialType(type) is { } nonPartialType)
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        DiagnosticDescriptors.TestClassNotPartial, type.Locations[0], type.Name, nonPartialType.Name));
                }
            }
        }

        AnalyzeLifecycleMethods(context, type, classModel, testInitializeAttribute, testCleanupAttribute);
    }

    // The binding starts the test in its [TestInitialize] method, and checks and cleans it up in its [TestCleanup] method.
    // MSTest runs the [TestInitialize] methods of base classes first, and rejects a class that has two, so only the
    // classes that derive from the class with the binding can have their own.
    private static void AnalyzeLifecycleMethods(
        SymbolAnalysisContext context,
        INamedTypeSymbol type,
        UITestClassModel classModel,
        INamedTypeSymbol? testInitializeAttribute,
        INamedTypeSymbol? testCleanupAttribute)
    {
        // A test class that isn't bound is reported above, and its methods are checked once it's marked.
        if (classModel.HasBoundBaseClass(type) ||
            (classModel.IsTestClass(type) && (UITestClassModel.IsGeneric(type) || !classModel.IsBound(type))))
        {
            return;
        }

        var isBound = classModel.IsBound(type);
        foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
        {
            var isInitialize = HasAttribute(method, testInitializeAttribute);
            if (isBound && (isInitialize || HasAttribute(method, testCleanupAttribute)))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    DiagnosticDescriptors.LifecycleMethodInBoundClass,
                    method.Locations[0],
                    type.Name,
                    isInitialize ? "TestInitialize" : "TestCleanup",
                    isInitialize ? InitializeHint : CleanupHint));
            }
            else if (!isBound && isInitialize)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    DiagnosticDescriptors.TestInitializeInBaseClass, method.Locations[0], method.Name, type.Name, InitializeHint));
            }
        }
    }

    private static bool HasAttribute(IMethodSymbol method, INamedTypeSymbol? attributeType)
        => attributeType is not null &&
            method.GetAttributes().Any(attribute => UITestClassModel.InheritsFrom(attribute.AttributeClass, attributeType));

    // Reports the options that a test class or its methods declare which the test infrastructure ignores or rejects.
    private static void AnalyzeTestOptions(SymbolAnalysisContext context, TestOptionTypes types)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.TypeKind != TypeKind.Class || !UITestClassModel.InheritsFrom(type, types.UITest))
        {
            return;
        }

        var appliesOptions = UITestClassModel.InheritsFrom(type, types.ContextTest);
        var hasApp = UITestClassModel.InheritsFrom(type, types.ContextTestOfTApp);
        var attributes = type.GetAttributes().Concat(type.GetMembers().OfType<IMethodSymbol>().SelectMany(method => method.GetAttributes()));
        foreach (var attribute in attributes)
        {
            if (attribute.AttributeClass is not { } attributeClass ||
                !UITestClassModel.InheritsFrom(attributeClass, types.TestOptionAttribute) ||
                attribute.ApplicationSyntaxReference is not { } syntax)
            {
                continue;
            }

            var descriptor = !appliesOptions
                ? DiagnosticDescriptors.TestOptionHasNoEffect
                : !hasApp && types.ServerOptionAttributes.Contains(attributeClass, SymbolEqualityComparer.Default)
                    ? DiagnosticDescriptors.ServerOptionWithoutApp
                    : null;
            if (descriptor is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    descriptor,
                    Location.Create(syntax.SyntaxTree, syntax.Span),
                    GetAttributeName(attributeClass),
                    type.Name));
            }
        }

        if (appliesOptions)
        {
            AnalyzeParameterOptions(context, type, types);
        }
    }

    // Checks the options that take their value from a test method parameter (FromParameter) against the test methods that
    // they apply to: those of the method, the class with its base classes, and the assembly.
    private static void AnalyzeParameterOptions(SymbolAnalysisContext context, INamedTypeSymbol type, TestOptionTypes types)
    {
        var ownMethods = type.GetMembers().OfType<IMethodSymbol>().Where(method => method.MethodKind == MethodKind.Ordinary).ToArray();
        foreach (var method in ownMethods)
        {
            foreach (var attribute in GetOptionAttributes(method.GetAttributes(), types))
            {
                CheckValueSource(context, attribute, types);
                CheckParameter(context, attribute, method, reportAt: null, types);
            }
        }

        foreach (var attribute in GetOptionAttributes(type.GetAttributes(), types))
        {
            CheckValueSource(context, attribute, types);
        }

        if (types.TestMethodAttribute is not { } testMethodAttribute)
        {
            return;
        }

        // A class's options apply to the test methods that it inherits. The options that the class inherits, and the
        // assembly's, are reported at the class's own test methods, so each mismatch is reported once.
        var ownTestMethods = ownMethods.Where(method => IsTestMethod(method, testMethodAttribute)).ToArray();
        var allTestMethods = GetBaseTypes(type).Prepend(type)
            .SelectMany(current => current.GetMembers().OfType<IMethodSymbol>())
            .Where(method => IsTestMethod(method, testMethodAttribute))
            .ToArray();
        var inheritedAttributes = GetBaseTypes(type)
            .SelectMany(baseType => GetOptionAttributes(baseType.GetAttributes(), types))
            .Concat(GetOptionAttributes(context.Compilation.Assembly.GetAttributes(), types))
            .ToArray();

        foreach (var attribute in GetOptionAttributes(type.GetAttributes(), types))
        {
            foreach (var method in allTestMethods)
            {
                CheckParameter(context, attribute, method, reportAt: null, types);
            }
        }

        foreach (var method in ownTestMethods)
        {
            foreach (var attribute in inheritedAttributes)
            {
                CheckParameter(context, attribute, method, reportAt: method.Locations[0], types);
            }
        }
    }

    // A built-in option takes either the value in the attribute or FromParameter.
    private static void CheckValueSource(SymbolAnalysisContext context, AttributeData attribute, TestOptionTypes types)
    {
        if (attribute.AttributeClass is not { } attributeClass ||
            !types.ValueOptionAttributes.Contains(attributeClass, SymbolEqualityComparer.Default))
        {
            return;
        }

        var hasValue = attribute.ConstructorArguments.Length > 1;
        if (hasValue == (GetFromParameter(attribute) is not null) && attribute.ApplicationSyntaxReference is { } syntax)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.TestOptionValueSource,
                Location.Create(syntax.SyntaxTree, syntax.Span),
                GetAttributeName(attributeClass)));
        }
    }

    private static void CheckParameter(SymbolAnalysisContext context, AttributeData attribute, IMethodSymbol method, Location? reportAt, TestOptionTypes types)
    {
        if (GetFromParameter(attribute) is not { } parameterName)
        {
            return;
        }

        reportAt ??= GetFromParameterLocation(attribute);
        if (reportAt is null)
        {
            return;
        }

        var attributeName = GetAttributeName(attribute.AttributeClass!);
        var parameter = method.Parameters.FirstOrDefault(parameter => parameter.Name == parameterName);
        if (parameter is null)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.FromParameterNotFound, reportAt, attributeName, parameterName, method.Name));
        }
        else if (GetExpectedValueTypes(attribute.AttributeClass!, types) is { } expected &&
            !expected.Contains(parameter.Type.SpecialType))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.FromParameterTypeMismatch,
                reportAt,
                attributeName,
                string.Join(" or ", expected.Select(GetKeyword)),
                parameterName,
                method.Name,
                parameter.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
        }
    }

    // The values that the built-in options can use; null if any value works.
    private static SpecialType[]? GetExpectedValueTypes(INamedTypeSymbol attributeClass, TestOptionTypes types)
        => SymbolEqualityComparer.Default.Equals(attributeClass, types.AppContextSwitchAttribute)
            ? [SpecialType.System_Boolean]
            : null;

    private static string GetKeyword(SpecialType type) => type switch
    {
        SpecialType.System_Boolean => "bool",
        _ => "string",
    };

    private static IEnumerable<AttributeData> GetOptionAttributes(ImmutableArray<AttributeData> attributes, TestOptionTypes types)
        => attributes.Where(attribute => UITestClassModel.InheritsFrom(attribute.AttributeClass, types.TestOptionAttribute));

    private static string? GetFromParameter(AttributeData attribute)
        => attribute.NamedArguments.FirstOrDefault(argument => argument.Key == "FromParameter").Value.Value as string;

    private static Location? GetFromParameterLocation(AttributeData attribute)
    {
        if (attribute.ApplicationSyntaxReference?.GetSyntax() is not AttributeSyntax syntax)
        {
            return null;
        }

        var argument = syntax.ArgumentList?.Arguments.FirstOrDefault(argument => argument.NameEquals?.Name.Identifier.Text == "FromParameter");
        return (argument ?? (SyntaxNode)syntax).GetLocation();
    }

    private static IEnumerable<INamedTypeSymbol> GetBaseTypes(INamedTypeSymbol type)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            yield return current;
        }
    }

    private static bool IsTestMethod(IMethodSymbol method, INamedTypeSymbol testMethodAttribute)
        => method.GetAttributes().Any(attribute => UITestClassModel.InheritsFrom(attribute.AttributeClass, testMethodAttribute));

    private static string GetAttributeName(INamedTypeSymbol attributeClass)
        => attributeClass.Name.EndsWith("Attribute", System.StringComparison.Ordinal)
            ? attributeClass.Name.Substring(0, attributeClass.Name.Length - "Attribute".Length)
            : attributeClass.Name;

    // The library's types that the option checks need. Null if the compilation doesn't reference the library.
    private sealed class TestOptionTypes
    {
        private const string TestingNamespace = "Microsoft.AspNetCore.Components.Testing.";

        private TestOptionTypes(Compilation compilation, INamedTypeSymbol uiTest, INamedTypeSymbol contextTest,
            INamedTypeSymbol contextTestOfTApp, INamedTypeSymbol testOptionAttribute)
        {
            UITest = uiTest;
            ContextTest = contextTest;
            ContextTestOfTApp = contextTestOfTApp;
            TestOptionAttribute = testOptionAttribute;
            AppContextSwitchAttribute = Get(compilation, "AppContextSwitchAttribute");
            ServerOptionAttributes = GetAll(compilation, "ServerConfigurationAttribute", "AppContextSwitchAttribute", "ServerEnvironmentAttribute", "DedicatedServerAttribute");
            ValueOptionAttributes = GetAll(compilation, "ServerConfigurationAttribute", "AppContextSwitchAttribute");
            TestMethodAttribute = compilation.GetTypeByMetadataName("Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute");
        }

        public INamedTypeSymbol UITest { get; }

        public INamedTypeSymbol ContextTest { get; }

        public INamedTypeSymbol ContextTestOfTApp { get; }

        public INamedTypeSymbol TestOptionAttribute { get; }

        public INamedTypeSymbol? AppContextSwitchAttribute { get; }

        // The options for the server that the library declares. Options that tests declare apply code, which can set any
        // option, so the test infrastructure checks them when the test runs.
        public ImmutableArray<INamedTypeSymbol> ServerOptionAttributes { get; }

        // The library's options that take either a value in the attribute or FromParameter.
        public ImmutableArray<INamedTypeSymbol> ValueOptionAttributes { get; }

        // Null if the compilation doesn't reference MSTest.
        public INamedTypeSymbol? TestMethodAttribute { get; }

        public static TestOptionTypes? Create(Compilation compilation)
            => Get(compilation, "UITest") is { } uiTest &&
                Get(compilation, "ContextTest") is { } contextTest &&
                Get(compilation, "ContextTest`1") is { } contextTestOfTApp &&
                Get(compilation, "TestOptionAttribute") is { } testOptionAttribute
                    ? new TestOptionTypes(compilation, uiTest, contextTest, contextTestOfTApp, testOptionAttribute)
                    : null;

        private static INamedTypeSymbol? Get(Compilation compilation, string name)
            => compilation.GetTypeByMetadataName(TestingNamespace + name);

        private static ImmutableArray<INamedTypeSymbol> GetAll(Compilation compilation, params string[] names)
            => names.Select(name => Get(compilation, name)).OfType<INamedTypeSymbol>().ToImmutableArray();
    }
}
