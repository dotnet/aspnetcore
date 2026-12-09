// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.AspNetCore.Components.Testing.Generators;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
internal class ServiceOverrideAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(
            DiagnosticDescriptors.MethodNotFound,
            DiagnosticDescriptors.NonConstantMethodName,
            DiagnosticDescriptors.MethodMustBeStatic,
            DiagnosticDescriptors.ServiceOverrideCapturesState);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
        context.RegisterSyntaxNodeAction(AnalyzeAttribute, SyntaxKind.Attribute);
    }

    // [ServiceOverride(typeof(T), "MethodName")] names the method like ConfigureServices(typeof(T), "MethodName").
    static void AnalyzeAttribute(SyntaxNodeAnalysisContext context)
    {
        var attribute = (AttributeSyntax)context.Node;
        if (GetSimpleName(attribute.Name) is not ("ServiceOverride" or "ServiceOverrideAttribute") ||
            attribute.ArgumentList is not { Arguments.Count: 2 } argumentList)
        {
            return;
        }

        var semanticModel = context.SemanticModel;
        if (semanticModel.GetSymbolInfo(attribute, context.CancellationToken).Symbol is not IMethodSymbol constructor ||
            constructor.ContainingType.ToDisplayString() != "Microsoft.AspNetCore.Components.Testing.Playwright.ServiceOverrideAttribute" ||
            argumentList.Arguments[0].Expression is not TypeOfExpressionSyntax typeOf ||
            semanticModel.GetTypeInfo(typeOf.Type, context.CancellationToken).Type is not { } overrideType ||
            semanticModel.GetConstantValue(argumentList.Arguments[1].Expression, context.CancellationToken).Value is not string methodName)
        {
            return;
        }

        CheckOverrideMethod(context, overrideType, methodName, attribute.GetLocation());
    }

    static string GetSimpleName(NameSyntax name) => name switch
    {
        QualifiedNameSyntax qualified => qualified.Right.Identifier.Text,
        AliasQualifiedNameSyntax aliasQualified => aliasQualified.Name.Identifier.Text,
        SimpleNameSyntax simple => simple.Identifier.Text,
        _ => "",
    };

    static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;

        // Fast path: check if the method name looks like ConfigureServices
        if (GetInvokedMethodName(invocation) != "ConfigureServices")
        {
            return;
        }

        var semanticModel = context.SemanticModel;
        var symbolInfo = semanticModel.GetSymbolInfo(invocation, context.CancellationToken);
        if (symbolInfo.Symbol is not IMethodSymbol method)
        {
            return;
        }

        // Only analyze ServerStartOptions.ConfigureServices calls
        if (method.Name != "ConfigureServices" ||
            method.ContainingType?.ToDisplayString() !=
                "Microsoft.AspNetCore.Components.Testing.Infrastructure.ServerStartOptions")
        {
            return;
        }

        // Skip calls within ServerStartOptions itself (generic → non-generic forwarding)
        var containingSymbol = semanticModel.GetEnclosingSymbol(
            invocation.SpanStart, context.CancellationToken);
        if (containingSymbol?.ContainingType?.ToDisplayString() ==
            "Microsoft.AspNetCore.Components.Testing.Infrastructure.ServerStartOptions")
        {
            return;
        }

        ITypeSymbol? overrideType = null;
        ExpressionSyntax? methodNameExpr = null;

        if (!method.IsGenericMethod && method.Parameters.Length == 1)
        {
            // ConfigureServices(Action<IServiceCollection>): the delegate runs in the app's process.
            if (semanticModel.GetOperation(invocation, context.CancellationToken) is IInvocationOperation { Arguments.Length: 1 } operation &&
                operation.Arguments[0].Value is IDelegateCreationOperation { Target: var target } &&
                GetCapturedState(target) is { } captured)
            {
                context.ReportDiagnostic(
                    Diagnostic.Create(
                        DiagnosticDescriptors.ServiceOverrideCapturesState,
                        target.Syntax.GetLocation(),
                        captured));
            }

            return;
        }

        if (method.IsGenericMethod && method.TypeArguments.Length == 1)
        {
            overrideType = method.TypeArguments[0];
            if (invocation.ArgumentList.Arguments.Count >= 1)
            {
                methodNameExpr = invocation.ArgumentList.Arguments[0].Expression;
            }
        }
        else if (!method.IsGenericMethod && method.Parameters.Length == 2)
        {
            if (invocation.ArgumentList.Arguments.Count >= 2)
            {
                var typeArg = invocation.ArgumentList.Arguments[0].Expression;
                if (typeArg is TypeOfExpressionSyntax typeOfExpr)
                {
                    var typeInfo = semanticModel.GetTypeInfo(
                        typeOfExpr.Type, context.CancellationToken);
                    overrideType = typeInfo.Type;
                }

                methodNameExpr = invocation.ArgumentList.Arguments[1].Expression;
            }
        }

        if (overrideType is null || methodNameExpr is null)
        {
            return;
        }

        // Resolve the method name constant
        var constantValue = semanticModel.GetConstantValue(
            methodNameExpr, context.CancellationToken);
        if (!constantValue.HasValue || constantValue.Value is not string methodName)
        {
            context.ReportDiagnostic(
                Diagnostic.Create(
                    DiagnosticDescriptors.NonConstantMethodName,
                    methodNameExpr.GetLocation()));
            return;
        }

        CheckOverrideMethod(context, overrideType, methodName, invocation.GetLocation());
    }

    // Reports a method that the app can't call as a service override.
    static void CheckOverrideMethod(SyntaxNodeAnalysisContext context, ITypeSymbol overrideType, string methodName, Location location)
    {
        // Look for ANY method with the given name and IServiceCollection parameter
        var candidates = overrideType.GetMembers(methodName)
            .OfType<IMethodSymbol>()
            .Where(m =>
                m.Parameters.Length == 1 &&
                m.Parameters[0].Type.ToDisplayString() ==
                    "Microsoft.Extensions.DependencyInjection.IServiceCollection")
            .ToList();

        if (candidates.Count == 0)
        {
            // Method not found at all
            context.ReportDiagnostic(
                Diagnostic.Create(
                    DiagnosticDescriptors.MethodNotFound,
                    location,
                    methodName,
                    overrideType.ToDisplayString()));
            return;
        }

        // Method found — check if it's static
        var targetMethod = candidates.FirstOrDefault(m => m.IsStatic);
        if (targetMethod is null)
        {
            // Method exists but is not static
            context.ReportDiagnostic(
                Diagnostic.Create(
                    DiagnosticDescriptors.MethodMustBeStatic,
                    location,
                    methodName,
                    overrideType.ToDisplayString()));
        }
    }

    // Describes the state that a delegate passed to ConfigureServices captures, or returns null if it captures none.
    static string? GetCapturedState(IOperation target)
    {
        switch (target)
        {
            case IMethodReferenceOperation { Instance: { } instance } methodReference:
                return instance is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance }
                    ? "'this'"
                    : $"the instance that '{methodReference.Method.Name}' is called on";

            case IAnonymousFunctionOperation { Symbol.IsStatic: false } lambda:
                var captured = new List<string>();
                foreach (var operation in lambda.Body.Descendants())
                {
                    var name = operation switch
                    {
                        IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } => "'this'",
                        ILocalReferenceOperation { Local: { IsConst: false } local } when !IsDeclaredIn(local, lambda.Syntax) => $"'{local.Name}'",
                        IParameterReferenceOperation { Parameter: var parameter } when !IsDeclaredIn(parameter, lambda.Syntax) => $"'{parameter.Name}'",
                        _ => null,
                    };

                    if (name is not null && !captured.Contains(name) && !IsInNameOf(operation, lambda))
                    {
                        captured.Add(name);
                    }
                }

                return captured.Count == 0 ? null : string.Join(", ", captured);

            default:
                return null;
        }
    }

    static bool IsDeclaredIn(ISymbol symbol, SyntaxNode node)
        => symbol.DeclaringSyntaxReferences.IsEmpty ||
            symbol.DeclaringSyntaxReferences.Any(reference => reference.SyntaxTree == node.SyntaxTree && node.Span.Contains(reference.Span));

    static bool IsInNameOf(IOperation operation, IOperation root)
    {
        for (var current = operation.Parent; current is not null && current != root; current = current.Parent)
        {
            if (current is INameOfOperation)
            {
                return true;
            }
        }

        return false;
    }

    static string GetInvokedMethodName(InvocationExpressionSyntax invocation)
    {
        switch (invocation.Expression)
        {
            case MemberAccessExpressionSyntax memberAccess:
                return memberAccess.Name switch
                {
                    GenericNameSyntax generic => generic.Identifier.Text,
                    IdentifierNameSyntax identifier => identifier.Identifier.Text,
                    _ => ""
                };
            case GenericNameSyntax generic:
                return generic.Identifier.Text;
            case IdentifierNameSyntax identifier:
                return identifier.Identifier.Text;
            default:
                return "";
        }
    }
}
