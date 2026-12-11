// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.AspNetCore.Components.Testing.Generators;

// Decides which classes get the MSTest binding: the classes that MSTest runs, which derive from UITest, unless a base
// class has the binding already. Shared by the generator that emits the bindings and the analyzer that reports the
// classes that it can't bind.
internal sealed class UITestClassModel
{
    private const string UITestMetadataName = "Microsoft.AspNetCore.Components.Testing.UITest";
    private const string BindingMetadataName = "Microsoft.AspNetCore.Components.Testing.Infrastructure.ITestFrameworkBinding";
    private const string TestMethodAttributeMetadataName = "Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute";
    private const string TestClassAttributeMetadataName = "Microsoft.VisualStudio.TestTools.UnitTesting.TestClassAttribute";
    private const string TestContextMetadataName = "Microsoft.VisualStudio.TestTools.UnitTesting.TestContext";

    private UITestClassModel(INamedTypeSymbol uiTest, INamedTypeSymbol binding, INamedTypeSymbol testMethodAttribute,
        INamedTypeSymbol? testClassAttribute, INamedTypeSymbol? testContext)
    {
        UITest = uiTest;
        Binding = binding;
        TestMethodAttribute = testMethodAttribute;
        TestClassAttribute = testClassAttribute;
        TestContext = testContext;
    }

    public INamedTypeSymbol UITest { get; }

    public INamedTypeSymbol Binding { get; }

    public INamedTypeSymbol TestMethodAttribute { get; }

    public INamedTypeSymbol? TestClassAttribute { get; }

    public INamedTypeSymbol? TestContext { get; }

    // Null unless the compilation references the library and MSTest.
    public static UITestClassModel? Create(Compilation compilation)
        => compilation.GetTypeByMetadataName(UITestMetadataName) is { } uiTest &&
            compilation.GetTypeByMetadataName(BindingMetadataName) is { } binding &&
            compilation.GetTypeByMetadataName(TestMethodAttributeMetadataName) is { } testMethodAttribute
                ? new UITestClassModel(
                    uiTest,
                    binding,
                    testMethodAttribute,
                    compilation.GetTypeByMetadataName(TestClassAttributeMetadataName),
                    compilation.GetTypeByMetadataName(TestContextMetadataName))
                : null;

    // A class that MSTest runs: non-abstract, derived from UITest, with test methods of its own or inherited ones.
    public bool IsTestClass(INamedTypeSymbol type)
        => type.TypeKind == TypeKind.Class &&
            !type.IsAbstract &&
            !type.IsStatic &&
            InheritsFrom(type, UITest) &&
            HasTestMethods(type);

    // Whether the class needs a generated binding: neither it nor a base class implements the binding, and no base class
    // gets one from this compilation's generator.
    public bool NeedsBinding(INamedTypeSymbol type)
    {
        if (Implements(type, Binding))
        {
            return false;
        }

        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (Implements(current, Binding) ||
                (current.DeclaringSyntaxReferences.Length > 0 && IsTestClass(current) && !IsGeneric(current)))
            {
                return false;
            }
        }

        return true;
    }

    // Whether MSTest needs a generated [TestClass] to discover the class, which doesn't inherit the attribute.
    public bool NeedsTestClassAttribute(INamedTypeSymbol type)
        => !type.GetAttributes().Any(attribute => InheritsFrom(attribute.AttributeClass, TestClassAttribute));

    // Whether the class or a base class declares MSTest's TestContext property, which the binding then uses.
    public bool HasTestContextProperty(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.GetMembers("TestContext").OfType<IPropertySymbol>().Any(property =>
                SymbolEqualityComparer.Default.Equals(property.Type, TestContext)))
            {
                return true;
            }
        }

        return false;
    }

    // Whether the class, or a type that contains it, is generic, so MSTest can't create it.
    public static bool IsGeneric(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            if (current.IsGenericType)
            {
                return true;
            }
        }

        return false;
    }

    // The first of the class and the types that contain it that isn't partial, which the generator can't extend.
    public static INamedTypeSymbol? GetNonPartialType(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            if (!current.DeclaringSyntaxReferences.Any(reference =>
                reference.GetSyntax() is TypeDeclarationSyntax declaration &&
                declaration.Modifiers.Any(SyntaxKind.PartialKeyword)))
            {
                return current;
            }
        }

        return null;
    }

    public static bool InheritsFrom(INamedTypeSymbol? type, INamedTypeSymbol? baseType)
    {
        for (var current = type; current is not null && baseType is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, baseType))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Implements(INamedTypeSymbol type, INamedTypeSymbol @interface)
        => type.Interfaces.Any(implemented => SymbolEqualityComparer.Default.Equals(implemented, @interface));

    private bool HasTestMethods(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var method in current.GetMembers().OfType<IMethodSymbol>())
            {
                if (method.GetAttributes().Any(attribute => InheritsFrom(attribute.AttributeClass, TestMethodAttribute)))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
