// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Microsoft.AspNetCore.App.Analyzers.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.AspNetCore.Http.RequestDelegateGenerator.StaticRouteHandlerModel;

internal static class InvocationOperationExtensions
{
    public static readonly string[] KnownMethods =
    {
        "MapGet",
        "MapPost",
        "MapPut",
        "MapDelete",
        "MapPatch",
        "Map",
        "MapMethods",
        "MapFallback"
    };

    public static bool IsValidOperation(this IOperation? operation, WellKnownTypes wellKnownTypes, [NotNullWhen(true)] out IInvocationOperation? invocationOperation)
    {
        invocationOperation = null;
        if (operation is IInvocationOperation targetOperation &&
            targetOperation.TargetMethod.ContainingNamespace is { Name: "Builder", ContainingNamespace: { Name: "AspNetCore", ContainingNamespace: { Name: "Microsoft", ContainingNamespace.IsGlobalNamespace: true } } } &&
            targetOperation.TargetMethod.ContainingAssembly.Name is "Microsoft.AspNetCore.Routing" &&
            targetOperation.TryGetRouteHandlerArgument(out var routeHandlerParameter) &&
            routeHandlerParameter is { Parameter.Type: {} delegateType } &&
            SymbolEqualityComparer.Default.Equals(delegateType, wellKnownTypes.Get(WellKnownTypeData.WellKnownType.System_Delegate)))
        {
            invocationOperation = targetOperation;
            return true;
        }
        return false;
    }

    public static bool TryGetRouteHandlerMethod(this IInvocationOperation invocation, SemanticModel semanticModel, bool needsAccurateSignature, [NotNullWhen(true)] out IMethodSymbol? method)
    {
        method = null;
        if (invocation.TryGetRouteHandlerArgument(out var argument))
        {
            method = ResolveMethodFromOperation(argument, semanticModel, needsAccurateSignature);
            return method is not null;
        }
        return false;
    }

    public static ImmutableArray<IMethodSymbol> GetRouteHandlerMethods(this IInvocationOperation invocation, SemanticModel semanticModel)
    {
        if (!invocation.TryGetRouteHandlerArgument(out var argument))
        {
            return [];
        }

        var methods = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        ResolveMethodsFromOperation(argument, semanticModel, methods);
        return [.. methods];
    }

    public static INamedTypeSymbol? GetRouteHandlerDelegateType(this IInvocationOperation invocation, SemanticModel semanticModel) =>
        invocation.TryGetRouteHandlerArgument(out var argument) ? ResolveDelegateTypeFromOperation(argument, semanticModel) : null;

    public static bool TryGetRouteHandlerArgument(this IInvocationOperation invocation, [NotNullWhen(true)] out IArgumentOperation? argumentOperation)
    {
        argumentOperation = null;
        // Route handler argument is assumed to be the last parameter provided to
        // the Map methods.
        var routeHandlerArgumentOrdinal = invocation.Arguments.Length - 1;
        foreach (var argument in invocation.Arguments)
        {
            if (argument.Parameter?.Ordinal == routeHandlerArgumentOrdinal)
            {
                argumentOperation = argument;
                return true;
            }
        }
        return false;
    }

    public static bool TryGetMapMethodName(this SyntaxNode node, out string? methodName)
    {
        methodName = default;
        return node is InvocationExpressionSyntax invocation && invocation.TryGetMapMethodName(out methodName);
    }

    public static bool TryGetMapMethodName(this InvocationExpressionSyntax node, out string? methodName)
    {
        methodName = default;
        // Given an invocation like app.MapGet, app.Map, app.MapFallback, etc. get
        // the value of the Map method being access on the the WebApplication `app`.
        if (node.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: var method })
        {
            methodName = method;
            return true;
        }

        return false;
    }

    private static IMethodSymbol? ResolveMethodFromOperation(IOperation operation, SemanticModel semanticModel, bool needsAccurateSignature, HashSet<IFieldSymbol>? visitedFields = null) => operation switch
    {
        IArgumentOperation argument => ResolveMethodFromOperation(argument.Value, semanticModel, needsAccurateSignature, visitedFields),
        IConversionOperation conv when !conv.Conversion.IsUserDefined => ResolveMethodFromOperation(conv.Operand, semanticModel, needsAccurateSignature, visitedFields),
        IDelegateCreationOperation del => ResolveMethodFromOperation(del.Target, semanticModel, needsAccurateSignature, visitedFields),
        IFieldReferenceOperation { Field.IsReadOnly: true } f when
            (visitedFields ??= new HashSet<IFieldSymbol>(SymbolEqualityComparer.Default)).Add(f.Field.OriginalDefinition) &&
            ResolveDeclarationOperation(f.Field, semanticModel) is IOperation op &&
            HasOnlyInitializerWrite(f.Field, semanticModel) =>
            ResolveMethodFromOperation(op, semanticModel, needsAccurateSignature, visitedFields),
        IAnonymousFunctionOperation anon => anon.Symbol,
        ILocalFunctionOperation local => local.Symbol,
        IMethodReferenceOperation method => method.Method,
        IParenthesizedOperation parenthesized => ResolveMethodFromOperation(parenthesized.Operand, semanticModel, needsAccurateSignature, visitedFields),
        _ => ResolveMethodFromType(operation.Type, needsAccurateSignature),
    };

    private static void ResolveMethodsFromOperation(
        IOperation operation,
        SemanticModel semanticModel,
        HashSet<IMethodSymbol> methods,
        HashSet<IFieldSymbol>? visitedFields = null,
        INamedTypeSymbol? staticInitializerContainingType = null,
        SyntaxNode? writerSyntax = null,
        int readPosition = int.MaxValue)
    {
        switch (operation)
        {
            case IArgumentOperation argument:
                ResolveMethodsFromOperation(argument.Value, semanticModel, methods, visitedFields, staticInitializerContainingType, writerSyntax, readPosition);
                break;
            case IConversionOperation conversion when !conversion.Conversion.IsUserDefined:
                ResolveMethodsFromOperation(conversion.Operand, semanticModel, methods, visitedFields, staticInitializerContainingType, writerSyntax, readPosition);
                break;
            case IDelegateCreationOperation delegateCreation:
                ResolveMethodsFromOperation(delegateCreation.Target, semanticModel, methods, visitedFields, staticInitializerContainingType, writerSyntax, readPosition);
                break;
            case IConditionalOperation conditional:
                ResolveMethodsFromOperation(conditional.WhenTrue, semanticModel, methods, visitedFields, staticInitializerContainingType, writerSyntax, readPosition);
                if (conditional.WhenFalse is not null)
                {
                    ResolveMethodsFromOperation(conditional.WhenFalse, semanticModel, methods, visitedFields, staticInitializerContainingType, writerSyntax, readPosition);
                }
                break;
            case ICoalesceOperation coalesce:
                ResolveMethodsFromOperation(coalesce.Value, semanticModel, methods, visitedFields, staticInitializerContainingType, writerSyntax, readPosition);
                ResolveMethodsFromOperation(coalesce.WhenNull, semanticModel, methods, visitedFields, staticInitializerContainingType, writerSyntax, readPosition);
                break;
            case ISwitchExpressionOperation switchExpression:
                foreach (var arm in switchExpression.Arms)
                {
                    ResolveMethodsFromOperation(arm.Value, semanticModel, methods, visitedFields, staticInitializerContainingType, writerSyntax, readPosition);
                }
                break;
            case IFieldReferenceOperation { Field.IsReadOnly: true } field:
                var fieldMethods = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
                visitedFields ??= new HashSet<IFieldSymbol>(SymbolEqualityComparer.Default);
                if (visitedFields.Add(field.Field.OriginalDefinition))
                {
                    ResolveMethodsFromReadonlyField(field.Field, semanticModel, fieldMethods, visitedFields, staticInitializerContainingType, writerSyntax, readPosition);
                }

                // Substitute the constructed holder's type arguments into methods discovered from a generic holder's declaration.
                if (field.Field.ContainingType.IsGenericType && fieldMethods.Count > 0)
                {
                    var substitutedMethods = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
                    foreach (var fieldMethod in fieldMethods)
                    {
                        var substituted = SubstituteContainingTypeParameters(fieldMethod, field.Field.ContainingType, semanticModel.Compilation);
                        if (!IsDeclaredWithOpenTypeParameters(substituted))
                        {
                            substitutedMethods.Add(substituted);
                        }
                    }

                    fieldMethods = substitutedMethods;
                }

                if (fieldMethods.Count == 0)
                {
                    AddDelegateInvokeMethod(field.Type, methods);
                }
                else
                {
                    methods.UnionWith(fieldMethods);
                }
                break;
            case IAnonymousFunctionOperation anonymousFunction:
                methods.Add(anonymousFunction.Symbol);
                break;
            case ILocalFunctionOperation localFunction:
                methods.Add(localFunction.Symbol);
                break;
            case IMethodReferenceOperation methodReference:
                methods.Add(methodReference.Method);
                break;
            case IParenthesizedOperation parenthesized:
                ResolveMethodsFromOperation(parenthesized.Operand, semanticModel, methods, visitedFields, staticInitializerContainingType, writerSyntax, readPosition);
                break;
            default:
                AddDelegateInvokeMethod(operation.Type, methods);
                break;
        }
    }

    private static void ResolveMethodsFromReadonlyField(
        IFieldSymbol field,
        SemanticModel semanticModel,
        HashSet<IMethodSymbol> methods,
        HashSet<IFieldSymbol> visitedFields,
        INamedTypeSymbol? staticInitializerContainingType,
        SyntaxNode? writerSyntax,
        int readPosition)
    {
        // A static field initializer executes before the declaring type's static constructor runs.
        var isStaticInitializerReadSite = field.IsStatic &&
            staticInitializerContainingType is not null &&
            SymbolEqualityComparer.Default.Equals(field.ContainingType.OriginalDefinition, staticInitializerContainingType.OriginalDefinition);

        var writers = isStaticInitializerReadSite
            ? new List<IMethodSymbol>()
            : field.ContainingType.GetMembers().OfType<IMethodSymbol>().Where(method =>
                method.IsStatic == field.IsStatic &&
                (method.MethodKind is MethodKind.Constructor or MethodKind.StaticConstructor || method.IsInitOnly)).ToList();

        // A static constructor runs once after the initializers, so an unconditional write there replaces the initializer's value.
        var initializerIsOverwritten = field.IsStatic && writers.Any(writer =>
            writer.MethodKind is MethodKind.StaticConstructor &&
            writer.DeclaringSyntaxReferences.Any(reference =>
            {
                var syntax = reference.GetSyntax();
                var writerSemanticModel = semanticModel.Compilation.GetSemanticModel(syntax.SyntaxTree);
                var maxPosition = GetMaxAssignmentPosition(syntax, writerSyntax, readPosition);
                return syntax.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(assignment =>
                    assignment.SpanStart < maxPosition &&
                    IsUnconditionalTopLevelSimpleAssignment(assignment, syntax) &&
                    IsWritableFieldTarget(assignment.Left, field, writerSemanticModel));
            }));
        if (!initializerIsOverwritten && ResolveDeclarationOperation(field, semanticModel) is IOperation initializer)
        {
            ResolveMethodsFromOperation(
                initializer,
                semanticModel,
                methods,
                visitedFields,
                staticInitializerContainingType: field.IsStatic ? field.ContainingType : null);
        }

        foreach (var writer in writers)
        {
            foreach (var syntaxReference in writer.DeclaringSyntaxReferences)
            {
                var syntax = syntaxReference.GetSyntax();
                var writerSemanticModel = semanticModel.Compilation.GetSemanticModel(syntax.SyntaxTree);
                var maxPosition = GetMaxAssignmentPosition(syntax, writerSyntax, readPosition);
                var assignments = syntax.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                    .Where(assignment => assignment.SpanStart < maxPosition && IsWritableFieldTarget(assignment.Left, field, writerSemanticModel))
                    .ToList();

                // An unconditional top-level simple write overwrites every earlier write, so earlier values can't reach the endpoint.
                var lastUnconditionalStart = assignments
                    .Where(assignment => IsUnconditionalTopLevelSimpleAssignment(assignment, syntax))
                    .Select(assignment => assignment.SpanStart)
                    .DefaultIfEmpty(-1)
                    .Max();
                foreach (var assignment in assignments)
                {
                    if (assignment.SpanStart >= lastUnconditionalStart &&
                        writerSemanticModel.GetOperation(assignment.Right) is IOperation value)
                    {
                        ResolveMethodsFromOperation(
                            value,
                            writerSemanticModel,
                            methods,
                            visitedFields,
                            writerSyntax: syntax,
                            readPosition: assignment.SpanStart);
                    }
                }
            }
        }
    }

    private static int GetMaxAssignmentPosition(SyntaxNode currentWriterSyntax, SyntaxNode? readWriterSyntax, int readPosition) =>
        readWriterSyntax is not null &&
        currentWriterSyntax == readWriterSyntax &&
        !IsPositionInsideLoop(currentWriterSyntax, readPosition)
            ? readPosition
            : int.MaxValue;

    private static bool IsPositionInsideLoop(SyntaxNode root, int position)
    {
        foreach (var node in root.DescendantNodes())
        {
            if (node is ForEachStatementSyntax or ForStatementSyntax or WhileStatementSyntax or DoStatementSyntax &&
                node.Span.Contains(position))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsUnconditionalTopLevelSimpleAssignment(AssignmentExpressionSyntax assignment, SyntaxNode writerSyntax)
    {
        if (!assignment.IsKind(SyntaxKind.SimpleAssignmentExpression))
        {
            return false;
        }

        SyntaxNode body;
        if (assignment.Parent is ExpressionStatementSyntax { Parent: BlockSyntax block } && block.Parent == writerSyntax)
        {
            body = block;
        }
        else if (assignment.Parent is ArrowExpressionClauseSyntax arrow && arrow.Parent == writerSyntax)
        {
            return true;
        }
        else
        {
            return false;
        }

        return !HasJumpBefore(body, assignment.SpanStart);
    }

    private static bool HasJumpBefore(SyntaxNode node, int position)
    {
        foreach (var child in node.ChildNodes())
        {
            if (child is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)
            {
                continue;
            }

            if (child is ReturnStatementSyntax && child.SpanStart < position)
            {
                return true;
            }

            if (child is GotoStatementSyntax)
            {
                return true;
            }

            if (HasJumpBefore(child, position))
            {
                return true;
            }
        }

        return false;
    }

    private static IMethodSymbol SubstituteContainingTypeParameters(IMethodSymbol method, INamedTypeSymbol constructedContainingType, Compilation compilation)
    {
        if (!IsDeclaredWithOpenTypeParameters(method))
        {
            return method;
        }

        var typeMap = new Dictionary<ITypeParameterSymbol, ITypeSymbol>(SymbolEqualityComparer.Default);
        for (var current = constructedContainingType; current is not null; current = current.ContainingType)
        {
            var typeParameters = current.OriginalDefinition.TypeParameters;
            for (var i = 0; i < typeParameters.Length; i++)
            {
                typeMap[typeParameters[i]] = current.TypeArguments[i];
            }
        }

        if (typeMap.Count == 0 || method.MethodKind is MethodKind.AnonymousFunction or MethodKind.LocalFunction || method.ContainingType is null)
        {
            return method;
        }

        var substitutedContainingType = SubstituteNamedType(method.ContainingType, typeMap, compilation);
        var constructedMethod = substitutedContainingType.GetMembers(method.Name)
            .OfType<IMethodSymbol>()
            .FirstOrDefault(candidate => SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, method.OriginalDefinition));
        if (constructedMethod is null)
        {
            return method;
        }

        if (method.IsGenericMethod && !SymbolEqualityComparer.Default.Equals(method, method.OriginalDefinition))
        {
            var typeArguments = new ITypeSymbol[method.TypeArguments.Length];
            for (var i = 0; i < typeArguments.Length; i++)
            {
                typeArguments[i] = SubstituteType(method.TypeArguments[i], typeMap, compilation);
            }

            constructedMethod = constructedMethod.Construct(typeArguments);
        }

        return constructedMethod;
    }

    private static INamedTypeSymbol SubstituteNamedType(INamedTypeSymbol named, Dictionary<ITypeParameterSymbol, ITypeSymbol> typeMap, Compilation compilation)
    {
        var containingType = named.ContainingType is not null
            ? SubstituteNamedType(named.ContainingType, typeMap, compilation)
            : null;

        var baseType = containingType is not null
            ? containingType.GetTypeMembers(named.Name, named.Arity).FirstOrDefault() ?? named.OriginalDefinition
            : named.OriginalDefinition;

        if (!named.IsGenericType)
        {
            return baseType;
        }

        var typeArguments = new ITypeSymbol[named.TypeArguments.Length];
        for (var i = 0; i < typeArguments.Length; i++)
        {
            typeArguments[i] = SubstituteType(named.TypeArguments[i], typeMap, compilation);
        }

        return baseType.Construct(typeArguments);
    }

    private static ITypeSymbol SubstituteType(ITypeSymbol type, Dictionary<ITypeParameterSymbol, ITypeSymbol> typeMap, Compilation compilation) => type switch
    {
        ITypeParameterSymbol typeParameter when typeMap.TryGetValue(typeParameter, out var replacement) => replacement,
        IArrayTypeSymbol array => compilation.CreateArrayTypeSymbol(SubstituteType(array.ElementType, typeMap, compilation), array.Rank),
        INamedTypeSymbol named => SubstituteNamedType(named, typeMap, compilation),
        _ => type,
    };

    private static bool IsDeclaredWithOpenTypeParameters(IMethodSymbol method) =>
        ContainsTypeLevelTypeParameter(method.ReturnType) || method.Parameters.Any(parameter => ContainsTypeLevelTypeParameter(parameter.Type));

    private static bool ContainsTypeLevelTypeParameter(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Type } => true,
        IArrayTypeSymbol array => ContainsTypeLevelTypeParameter(array.ElementType),
        IPointerTypeSymbol pointer => ContainsTypeLevelTypeParameter(pointer.PointedAtType),
        INamedTypeSymbol named => named.TypeArguments.Any(ContainsTypeLevelTypeParameter),
        _ => false,
    };

    private static void AddDelegateInvokeMethod(ITypeSymbol? type, HashSet<IMethodSymbol> methods)
    {
        if (type is INamedTypeSymbol { DelegateInvokeMethod: { } invokeMethod })
        {
            methods.Add(invokeMethod);
        }
    }

    private static INamedTypeSymbol? ResolveDelegateTypeFromOperation(IOperation operation, SemanticModel semanticModel, HashSet<IFieldSymbol>? visitedFields = null) => operation switch
    {
        IArgumentOperation argument => ResolveDelegateTypeFromOperation(argument.Value, semanticModel, visitedFields),
        IConversionOperation conversion when !conversion.Conversion.IsUserDefined => ResolveDelegateTypeFromOperation(conversion.Operand, semanticModel, visitedFields),
        IDelegateCreationOperation { Type: INamedTypeSymbol delegateType } => delegateType,
        IFieldReferenceOperation { Field.IsReadOnly: true } field when
            (visitedFields ??= new HashSet<IFieldSymbol>(SymbolEqualityComparer.Default)).Add(field.Field.OriginalDefinition) &&
            ResolveDeclarationOperation(field.Field, semanticModel) is IOperation initializer &&
            HasOnlyInitializerWrite(field.Field, semanticModel) =>
            ResolveDelegateTypeFromOperation(initializer, semanticModel, visitedFields) ??
            (field.Type is INamedTypeSymbol { TypeKind: TypeKind.Delegate } fieldType ? fieldType : null),
        IFieldReferenceOperation { Field.IsReadOnly: true } field =>
            field.Type is INamedTypeSymbol { TypeKind: TypeKind.Delegate } fieldType ? fieldType : null,
        IParenthesizedOperation parenthesized => ResolveDelegateTypeFromOperation(parenthesized.Operand, semanticModel, visitedFields),
        { Parent: IDelegateCreationOperation { Type: INamedTypeSymbol delegateType } } => delegateType,
        _ => operation.Type is INamedTypeSymbol { TypeKind: TypeKind.Delegate } type ? type : null,
    };

    private static IMethodSymbol? ResolveMethodFromType(ITypeSymbol? type, bool needsAccurateSignature)
    {
        // When we can only resolve the method from the operation's type (e.g., a handler returned from a method,
        // or a delegate variable), the DelegateInvokeMethod won't carry accurate parameter names or attributes.
        // in addition, it might not be castable to `Action` or `Func<T>` (and the generated code attempts to do this cast)
        // For RDG (needsAccurateSignature=true), we return null so the generator emits UnableToResolveMethod
        // and falls back to RequestDelegateFactory.
        // For validation (needsAccurateSignature=false), parameter types are sufficient, so we return the invoke method.
        if (needsAccurateSignature)
        {
            return null;
        }

        return (type as INamedTypeSymbol)?.DelegateInvokeMethod;
    }

    private static bool HasOnlyInitializerWrite(IFieldSymbol field, SemanticModel semanticModel)
    {
        // Mutable struct instance fields can be overwritten by assigning to `this` outside of constructors.
        if (!field.IsStatic && field.ContainingType.IsValueType && !field.ContainingType.IsReadOnly)
        {
            return false;
        }

        // Readonly fields can also be assigned or passed by reference in their declaring type's constructors
        // and, for instance fields, in init accessors.
        var writers = field.ContainingType.GetMembers().OfType<IMethodSymbol>().Where(method =>
            method.IsStatic == field.IsStatic &&
            (method.MethodKind is MethodKind.Constructor or MethodKind.StaticConstructor || method.IsInitOnly));
        foreach (var writer in writers)
        {
            if (!writer.IsImplicitlyDeclared && writer.DeclaringSyntaxReferences.Length == 0)
            {
                return false;
            }

            foreach (var syntaxReference in writer.DeclaringSyntaxReferences)
            {
                var syntax = syntaxReference.GetSyntax();
                var writerSemanticModel = semanticModel.Compilation.GetSemanticModel(syntax.SyntaxTree);
                foreach (var node in syntax.DescendantNodes())
                {
                    var target = node switch
                    {
                        AssignmentExpressionSyntax assignment => assignment.Left,
                        RefExpressionSyntax reference => reference.Expression,
                        ArgumentSyntax argument when argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword) || argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) => argument.Expression,
                        _ => null,
                    };
                    if (target is not null && IsWritableFieldTarget(target, field, writerSemanticModel))
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }

    private static bool IsWritableFieldTarget(ExpressionSyntax target, IFieldSymbol field, SemanticModel semanticModel) => target switch
    {
        ParenthesizedExpressionSyntax parenthesized => IsWritableFieldTarget(parenthesized.Expression, field, semanticModel),
        PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression) =>
            IsWritableFieldTarget(postfix.Operand, field, semanticModel),
        TupleExpressionSyntax tuple => tuple.Arguments.Any(argument => IsWritableFieldTarget(argument.Expression, field, semanticModel)),
        ThisExpressionSyntax thisExpression => !field.IsStatic &&
            field.ContainingType.IsValueType &&
            SymbolEqualityComparer.Default.Equals(semanticModel.GetTypeInfo(thisExpression).Type?.OriginalDefinition, field.ContainingType.OriginalDefinition),
        IdentifierNameSyntax identifier => identifier.Identifier.ValueText == field.Name &&
            SymbolEqualityComparer.Default.Equals(semanticModel.GetSymbolInfo(identifier).Symbol?.OriginalDefinition, field.OriginalDefinition),
        MemberAccessExpressionSyntax { Name: IdentifierNameSyntax identifier } memberAccess =>
            identifier.Identifier.ValueText == field.Name &&
            SymbolEqualityComparer.Default.Equals(semanticModel.GetSymbolInfo(memberAccess).Symbol?.OriginalDefinition, field.OriginalDefinition),
        _ => false,
    };

    private static IOperation? ResolveDeclarationOperation(ISymbol symbol, SemanticModel? semanticModel)
    {
        foreach (var syntaxReference in symbol.DeclaringSyntaxReferences)
        {
            var syn = syntaxReference.GetSyntax();

            if (syn is VariableDeclaratorSyntax
                {
                    Initializer:
                    {
                        Value: var expr
                    }
                })
            {
                // Use the correct semantic model based on the syntax tree
                var targetSemanticModel = semanticModel?.Compilation.GetSemanticModel(expr.SyntaxTree);
                var operation = targetSemanticModel?.GetOperation(expr);

                if (operation is not null)
                {
                    return operation;
                }
            }
        }

        return null;
    }
}
