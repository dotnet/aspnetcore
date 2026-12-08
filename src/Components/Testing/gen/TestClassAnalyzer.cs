// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Microsoft.AspNetCore.Components.Testing.Generators;

/// <summary>
/// Reports UI test classes whose declarations the test infrastructure ignores or rejects when the tests run.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
internal sealed class TestClassAnalyzer : DiagnosticAnalyzer
{
    private const string PlaywrightNamespace = "Microsoft.AspNetCore.Components.Testing.Playwright.";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(
            DiagnosticDescriptors.TestClassNotAnnotated,
            DiagnosticDescriptors.AppOptionWithoutApp,
            DiagnosticDescriptors.TestOptionHasNoEffect);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static context =>
        {
            if (KnownTypes.Create(context.Compilation) is { } types)
            {
                context.RegisterSymbolAction(symbolContext => AnalyzeType(symbolContext, types), SymbolKind.NamedType);
            }
        });
    }

    private static void AnalyzeType(SymbolAnalysisContext context, KnownTypes types)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.TypeKind != TypeKind.Class || !InheritsFrom(type, types.UITest))
        {
            return;
        }

        if (!type.IsAbstract &&
            types.TestMethodAttribute is { } testMethodAttribute &&
            !type.GetAttributes().Any(attribute => SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, types.UITestAttribute)) &&
            HasTestMethods(type, testMethodAttribute))
        {
            context.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.TestClassNotAnnotated, type.Locations[0], type.Name));
        }

        var appliesOptions = InheritsFrom(type, types.ContextTest);
        var hasApp = InheritsFrom(type, types.ContextTestOfTApp);
        var attributes = type.GetAttributes().Concat(type.GetMembers().OfType<IMethodSymbol>().SelectMany(method => method.GetAttributes()));
        foreach (var attribute in attributes)
        {
            if (attribute.AttributeClass is not { } attributeClass ||
                !InheritsFrom(attributeClass, types.TestOptionAttribute) ||
                attribute.ApplicationSyntaxReference is not { } syntax)
            {
                continue;
            }

            var descriptor = !appliesOptions
                ? DiagnosticDescriptors.TestOptionHasNoEffect
                : !hasApp && types.AppOptionAttributes.Contains(attributeClass, SymbolEqualityComparer.Default)
                    ? DiagnosticDescriptors.AppOptionWithoutApp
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
    }

    // Whether the class has test methods, including those that it inherits.
    private static bool HasTestMethods(INamedTypeSymbol type, INamedTypeSymbol testMethodAttribute)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var method in current.GetMembers().OfType<IMethodSymbol>())
            {
                if (method.GetAttributes().Any(attribute => InheritsFrom(attribute.AttributeClass, testMethodAttribute)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool InheritsFrom(INamedTypeSymbol? type, INamedTypeSymbol baseType)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, baseType))
            {
                return true;
            }
        }

        return false;
    }

    private static string GetAttributeName(INamedTypeSymbol attributeClass)
        => attributeClass.Name.EndsWith("Attribute", System.StringComparison.Ordinal)
            ? attributeClass.Name.Substring(0, attributeClass.Name.Length - "Attribute".Length)
            : attributeClass.Name;

    private sealed class KnownTypes
    {
        private KnownTypes(
            INamedTypeSymbol uiTest,
            INamedTypeSymbol uiTestAttribute,
            INamedTypeSymbol contextTest,
            INamedTypeSymbol contextTestOfTApp,
            INamedTypeSymbol testOptionAttribute,
            ImmutableArray<INamedTypeSymbol> appOptionAttributes,
            INamedTypeSymbol? testMethodAttribute)
        {
            UITest = uiTest;
            UITestAttribute = uiTestAttribute;
            ContextTest = contextTest;
            ContextTestOfTApp = contextTestOfTApp;
            TestOptionAttribute = testOptionAttribute;
            AppOptionAttributes = appOptionAttributes;
            TestMethodAttribute = testMethodAttribute;
        }

        public INamedTypeSymbol UITest { get; }

        public INamedTypeSymbol UITestAttribute { get; }

        public INamedTypeSymbol ContextTest { get; }

        public INamedTypeSymbol ContextTestOfTApp { get; }

        public INamedTypeSymbol TestOptionAttribute { get; }

        // The options for the app process that the library declares. Options that tests declare apply code, which can
        // set any option, so the test infrastructure checks them when the test runs.
        public ImmutableArray<INamedTypeSymbol> AppOptionAttributes { get; }

        // Null if the compilation doesn't reference MSTest.
        public INamedTypeSymbol? TestMethodAttribute { get; }

        public static KnownTypes? Create(Compilation compilation)
        {
            if (compilation.GetTypeByMetadataName(PlaywrightNamespace + "UITest") is not { } uiTest ||
                compilation.GetTypeByMetadataName(PlaywrightNamespace + "UITestAttribute") is not { } uiTestAttribute ||
                compilation.GetTypeByMetadataName(PlaywrightNamespace + "ContextTest") is not { } contextTest ||
                compilation.GetTypeByMetadataName(PlaywrightNamespace + "ContextTest`1") is not { } contextTestOfTApp ||
                compilation.GetTypeByMetadataName(PlaywrightNamespace + "TestOptionAttribute") is not { } testOptionAttribute)
            {
                return null;
            }

            var appOptionAttributes = new[] { "AppConfigurationAttribute", "AppContextSwitchAttribute", "ServerLogLevelAttribute", "DedicatedAppAttribute" }
                .Select(name => compilation.GetTypeByMetadataName(PlaywrightNamespace + name))
                .Where(attribute => attribute is not null)
                .Select(attribute => attribute!)
                .ToImmutableArray();

            return new KnownTypes(
                uiTest,
                uiTestAttribute,
                contextTest,
                contextTestOfTApp,
                testOptionAttribute,
                appOptionAttributes,
                compilation.GetTypeByMetadataName("Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute"));
        }
    }
}
