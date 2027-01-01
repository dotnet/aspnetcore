// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

#nullable enable

namespace Microsoft.AspNetCore.Components.Analyzers;

/// <summary>
/// Determines whether a component type declares a fixed render mode that never prerenders,
/// such as <c>@rendermode @(new InteractiveServerRenderMode(prerender: false))</c>,
/// and is not rendered by a parent in this compilation whose render mode prerenders.
/// </summary>
internal sealed class ComponentRenderModeFacts
{
    // Razor emits `Mode => ModeImpl` and `ModeImpl => <expression>`, so two references must be followed to reach the render mode.
    private const int MaxMemberReferenceDepth = 3;
    private const string PrerenderParameterName = "prerender";
    private const string OpenComponentMethodName = "OpenComponent";

    private enum RenderModeDeclaration
    {
        None,
        MayPrerender,
        NeverPrerenders,
    }

    private readonly Compilation _compilation;
    private readonly INamedTypeSymbol? _renderModeAttribute;
    private readonly INamedTypeSymbol? _renderTreeBuilder;
    private readonly HashSet<INamedTypeSymbol> _interactiveRenderModes = new(SymbolEqualityComparer.Default);
    // The analyzer enables concurrent execution, so every cache below is read and written only while holding _lock.
    // Each entry is stored only after its computation completes, so a cancelled query leaves nothing behind and the next query starts over.
    private readonly object _lock = new();
    private readonly Dictionary<INamedTypeSymbol, bool> _neverPrerendersByComponent = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<INamedTypeSymbol, RenderModeDeclaration> _renderModeDeclarationByComponent = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<INamedTypeSymbol, IReadOnlyList<INamedTypeSymbol>> _parentsByComponent = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<SyntaxTree, SemanticModel> _semanticModelsByTree = new();
    private Dictionary<string, List<InvocationExpressionSyntax>>? _openComponentCallsByTypeName;

    public ComponentRenderModeFacts(Compilation compilation)
    {
        _compilation = compilation;
        _renderModeAttribute = compilation.GetTypeByMetadataName(ComponentsApi.RenderModeAttribute.MetadataName);
        _renderTreeBuilder = compilation.GetTypeByMetadataName(ComponentsApi.RenderTreeBuilder.MetadataName);
        var interactiveRenderModeMetadataNames = new[]
        {
            ComponentsApi.InteractiveServerRenderMode.MetadataName,
            ComponentsApi.InteractiveWebAssemblyRenderMode.MetadataName,
            ComponentsApi.InteractiveAutoRenderMode.MetadataName,
        };
        foreach (var renderModeMetadataName in interactiveRenderModeMetadataNames)
        {
            if (compilation.GetTypeByMetadataName(renderModeMetadataName) is INamedTypeSymbol renderModeType)
            {
                _interactiveRenderModes.Add(renderModeType);
            }
        }
    }

    public bool NeverPrerenders(INamedTypeSymbol componentType, CancellationToken cancellationToken)
    {
        if (_renderModeAttribute is null || _interactiveRenderModes.Count == 0)
        {
            return false;
        }

        lock (_lock)
        {
            if (!_neverPrerendersByComponent.TryGetValue(componentType, out var neverPrerenders))
            {
                neverPrerenders = GetRenderModeDeclaration(componentType, cancellationToken) == RenderModeDeclaration.NeverPrerenders
                    && !IsRenderedInsidePrerenderingParent(componentType, cancellationToken);
                _neverPrerendersByComponent[componentType] = neverPrerenders;
            }

            return neverPrerenders;
        }
    }

    private RenderModeDeclaration GetRenderModeDeclaration(INamedTypeSymbol componentType, CancellationToken cancellationToken)
    {
        if (!_renderModeDeclarationByComponent.TryGetValue(componentType, out var declaration))
        {
            declaration = ComputeRenderModeDeclaration(componentType, cancellationToken);
            _renderModeDeclarationByComponent[componentType] = declaration;
        }

        return declaration;
    }

    private RenderModeDeclaration ComputeRenderModeDeclaration(INamedTypeSymbol componentType, CancellationToken cancellationToken)
    {
        // RenderModeAttribute is inherited and does not allow multiple, so the nearest declaration in the hierarchy applies.
        for (var type = componentType; type is not null; type = type.BaseType)
        {
            foreach (var attribute in type.GetAttributes())
            {
                if (attribute.AttributeClass is INamedTypeSymbol attributeClass && InheritsFromRenderModeAttribute(attributeClass))
                {
                    return ModeNeverPrerenders(attributeClass, cancellationToken) ? RenderModeDeclaration.NeverPrerenders : RenderModeDeclaration.MayPrerender;
                }
            }
        }

        return RenderModeDeclaration.None;
    }

    /// <summary>
    /// Only the outermost component with a render mode decides whether its subtree prerenders; the prerender setting of
    /// render modes nested inside it is ignored. Searches the parents in this compilation for a path whose outermost render mode prerenders.
    /// Parents outside this compilation, such as <c>&lt;Routes @rendermode="..." /&gt;</c> in the server project, cannot be seen.
    /// </summary>
    private bool IsRenderedInsidePrerenderingParent(INamedTypeSymbol componentType, CancellationToken cancellationToken)
    {
        var visited = new HashSet<(INamedTypeSymbol Component, RenderModeDeclaration OutermostBelow)>();
        var pending = new Stack<(INamedTypeSymbol Component, RenderModeDeclaration OutermostBelow)>();
        foreach (var parent in GetParents(componentType, cancellationToken))
        {
            pending.Push((parent, RenderModeDeclaration.None));
        }

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (component, outermostBelow) = pending.Pop();
            var declaration = GetRenderModeDeclaration(component, cancellationToken);
            var outermost = declaration == RenderModeDeclaration.None ? outermostBelow : declaration;
            if (!visited.Add((component, outermost)))
            {
                continue;
            }

            var parents = GetParents(component, cancellationToken);
            if (parents.Count == 0)
            {
                if (outermost == RenderModeDeclaration.MayPrerender)
                {
                    return true;
                }

                continue;
            }

            foreach (var parent in parents)
            {
                pending.Push((parent, outermost));
            }
        }

        return false;
    }

    /// <summary>
    /// Finds the components in this compilation that render <paramref name="componentType"/>. Razor compiles <c>&lt;Child /&gt;</c> to
    /// <c>__builder.OpenComponent&lt;Child&gt;(...)</c> inside the parent's BuildRenderTree. Only the calls whose type argument has the
    /// component's simple name are bound.
    /// </summary>
    private IReadOnlyList<INamedTypeSymbol> GetParents(INamedTypeSymbol componentType, CancellationToken cancellationToken)
    {
        var componentDefinition = componentType.OriginalDefinition;
        if (_parentsByComponent.TryGetValue(componentDefinition, out var cachedParents))
        {
            return cachedParents;
        }

        var parents = new List<INamedTypeSymbol>();
        if (_renderTreeBuilder is not null
            && GetOpenComponentCallsByTypeName(cancellationToken).TryGetValue(componentDefinition.Name, out var candidateCalls))
        {
            foreach (var invocation in candidateCalls)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var semanticModel = GetSemanticModel(invocation.SyntaxTree);
                if (semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol is IMethodSymbol { TypeArguments.Length: 1 } method
                    && SymbolEqualityComparer.Default.Equals(method.ContainingType, _renderTreeBuilder)
                    && SymbolEqualityComparer.Default.Equals(method.TypeArguments[0].OriginalDefinition, componentDefinition)
                    && invocation.FirstAncestorOrSelf<TypeDeclarationSyntax>() is { } parentDeclaration
                    && semanticModel.GetDeclaredSymbol(parentDeclaration, cancellationToken) is INamedTypeSymbol parentType)
                {
                    parents.Add(parentType.OriginalDefinition);
                }
            }
        }

        _parentsByComponent[componentDefinition] = parents;
        return parents;
    }

    private Dictionary<string, List<InvocationExpressionSyntax>> GetOpenComponentCallsByTypeName(CancellationToken cancellationToken)
        => _openComponentCallsByTypeName ??= IndexOpenComponentCallsByTypeName(cancellationToken);

    private Dictionary<string, List<InvocationExpressionSyntax>> IndexOpenComponentCallsByTypeName(CancellationToken cancellationToken)
    {
        var callsByTypeName = new Dictionary<string, List<InvocationExpressionSyntax>>(StringComparer.Ordinal);
        foreach (var syntaxTree in _compilation.SyntaxTrees)
        {
            foreach (var node in syntaxTree.GetRoot(cancellationToken).DescendantNodes())
            {
                if (node is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name: GenericNameSyntax { Identifier.ValueText: OpenComponentMethodName } openComponent } } invocation
                    && openComponent.TypeArgumentList.Arguments.Count == 1
                    && GetSimpleTypeName(openComponent.TypeArgumentList.Arguments[0]) is { } typeName)
                {
                    if (!callsByTypeName.TryGetValue(typeName, out var calls))
                    {
                        calls = new List<InvocationExpressionSyntax>();
                        callsByTypeName.Add(typeName, calls);
                    }

                    calls.Add(invocation);
                }
            }
        }

        return callsByTypeName;
    }

    // Razor emits fully qualified type arguments such as `global::App.Pages.Child` or `global::App.Child<TItem>`.
    private static string? GetSimpleTypeName(TypeSyntax type) => type switch
    {
        SimpleNameSyntax simpleName => simpleName.Identifier.ValueText,
        QualifiedNameSyntax qualifiedName => qualifiedName.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax aliasQualifiedName => aliasQualifiedName.Name.Identifier.ValueText,
        _ => null,
    };

    private SemanticModel GetSemanticModel(SyntaxTree syntaxTree)
    {
        if (!_semanticModelsByTree.TryGetValue(syntaxTree, out var semanticModel))
        {
            semanticModel = _compilation.GetSemanticModel(syntaxTree);
            _semanticModelsByTree[syntaxTree] = semanticModel;
        }

        return semanticModel;
    }

    private bool InheritsFromRenderModeAttribute(INamedTypeSymbol attributeClass)
    {
        for (var type = attributeClass.BaseType; type is not null; type = type.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(type, _renderModeAttribute))
            {
                return true;
            }
        }

        return false;
    }

    private bool ModeNeverPrerenders(INamedTypeSymbol attributeClass, CancellationToken cancellationToken)
    {
        for (var type = attributeClass; type is not null; type = type.BaseType)
        {
            foreach (var member in type.GetMembers(ComponentsApi.RenderModeAttribute.Mode))
            {
                if (member is IPropertySymbol modeProperty && !modeProperty.IsAbstract)
                {
                    return MemberValueNeverPrerenders(modeProperty, depth: 0, cancellationToken);
                }
            }
        }

        return false;
    }

    private bool MemberValueNeverPrerenders(ISymbol member, int depth, CancellationToken cancellationToken)
    {
        if (depth >= MaxMemberReferenceDepth || member.DeclaringSyntaxReferences.Length != 1)
        {
            return false;
        }

        // Source symbols from a referenced project (e.g. RenderMode.InteractiveServer when Components.Web is a project reference)
        // point at syntax trees that belong to that project's compilation, which this compilation cannot bind.
        var declaringSyntax = member.DeclaringSyntaxReferences[0];
        if (!_compilation.ContainsSyntaxTree(declaringSyntax.SyntaxTree))
        {
            return false;
        }

        var valueExpression = GetFixedValueExpression(declaringSyntax.GetSyntax(cancellationToken), member);
        if (valueExpression is null)
        {
            return false;
        }

        var valueOperation = GetSemanticModel(valueExpression.SyntaxTree).GetOperation(valueExpression, cancellationToken);
        return OperationNeverPrerenders(valueOperation, depth, cancellationToken);
    }

    private bool OperationNeverPrerenders(IOperation? operation, int depth, CancellationToken cancellationToken)
    {
        while (operation is IConversionOperation conversion)
        {
            operation = conversion.Operand;
        }

        return operation switch
        {
            IObjectCreationOperation creation when creation.Type is INamedTypeSymbol createdType && _interactiveRenderModes.Contains(createdType)
                => PrerenderArgumentIsFalse(creation),
            IPropertyReferenceOperation propertyReference => MemberValueNeverPrerenders(propertyReference.Property, depth + 1, cancellationToken),
            IFieldReferenceOperation fieldReference => MemberValueNeverPrerenders(fieldReference.Field, depth + 1, cancellationToken),
            _ => false,
        };
    }

    private static bool PrerenderArgumentIsFalse(IObjectCreationOperation creation)
    {
        foreach (var argument in creation.Arguments)
        {
            if (string.Equals(argument.Parameter?.Name, PrerenderParameterName, StringComparison.Ordinal))
            {
                return argument.Value.ConstantValue.HasValue && argument.Value.ConstantValue.Value is false;
            }
        }

        // The parameterless constructors prerender.
        return false;
    }

    /// <summary>
    /// Get the expression that a get-only property or a read-only field always returns, or null when the value can change.
    /// </summary>
    private static ExpressionSyntax? GetFixedValueExpression(SyntaxNode declaration, ISymbol member)
    {
        if (declaration is VariableDeclaratorSyntax fieldDeclarator)
        {
            return member is IFieldSymbol { IsConst: true }
                || (member is IFieldSymbol { IsReadOnly: true } && !HasExplicitConstructor(member))
                ? fieldDeclarator.Initializer?.Value
                : null;
        }

        if (declaration is not PropertyDeclarationSyntax propertyDeclaration)
        {
            return null;
        }

        if (propertyDeclaration.ExpressionBody is not null)
        {
            return propertyDeclaration.ExpressionBody.Expression;
        }

        var accessors = propertyDeclaration.AccessorList?.Accessors;
        if (accessors is not { Count: 1 } || !accessors.Value[0].IsKind(SyntaxKind.GetAccessorDeclaration))
        {
            return null;
        }

        var getter = accessors.Value[0];
        if (getter.ExpressionBody is not null)
        {
            return getter.ExpressionBody.Expression;
        }

        if (getter.Body is null)
        {
            return HasExplicitConstructor(member) ? null : propertyDeclaration.Initializer?.Value;
        }

        return getter.Body.Statements.Count == 1 && getter.Body.Statements[0] is ReturnStatementSyntax returnStatement
            ? returnStatement.Expression
            : null;
    }

    private static bool HasExplicitConstructor(ISymbol member)
    {
        // A constructor can overwrite a get-only auto-property or a read-only field.
        var constructors = member.IsStatic ? member.ContainingType.StaticConstructors : member.ContainingType.InstanceConstructors;
        foreach (var constructor in constructors)
        {
            if (!constructor.IsImplicitlyDeclared)
            {
                return true;
            }
        }

        return false;
    }
}
