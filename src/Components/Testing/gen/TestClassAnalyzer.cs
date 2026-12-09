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
    private const string PlaywrightNamespace = "Microsoft.AspNetCore.Components.Testing.Playwright.";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(
            DiagnosticDescriptors.TestClassNotAnnotated,
            DiagnosticDescriptors.AppOptionWithoutApp,
            DiagnosticDescriptors.TestOptionHasNoEffect,
            DiagnosticDescriptors.FromParameterNotFound,
            DiagnosticDescriptors.TestOptionValueSource,
            DiagnosticDescriptors.FromParameterTypeMismatch);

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

        if (appliesOptions)
        {
            AnalyzeParameterOptions(context, type, types);
        }
    }

    // Checks the options that take their value from a test method parameter (FromParameter) against the test methods that
    // they apply to: those of the method, the class with its base classes, and the assembly.
    private static void AnalyzeParameterOptions(SymbolAnalysisContext context, INamedTypeSymbol type, KnownTypes types)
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
    private static void CheckValueSource(SymbolAnalysisContext context, AttributeData attribute, KnownTypes types)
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

    private static void CheckParameter(SymbolAnalysisContext context, AttributeData attribute, IMethodSymbol method, Location? reportAt, KnownTypes types)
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
    private static SpecialType[]? GetExpectedValueTypes(INamedTypeSymbol attributeClass, KnownTypes types)
        => SymbolEqualityComparer.Default.Equals(attributeClass, types.AppContextSwitchAttribute)
            ? [SpecialType.System_Boolean]
            : SymbolEqualityComparer.Default.Equals(attributeClass, types.BlazorStartOptionAttribute)
                ? [SpecialType.System_Boolean, SpecialType.System_Int32, SpecialType.System_Double, SpecialType.System_String]
                : null;

    private static string GetKeyword(SpecialType type) => type switch
    {
        SpecialType.System_Boolean => "bool",
        SpecialType.System_Int32 => "int",
        SpecialType.System_Double => "double",
        _ => "string",
    };

    private static IEnumerable<AttributeData> GetOptionAttributes(ImmutableArray<AttributeData> attributes, KnownTypes types)
        => attributes.Where(attribute => InheritsFrom(attribute.AttributeClass, types.TestOptionAttribute));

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
        => method.GetAttributes().Any(attribute => InheritsFrom(attribute.AttributeClass, testMethodAttribute));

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
        private KnownTypes(Compilation compilation, INamedTypeSymbol uiTest, INamedTypeSymbol uiTestAttribute, INamedTypeSymbol contextTest,
            INamedTypeSymbol contextTestOfTApp, INamedTypeSymbol testOptionAttribute)
        {
            UITest = uiTest;
            UITestAttribute = uiTestAttribute;
            ContextTest = contextTest;
            ContextTestOfTApp = contextTestOfTApp;
            TestOptionAttribute = testOptionAttribute;
            AppContextSwitchAttribute = Get(compilation, "AppContextSwitchAttribute");
            BlazorStartOptionAttribute = Get(compilation, "BlazorStartOptionAttribute");
            AppOptionAttributes = GetAll(compilation, "AppConfigurationAttribute", "AppContextSwitchAttribute", "ServerLogLevelAttribute", "DedicatedAppAttribute", "ServiceOverrideAttribute");
            ValueOptionAttributes = GetAll(compilation, "AppConfigurationAttribute", "AppContextSwitchAttribute", "BlazorStartOptionAttribute");
            TestMethodAttribute = compilation.GetTypeByMetadataName("Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute");
        }

        public INamedTypeSymbol UITest { get; }

        public INamedTypeSymbol UITestAttribute { get; }

        public INamedTypeSymbol ContextTest { get; }

        public INamedTypeSymbol ContextTestOfTApp { get; }

        public INamedTypeSymbol TestOptionAttribute { get; }

        public INamedTypeSymbol? AppContextSwitchAttribute { get; }

        public INamedTypeSymbol? BlazorStartOptionAttribute { get; }

        // The options for the app process that the library declares. Options that tests declare apply code, which can
        // set any option, so the test infrastructure checks them when the test runs.
        public ImmutableArray<INamedTypeSymbol> AppOptionAttributes { get; }

        // The library's options that take either a value in the attribute or FromParameter.
        public ImmutableArray<INamedTypeSymbol> ValueOptionAttributes { get; }

        // Null if the compilation doesn't reference MSTest.
        public INamedTypeSymbol? TestMethodAttribute { get; }

        public static KnownTypes? Create(Compilation compilation)
            => Get(compilation, "UITest") is { } uiTest &&
                Get(compilation, "UITestAttribute") is { } uiTestAttribute &&
                Get(compilation, "ContextTest") is { } contextTest &&
                Get(compilation, "ContextTest`1") is { } contextTestOfTApp &&
                Get(compilation, "TestOptionAttribute") is { } testOptionAttribute
                    ? new KnownTypes(compilation, uiTest, uiTestAttribute, contextTest, contextTestOfTApp, testOptionAttribute)
                    : null;

        private static INamedTypeSymbol? Get(Compilation compilation, string name)
            => compilation.GetTypeByMetadataName(PlaywrightNamespace + name);

        private static ImmutableArray<INamedTypeSymbol> GetAll(Compilation compilation, params string[] names)
            => names.Select(name => Get(compilation, name)).OfType<INamedTypeSymbol>().ToImmutableArray();
    }
}
