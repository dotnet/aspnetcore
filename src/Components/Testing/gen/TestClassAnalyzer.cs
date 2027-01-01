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
    private const string InitializeHint = "Override InitializeCoreAsync, and call base.InitializeCoreAsync() first";
    private const string CleanupHint = "Override CleanupCoreAsync, and call base.CleanupCoreAsync() last";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(
            DiagnosticDescriptors.TestClassNotMarked,
            DiagnosticDescriptors.TestClassNotPartial,
            DiagnosticDescriptors.GenericTestClass,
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
}
