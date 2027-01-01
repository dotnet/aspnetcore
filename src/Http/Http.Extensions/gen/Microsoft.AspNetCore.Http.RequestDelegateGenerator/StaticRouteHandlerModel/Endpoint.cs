// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.AspNetCore.Analyzers.Infrastructure;
using Microsoft.AspNetCore.App.Analyzers.Infrastructure;
using Microsoft.AspNetCore.Http.RequestDelegateGenerator.StaticRouteHandlerModel.Emitters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.AspNetCore.Http.RequestDelegateGenerator.StaticRouteHandlerModel;

internal class Endpoint
{
    private readonly IAssemblySymbol _systemObjectAssembly;

    public Endpoint(IInvocationOperation operation, WellKnownTypes wellKnownTypes, SemanticModel semanticModel)
    {
        _systemObjectAssembly = wellKnownTypes.Get(SpecialType.System_Object).ContainingAssembly;
        Operation = operation;
        Location = GetLocation(operation);
#pragma warning disable RSEXPERIMENTAL002 // Experimental interceptable location API
        InterceptableLocation = semanticModel.GetInterceptableLocation((InvocationExpressionSyntax)operation.Syntax)!;
#pragma warning restore RSEXPERIMENTAL002
        HttpMethod = GetHttpMethod(operation);
        EmitterContext = new EmitterContext();

        if (!operation.TryGetRouteHandlerMethod(semanticModel, needsAccurateSignature: true, out var method))
        {
            Diagnostics.Add(Diagnostic.Create(DiagnosticDescriptors.UnableToResolveMethod, Operation.Syntax.GetLocation()));
            return;
        }

        Response = new EndpointResponse(method, wellKnownTypes);
        Response.EmitRequiredDiagnostics(Diagnostics, Operation.Syntax.GetLocation());
        foreach (var parameter in method.Parameters)
        {
            parameter.EmitRequiredDiagnostics(Diagnostics, Operation.Syntax.GetLocation());
        }
        if (Diagnostics.Count > 0)
        {
            return;
        }

        HandlerDelegateType = operation.GetRouteHandlerDelegateType(semanticModel);
        if (HandlerDelegateType is not { DelegateInvokeMethod: { } invokeMethod } ||
            !IsTypeAvailableInGeneratedCode(HandlerDelegateType, semanticModel.Compilation) ||
            (UsesDeclaredDelegateType && !CanEmitDeclaredDelegateType(HandlerDelegateType, semanticModel)) ||
            (HandlerDelegateType.CanBeReferencedByName && !semanticModel.Compilation.IsSymbolAccessibleWithin(HandlerDelegateType, semanticModel.Compilation.Assembly)) ||
            !AreHandlerTypesCompatible(invokeMethod.ReturnType, method.ReturnType, ignoreAllNullability: !UsesDeclaredDelegateType) ||
            invokeMethod.Parameters.Length != method.Parameters.Length ||
            method.Parameters.Where((parameter, index) =>
                parameter.RefKind != RefKind.None ||
                parameter.RefKind != invokeMethod.Parameters[index].RefKind ||
                !AreHandlerTypesCompatible(parameter.Type, invokeMethod.Parameters[index].Type, ignoreTopLevelNullability: true, ignoreAllNullability: !UsesDeclaredDelegateType)).Any())
        {
            Diagnostics.Add(Diagnostic.Create(DiagnosticDescriptors.UnableToResolveMethod, Operation.Syntax.GetLocation()));
            return;
        }

        IsAwaitable = Response?.IsAwaitable == true;
        IsAwaitableReturnPossiblyNull = Response is { IsAwaitable: true, WrappedResponseType.IsReferenceType: true } &&
            (Response.WrappedResponseType.NullableAnnotation == NullableAnnotation.Annotated ||
                HasMaybeNullReturn(invokeMethod) ||
                HasMaybeNullReturn(method));
        IsStringReturnPossiblyNull = Response?.ResponseType?.SpecialType == SpecialType.System_String &&
            (Response.ResponseType.NullableAnnotation == NullableAnnotation.Annotated ||
                (!Response.IsAwaitable && UsesDeclaredDelegateType && HasMaybeNullReturn(invokeMethod)));

        EmitterContext.HasResponseMetadata = Response is { } response && !(response.IsIResult || response.HasNoResponse);

        // NOTE: We set this twice. It is possible that we don't have any parameters so we
        //       want this to be true if the response type implements IEndpointMetadataProvider.
        //       Later on we set this to be true if the parameters or the response type
        //       implement the interface.
        EmitterContext.HasEndpointMetadataProvider = Response!.IsEndpointMetadataProvider;

        if (method.Parameters.Length == 0)
        {
            EmitterContext.RequiresLoggingHelper = false;
            return;
        }

        var parameters = new EndpointParameter[method.Parameters.Length];

        for (var i = 0; i < method.Parameters.Length; i++)
        {
            var parameterSymbol = method.Parameters[i];
            if (Diagnostics.Count > 0)
            {
                continue;
            }
            var parameter = new EndpointParameter(this, parameterSymbol, wellKnownTypes);

            switch (parameter.Source)
            {
                case EndpointParameterSource.BindAsync:
                    if (UsesDeclaredDelegateType &&
                        !AreHandlerTypesCompatible(parameter.UnwrapParameterType(), invokeMethod.Parameters[i].Type, ignoreTopLevelNullability: true))
                    {
                        Diagnostics.Add(Diagnostic.Create(DiagnosticDescriptors.UnableToResolveMethod, Operation.Syntax.GetLocation()));
                    }
                    switch (parameter.BindMethod)
                    {
                        case BindabilityMethod.IBindableFromHttpContext:
                        case BindabilityMethod.BindAsyncWithParameter:
                            NeedsParameterArray = true;
                            break;
                    }
                    break;
                case EndpointParameterSource.Unknown:
                    Diagnostics.Add(Diagnostic.Create(
                        DiagnosticDescriptors.UnableToResolveParameterDescriptor,
                        Operation.Syntax.GetLocation(),
                        parameter.SymbolName));
                    break;
            }

            parameters[i] = parameter;
        }

        Parameters = parameters;

        EmitterContext.RequiresLoggingHelper = !Parameters.All(parameter =>
            parameter is not null &&
            parameter.Source == EndpointParameterSource.SpecialType ||
            parameter is { IsArray: true, ElementType.SpecialType: SpecialType.System_String, Source: EndpointParameterSource.Query });
    }

    public string HttpMethod { get; }
    public bool IsAwaitable { get; set; }
    public bool IsAwaitableReturnPossiblyNull { get; }
    public bool IsStringReturnPossiblyNull { get; }
    public bool NeedsParameterArray { get; }
    public string? RoutePattern { get; }
    public EmitterContext EmitterContext { get; }
    public EndpointResponse? Response { get; }
    public INamedTypeSymbol? HandlerDelegateType { get; }
    public bool UsesDeclaredDelegateType => HandlerDelegateType is { CanBeReferencedByName: true } delegateType &&
        (delegateType is not { Name: "Func" or "Action", ContainingType: null, ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } ||
            !SymbolEqualityComparer.Default.Equals(delegateType.ContainingAssembly, _systemObjectAssembly));
    public EndpointParameter[] Parameters { get; } = Array.Empty<EndpointParameter>();
    public List<Diagnostic> Diagnostics { get; } = new List<Diagnostic>();

    public (string File, int LineNumber, int CharacterNumber) Location { get; }
#pragma warning disable RSEXPERIMENTAL002 // Experimental interceptable location API
    public InterceptableLocation InterceptableLocation { get; }
#pragma warning restore RSEXPERIMENTAL002
    public IInvocationOperation Operation { get; }

    public override bool Equals(object o) =>
        o is Endpoint other && InterceptableLocation == other.InterceptableLocation && SignatureEquals(this, other);

    public override int GetHashCode() =>
        HashCode.Combine(Location, GetSignatureHashCode(this));

    public static bool SignatureEquals(Endpoint a, Endpoint b)
    {
        if (!SymbolEqualityComparer.IncludeNullability.Equals(a.HandlerDelegateType, b.HandlerDelegateType) ||
            a.IsAwaitableReturnPossiblyNull != b.IsAwaitableReturnPossiblyNull ||
            a.IsStringReturnPossiblyNull != b.IsStringReturnPossiblyNull ||
            !string.Equals(a.Response?.WrappedResponseTypeDisplayName, b.Response?.WrappedResponseTypeDisplayName, StringComparison.Ordinal) ||
            !a.HttpMethod.Equals(b.HttpMethod, StringComparison.Ordinal) ||
            a.Parameters.Length != b.Parameters.Length)
        {
            return false;
        }

        for (var i = 0; i < a.Parameters.Length; i++)
        {
            if (!a.Parameters[i].Equals(b.Parameters[i]))
            {
                return false;
            }
        }

        return true;
    }

    public static int GetSignatureHashCode(Endpoint endpoint)
    {
        var hashCode = new HashCode();
        hashCode.Add(endpoint.HandlerDelegateType, SymbolEqualityComparer.IncludeNullability);
        hashCode.Add(endpoint.IsAwaitableReturnPossiblyNull);
        hashCode.Add(endpoint.IsStringReturnPossiblyNull);
        hashCode.Add(endpoint.Response?.WrappedResponseTypeDisplayName);
        hashCode.Add(endpoint.HttpMethod);

        foreach (var parameter in endpoint.Parameters)
        {
            hashCode.Add(parameter);
        }

        return hashCode.ToHashCode();
    }

    private static bool AreHandlerTypesCompatible(ITypeSymbol type, ITypeSymbol otherType, bool ignoreTopLevelNullability = false, bool ignoreAllNullability = false)
    {
        if (ignoreAllNullability)
        {
            return SymbolEqualityComparer.Default.Equals(type, otherType);
        }

        // Treat oblivious and nonnullable annotations alike, but preserve explicit nested nullable annotations.
        if (!SymbolEqualityComparer.Default.Equals(type, otherType) ||
            (!ignoreTopLevelNullability &&
                (type.NullableAnnotation == NullableAnnotation.Annotated) != (otherType.NullableAnnotation == NullableAnnotation.Annotated)))
        {
            return false;
        }

        return (type, otherType) switch
        {
            (IArrayTypeSymbol array, IArrayTypeSymbol otherArray) => AreHandlerTypesCompatible(array.ElementType, otherArray.ElementType),
            (INamedTypeSymbol named, INamedTypeSymbol otherNamed) =>
                (named.ContainingType is null || AreHandlerTypesCompatible(named.ContainingType, otherNamed.ContainingType!)) &&
                !named.TypeArguments.Where((argument, index) => !AreHandlerTypesCompatible(argument, otherNamed.TypeArguments[index])).Any(),
            _ => true,
        };
    }

    private bool CanEmitDeclaredDelegateType(INamedTypeSymbol delegateType, SemanticModel semanticModel)
    {
        var displayFormat = EmitterConstants.DisplayFormat.WithMiscellaneousOptions(
            EmitterConstants.DisplayFormat.MiscellaneousOptions | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);
        var typeSyntax = SyntaxFactory.ParseTypeName(delegateType.ToDisplayString(displayFormat));
        // A global-qualified name can be ambiguous, or bind to a different assembly than an extern-alias-qualified handler.
        var emittedType = semanticModel.GetSpeculativeTypeInfo(Operation.Syntax.SpanStart, typeSyntax, SpeculativeBindingOption.BindAsTypeOrNamespace).Type;
        return SymbolEqualityComparer.Default.Equals(delegateType, emittedType);
    }

    private static bool IsTypeAvailableInGeneratedCode(ITypeSymbol type, Compilation compilation) => type switch
    {
        ITypeParameterSymbol => false,
        IArrayTypeSymbol array => IsTypeAvailableInGeneratedCode(array.ElementType, compilation),
        INamedTypeSymbol named => !named.IsFileLocal &&
            !IsFromAliasOnlyReference(named.ContainingAssembly, compilation) &&
            (named.ContainingType is null || IsTypeAvailableInGeneratedCode(named.ContainingType, compilation)) &&
            named.TypeArguments.All(t => IsTypeAvailableInGeneratedCode(t, compilation)),
        _ => true,
    };

    private static bool IsFromAliasOnlyReference(IAssemblySymbol? assembly, Compilation compilation) =>
        assembly is not null &&
        !SymbolEqualityComparer.Default.Equals(assembly, compilation.Assembly) &&
        compilation.GetMetadataReference(assembly) is { Properties.Aliases: { IsDefaultOrEmpty: false } aliases } &&
        !aliases.Contains("global", StringComparer.Ordinal);

    internal static bool HasMaybeNullReturn(IMethodSymbol method) =>
        HasCodeAnalysisAttribute(method.GetReturnTypeAttributes(), "MaybeNullAttribute");

    internal static bool HasDisallowNullParameter(IParameterSymbol parameter) =>
        HasCodeAnalysisAttribute(parameter.GetAttributes(), "DisallowNullAttribute");

    private static bool HasCodeAnalysisAttribute(ImmutableArray<AttributeData> attributes, string attributeName) =>
        attributes.Any(attribute =>
            attribute.AttributeClass is
            {
                Name: var name,
                ContainingNamespace:
                {
                    Name: "CodeAnalysis",
                    ContainingNamespace:
                    {
                        Name: "Diagnostics",
                        ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true }
                    }
                }
            } && name == attributeName);

    private static (string, int, int) GetLocation(IInvocationOperation operation)
    {
        // The invocation expression consists of two properties:
        // - Expression: which is a `MemberAccessExpressionSyntax` that represents the method being invoked.
        // - ArgumentList: the list of arguments being invoked.
        // Here, we resolve the `MemberAccessExpressionSyntax` to get the location of the method being invoked.
        var memberAccessorExpression = ((MemberAccessExpressionSyntax)((InvocationExpressionSyntax)operation.Syntax).Expression);
        // The `MemberAccessExpressionSyntax` in turn includes three properties:
        // - Expression: the expression that is being accessed.
        // - OperatorToken: the operator token, typically the dot separate.
        // - Name: the name of the member being accessed, typically `MapGet` or `MapPost`, etc.
        // Here, we resolve the `Name` to extract the location of the method being invoked.
        var invocationNameSpan = memberAccessorExpression.Name.Span;
        // Resolve LineSpan associated with the name span so we can resolve the line and character number.
        var lineSpan = operation.Syntax.SyntaxTree.GetLineSpan(invocationNameSpan);
        // Resolve the filepath of the invocation while accounting for source mapped paths.
        var filePath = operation.Syntax.SyntaxTree.GetInterceptorFilePath(operation.SemanticModel?.Compilation.Options.SourceReferenceResolver);
        // LineSpan.LinePosition is 0-indexed, but we want to display 1-indexed line and character numbers in the interceptor attribute.
        return (filePath, lineSpan.StartLinePosition.Line + 1, lineSpan.StartLinePosition.Character + 1);
    }

    private static string GetHttpMethod(IInvocationOperation operation)
    {
        var syntax = (InvocationExpressionSyntax)operation.Syntax;
        var expression = (MemberAccessExpressionSyntax)syntax.Expression;
        var name = (IdentifierNameSyntax)expression.Name;
        var identifier = name.Identifier;
        return identifier.ValueText;
    }
}
