// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

#nullable enable

namespace Microsoft.AspNetCore.Components.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class JsInteropInteractiveRenderAnalyzer : DiagnosticAnalyzer
{
    private const int MaxNestedMethodDepth = 2;
    private const string RenderFragmentMetadataName = ComponentsApi.AssemblyName + ".RenderFragment";
    private const string TemplatedRenderFragmentMetadataName = RenderFragmentMetadataName + "`1";
    private static readonly string[] JSInteropParts = new[] { "JSInterop", "Microsoft", };

    // Types in Microsoft.JSInterop whose methods call into JavaScript. Other JSInterop APIs, such as DotNetObjectReference, do not.
    private static readonly HashSet<string> JSInteropCallTypeNames = new(StringComparer.Ordinal)
    {
        "IJSRuntime",
        "IJSInProcessRuntime",
        "JSRuntime",
        "JSInProcessRuntime",
        "JSRuntimeExtensions",
        "JSInProcessRuntimeExtensions",
        "IJSObjectReference",
        "IJSInProcessObjectReference",
        "JSObjectReference",
        "JSInProcessObjectReference",
        "JSObjectReferenceExtensions",
        "JSInProcessObjectReferenceExtensions",
        "IJSStreamReference",
        "JSStreamReference",
    };

    // Methods that invoke their delegate arguments before they return or, for Dispatcher, on the renderer's context during the same render.
    // Null method names mean that every method of the type invokes its delegate parameters. Delegates passed to other methods
    // outside the analyzed source are assumed to be stored, not invoked.
    private static readonly (string TypeMetadataName, string[]? MethodNames)[] ImmediateDelegateInvokers = new (string, string[]?)[]
    {
        // RenderTreeBuilder.AddAttribute also takes delegates, but stores them as event handlers.
        (ComponentsApi.RenderTreeBuilder.MetadataName, new[] { "AddContent" }),
        (ComponentsApi.ComponentBase.MetadataName, new[] { "InvokeAsync" }),
        (ComponentsApi.Dispatcher.MetadataName, new[] { "InvokeAsync" }),
        ("System.Collections.Generic.List`1", null),
        ("System.Array", null),
        ("System.Threading.Tasks.Parallel", null),
    };

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DiagnosticDescriptors.JsInteropUsageWithoutIsInteractiveCheck);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);

        context.RegisterCompilationStartAction(static context =>
        {
            var availableTypes = new Dictionary<string, INamedTypeSymbol?>()
            {
                {
                    ComponentsApi.ComponentBase.MetadataName,
                    context.Compilation.GetTypeByMetadataName(ComponentsApi.ComponentBase.MetadataName)
                },
                {
                    ComponentsApi.JSInteropRuntime.MetadataName,
                    context.Compilation.GetTypeByMetadataName(ComponentsApi.JSInteropRuntime.MetadataName)
                },
                {
                    ComponentsApi.JSObjectReference.MetadataName,
                    context.Compilation.GetTypeByMetadataName(ComponentsApi.JSObjectReference.MetadataName)
                },
                {
                    ComponentsApi.RendererInfo.MetadataName,
                    context.Compilation.GetTypeByMetadataName(ComponentsApi.RendererInfo.MetadataName)
                },
                {
                    ComponentsApi.RenderTreeBuilder.MetadataName,
                    context.Compilation.GetTypeByMetadataName(ComponentsApi.RenderTreeBuilder.MetadataName)
                },
                {
                    ComponentsApi.EventCallbackFactory.MetadataName,
                    context.Compilation.GetTypeByMetadataName(ComponentsApi.EventCallbackFactory.FullTypeName)
                },
                {
                    RenderFragmentMetadataName,
                    context.Compilation.GetTypeByMetadataName(RenderFragmentMetadataName)
                },
                {
                    TemplatedRenderFragmentMetadataName,
                    context.Compilation.GetTypeByMetadataName(TemplatedRenderFragmentMetadataName)
                }
            };

            if (availableTypes[ComponentsApi.ComponentBase.MetadataName] is null
                || availableTypes[ComponentsApi.JSInteropRuntime.MetadataName] is null
                || availableTypes[ComponentsApi.JSObjectReference.MetadataName] is null
                )
            {
                return;
            }

            if (context.Compilation.GetTypeByMetadataName(ComponentsApi.WebViewManager.MetadataName) is not null)
            {
                // Blazor Hybrid components render only in a WebViewRenderer, which is always interactive and never prerenders.
                return;
            }

            var renderModeFacts = new ComponentRenderModeFacts(context.Compilation);

            var immediateDelegateInvokers = new Dictionary<INamedTypeSymbol, string[]?>(SymbolEqualityComparer.Default);
            foreach (var (typeMetadataName, methodNames) in ImmediateDelegateInvokers)
            {
                if (context.Compilation.GetTypeByMetadataName(typeMetadataName) is INamedTypeSymbol invokerType)
                {
                    immediateDelegateInvokers[invokerType] = methodNames;
                }
            }

            context.RegisterOperationBlockAction(context =>
            {
                if (context.OwningSymbol is IMethodSymbol owningMethod
                    && (IsImplementationOfNotSafeMethod(owningMethod, availableTypes)
                        || ComponentFacts.IsBuildRenderTree(owningMethod, availableTypes[ComponentsApi.ComponentBase.MetadataName]))
                    && !renderModeFacts.NeverPrerenders(owningMethod.ContainingType, context.CancellationToken))
                {
                    foreach (var childBlock in context.OperationBlocks)
                    {
                        // Should be one but could be more than one if there are multiple partial class definitions.
                        AnalyzeOperationsTree(childBlock, new JSInteropAnalyzerState(context, availableTypes, immediateDelegateInvokers));
                    }
                }
            });
        });
    }

    private static bool IsImplementationOfNotSafeMethod(IMethodSymbol methodSymbol, Dictionary<string, INamedTypeSymbol?> availableTypes)
    {
        if ((methodSymbol.Name == "OnInitialized" || methodSymbol.Name == "OnInitializedAsync"
            || methodSymbol.Name == "OnParametersSet" || methodSymbol.Name == "OnParametersSetAsync")
            && methodSymbol.IsOverride)
        {
            return ComponentFacts.IsComponentBase(methodSymbol.ContainingType, availableTypes[ComponentsApi.ComponentBase.MetadataName]!);
        }
        return false;
    }

    private static void AnalyzeOperationsTree(IOperation operation, JSInteropAnalyzerState state)
    {
        if (operation is IVariableDeclarationOperation variableDeclaration)
        {
            // Check if `RendererInfo.IsInteractive` is used in a boolean expression before if statement checking it.
            // Also check for JSInterop calls in a ternary operator.
            foreach (var declarator in variableDeclaration.Declarators)
            {
                AnalyzeDeclaration(declarator, state);
            }
        }
        else if (operation is IAssignmentOperation assignment)
        {
            // Check if the assignment is assigning the value of `RendererInfo.IsInteractive` to a local variable.
            AnalyzeAssignment(assignment, state);
        }
        else if (operation is IConditionalOperation condition)
        {
            // Check if the condition is checking `RendererInfo.IsInteractive` or a local variable that has been assigned the value of `RendererInfo.IsInteractive`.
            AnalyzeCondition(condition, state);
        }
        else if (operation is IBinaryOperation binary && IsShortCircuit(binary))
        {
            AnalyzeShortCircuit(binary, state);
        }
        else if (operation is ITryOperation tryOperation)
        {
            AnalyzeTry(tryOperation, state);
        }
        else if (operation is IInvocationOperation invocation)
        {
            // Analyze if we have JSInterop calls.
            AnalyzeInvocation(invocation, state);
        }
        else if (operation is IObjectCreationOperation objectCreation)
        {
            // Constructors are not analyzed, so delegates passed to them are assumed to be stored.
            AnalyzeArguments(objectCreation.Arguments, state);
            if (objectCreation.Initializer is not null)
            {
                AnalyzeOperationsTree(objectCreation.Initializer, state);
            }
        }
        else if (operation is ILocalFunctionOperation || operation is IAnonymousFunctionOperation)
        {
            // Local function and lambda bodies run only when invoked, so they are analyzed where they are invoked, not where they are declared.
            return;
        }
        else if (operation is IReturnOperation { ReturnedValue: { } returnedValue } && state.ReturnedDelegates is { } returnedDelegates)
        {
            AnalyzeReturn(returnedValue, state, returnedDelegates);
        }
        else
        {
            // Expression statements, blocks, switch, cases etc. that have children.
            // During source-build, we use newer version of Microsoft.CodeAnalysis which obsoletes Children and provide an alternative.
            // However, for normal builds, we use MS.CA 3.3.1 which doesn't obsolete Children and doesn't have an alternative.
            // We suppress the warning for source-builds for now.
#pragma warning disable CS0618
            foreach (var childOperation in operation.Children)
#pragma warning restore CS0618
            {
                if (childOperation is IBlockOperation && operation is not (IBlockOperation or IMethodBodyOperation))
                {
                    // For nested blocks, we don't want to mix variables between same level blocks. Each will have their own scoped list of variables.
                    // Also check for `RendererInfo.IsInteractive` becomes independent in each nested block. Only inherited from parent block.
                    AnalyzeOperationsTree(childOperation, state.Clone());
                }
                else
                {
                    AnalyzeOperationsTree(childOperation, state);
                }
            }
        }
    }

    private static void AnalyzeDeclaration(IVariableDeclaratorOperation declarator, JSInteropAnalyzerState state)
    {
        if (declarator.Initializer?.Value is IOperation value)
        {
            AnalyzeAssignedValue(declarator.Symbol, value, state);
        }
    }

    private static void AnalyzeAssignment(IAssignmentOperation assignment, JSInteropAnalyzerState state)
    {
        AnalyzeAssignedValue(GetReferencedLocalOrParameter(assignment.Target), assignment.Value, state,
            allowAlias: assignment is ISimpleAssignmentOperation);
    }

    private static void AnalyzeAssignedValue(ISymbol? assignedLocal, IOperation value, JSInteropAnalyzerState state, bool allowAlias = true)
    {
        var delegates = AnalyzeValue(value, state);
        if (assignedLocal is not null)
        {
            if (delegates.IsEmpty)
            {
                state.StoredDelegates.Remove(assignedLocal);
            }
            else
            {
                state.StoredDelegates[assignedLocal] = delegates;
            }
        }

        if (assignedLocal is ILocalSymbol local)
        {
            if (allowAlias && OperationChecksIsInteractive(value, state, negated: false))
            {
                state.SymbolChecks.Add(local);
            }
            else
            {
                state.SymbolChecks.Remove(local);
            }
        }
    }

    private static void AnalyzeCondition(IConditionalOperation condition, JSInteropAnalyzerState state)
    {
        AnalyzeOperationsTree(condition.Condition, state);

        var trueState = AnalyzeBranch(condition.WhenTrue, negated: false);
        var falseState = AnalyzeBranch(condition.WhenFalse, negated: true);

        if (trueState is not null && falseState is not null)
        {
            trueState.SymbolChecks.IntersectWith(falseState.SymbolChecks);
            trueState.IsInteractiveChecked &= falseState.IsInteractiveChecked;
        }

        if ((trueState ?? falseState) is { } completingState)
        {
            state.SymbolChecks = completingState.SymbolChecks;
            state.IsInteractiveChecked = completingState.IsInteractiveChecked;
        }

        JSInteropAnalyzerState? AnalyzeBranch(IOperation? branch, bool negated)
        {
            if (condition.Condition.ConstantValue is { HasValue: true, Value: bool constant } && constant == negated)
            {
                return null;
            }

            var branchState = state.Clone();
            branchState.UpdateIsInteractiveChecked(OperationChecksIsInteractive(condition.Condition, state, negated));
            if (branch is null)
            {
                return branchState;
            }

            AnalyzeOperationsTree(branch, branchState);
            return ConditionBlockReturnsOnIsInteractive(branch) ? null : branchState;
        }
    }

    private static bool IsShortCircuit(IBinaryOperation binary) =>
        binary.OperatorMethod is null &&
        binary.OperatorKind is BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr;

    private static void AnalyzeShortCircuit(IBinaryOperation binary, JSInteropAnalyzerState state)
    {
        AnalyzeOperationsTree(binary.LeftOperand, state);
        var negated = binary.OperatorKind == BinaryOperatorKind.ConditionalOr;
        if (binary.LeftOperand.ConstantValue is { HasValue: true, Value: bool constant })
        {
            if (constant != negated)
            {
                AnalyzeOperationsTree(binary.RightOperand, state);
            }

            return;
        }

        var rightState = state.Clone();
        rightState.UpdateIsInteractiveChecked(OperationChecksIsInteractive(binary.LeftOperand, state, negated));
        AnalyzeOperationsTree(binary.RightOperand, rightState);
        state.SymbolChecks.IntersectWith(rightState.SymbolChecks);
    }

    private static void AnalyzeTry(ITryOperation tryOperation, JSInteropAnalyzerState state)
    {
        var bodyState = state.Clone();
        AnalyzeOperationsTree(tryOperation.Body, bodyState);
        var isInteractiveChecked = IsCheckedOrNeverCompletes(tryOperation.Body, bodyState);

        // An exception can enter a catch handler before any statement of the try body completes, so handlers start from the state before the try.
        foreach (var catchClause in tryOperation.Catches)
        {
            var catchState = state.Clone();
            if (catchClause.Filter is not null)
            {
                AnalyzeOperationsTree(catchClause.Filter, catchState);
            }

            AnalyzeOperationsTree(catchClause.Handler, catchState);
            isInteractiveChecked = isInteractiveChecked && IsCheckedOrNeverCompletes(catchClause.Handler, catchState);
        }

        if (tryOperation.Finally is not null)
        {
            AnalyzeOperationsTree(tryOperation.Finally, state.Clone());
        }

        state.UpdateIsInteractiveChecked(isInteractiveChecked);
    }

    private static bool IsCheckedOrNeverCompletes(IOperation path, JSInteropAnalyzerState pathState)
    {
        return pathState.IsInteractiveChecked || ConditionBlockReturnsOnIsInteractive(path);
    }

    /// <summary>
    /// Analyze condition operation for checks of `RendererInfo.IsInteractive` or local variables that have been assigned the value of condition using `RendererInfo.IsInteractive`.
    /// </summary>
    private static bool OperationChecksIsInteractive(IOperation operation, JSInteropAnalyzerState state, bool negated)
    {
        if (operation is IPropertyReferenceOperation propertyReference
            && IsPropertyRenderInfoInteractive(propertyReference.Property, state.AvailableTypes))
        {
            return !negated;
        }
        else if (operation is ILocalReferenceOperation localReference
            && state.SymbolChecks.Contains(localReference.Local))
        {
            return !negated;
        }
        else if (operation is IUnaryOperation unaryOperation
            && unaryOperation.OperatorKind == UnaryOperatorKind.Not)
        {
            return OperationChecksIsInteractive(unaryOperation.Operand, state, !negated);
        }
        else if (operation is IBinaryOperation equalityOperation
            && TryGetComparisonToBooleanConstant(equalityOperation, out var comparedOperation, out var comparisonNegates))
        {
            return OperationChecksIsInteractive(comparedOperation, state, negated != comparisonNegates);
        }
        // This analyzer builds against Microsoft.CodeAnalysis 3.3.1 to support VS 2019, which predates C# 9 patterns.
        // `is not true` and `is not false` therefore cannot be matched and are not treated as IsInteractive checks.
        else if (operation is IIsPatternOperation isPatternOperation
            && isPatternOperation.Pattern is IConstantPatternOperation constantPattern
            && constantPattern.Value.ConstantValue.HasValue
            && constantPattern.Value.ConstantValue.Value is bool patternConstant)
        {
            return OperationChecksIsInteractive(isPatternOperation.Value, state, negated != !patternConstant);
        }
        else if (operation is IBinaryOperation binaryOperation && IsShortCircuit(binaryOperation))
        {
            var leftChecks = OperationChecksIsInteractive(binaryOperation.LeftOperand, state, negated);
            var rightChecks = OperationChecksIsInteractive(binaryOperation.RightOperand, state, negated);
            return (binaryOperation.OperatorKind == BinaryOperatorKind.ConditionalAnd) != negated
                ? leftChecks || rightChecks
                : leftChecks && rightChecks;
        }
        return false;
    }

    /// <summary>
    /// Match `operand == true`, `operand != false` and their negating forms, with the constant on either side.
    /// </summary>
    private static bool TryGetComparisonToBooleanConstant(IBinaryOperation equalityOperation, out IOperation comparedOperation, out bool comparisonNegates)
    {
        comparedOperation = equalityOperation;
        comparisonNegates = false;
        if (equalityOperation.OperatorKind != BinaryOperatorKind.Equals && equalityOperation.OperatorKind != BinaryOperatorKind.NotEquals)
        {
            return false;
        }

        bool constant;
        if (equalityOperation.RightOperand.ConstantValue is { HasValue: true, Value: bool rightConstant })
        {
            comparedOperation = equalityOperation.LeftOperand;
            constant = rightConstant;
        }
        else if (equalityOperation.LeftOperand.ConstantValue is { HasValue: true, Value: bool leftConstant })
        {
            comparedOperation = equalityOperation.RightOperand;
            constant = leftConstant;
        }
        else
        {
            return false;
        }

        comparisonNegates = constant == (equalityOperation.OperatorKind == BinaryOperatorKind.NotEquals);
        return true;
    }

    /// <summary>
    /// Check if the block of code returns when `RendererInfo.IsInteractive` is checked. If it does, then we mark that the required check has been made for all subsequent code paths.
    /// </summary>
    private static bool ConditionBlockReturnsOnIsInteractive(IOperation operation)
    {
        if (operation.Syntax is StatementSyntax statementSyntax
            && operation.SemanticModel is SemanticModel semanticModel)
        {
            var controlFlow = semanticModel.AnalyzeControlFlow(statementSyntax);
            if (controlFlow.Succeeded)
            {
                return !controlFlow.EndPointIsReachable;
            }
        }

        return OperationAlwaysTerminates(operation);
    }

    private static bool OperationAlwaysTerminates(IOperation operation)
    {
        // A throw expression in a conditional expression is converted to the type of the other branch.
        while (operation is IConversionOperation conversion)
        {
            operation = conversion.Operand;
        }

        if (operation is IReturnOperation || operation is IThrowOperation)
        {
            return true;
        }

        if (operation is IBlockOperation blockOperation)
        {
            foreach (var childOperation in blockOperation.Operations)
            {
                if (OperationAlwaysTerminates(childOperation))
                {
                    return true;
                }
            }

            return false;
        }

        if (operation is IConditionalOperation conditionalOperation
            && conditionalOperation.WhenFalse is not null)
        {
            return OperationAlwaysTerminates(conditionalOperation.WhenTrue)
                && OperationAlwaysTerminates(conditionalOperation.WhenFalse);
        }

        return false;
    }

    private static bool IsPropertyRenderInfoInteractive(IPropertySymbol propertyReference, Dictionary<string, INamedTypeSymbol?> availableTypes)
    {
        return propertyReference.Name == "IsInteractive" &&
            SymbolEqualityComparer.Default.Equals(propertyReference.ContainingType, availableTypes[ComponentsApi.RendererInfo.MetadataName]);
    }

    private static bool IsInJSInteropNamespace(INamespaceSymbol symbol)
    {
        var @namespace = symbol;
        for (var i = 0; i < JSInteropParts.Length; i++)
        {
            if (@namespace == null || !string.Equals(JSInteropParts[i], @namespace.Name, StringComparison.Ordinal))
            {
                return false;
            }

            @namespace = @namespace.ContainingNamespace;
        }

        return @namespace.IsGlobalNamespace;
    }

    private static bool IsJSInteropInvocation(IInvocationOperation invocation)
    {
        var containingType = invocation.TargetMethod.ContainingType;
        return JSInteropCallTypeNames.Contains(containingType.Name)
            && IsInJSInteropNamespaceOrNested(containingType.ContainingNamespace);
    }

    private static bool IsInJSInteropNamespaceOrNested(INamespaceSymbol? containingNamespace)
    {
        while (containingNamespace is not null)
        {
            if (IsInJSInteropNamespace(containingNamespace))
            {
                return true;
            }
            containingNamespace = containingNamespace.ContainingNamespace;
        }
        return false;
    }

    private static ImmutableArray<DelegateValue> AnalyzeInvocation(IInvocationOperation invocation, JSInteropAnalyzerState state)
    {
        var receiverDelegates = invocation.Instance is not null ? AnalyzeValue(invocation.Instance, state) : ImmutableArray<DelegateValue>.Empty;
        if (TryAnalyzeRenderTreeCallbackRegistration(invocation, state))
        {
            return ImmutableArray<DelegateValue>.Empty;
        }

        if (!state.IsInteractiveChecked && IsJSInteropInvocation(invocation))
        {
            state.BlockContext.ReportDiagnostic(Diagnostic.Create(
                    DiagnosticDescriptors.JsInteropUsageWithoutIsInteractiveCheck,
                    invocation.Syntax.GetLocation(),
                    invocation.TargetMethod.Name));
        }

        var delegates = AnalyzeArguments(invocation.Arguments, state);
        if (IsImmediateDelegateInvoker(invocation.TargetMethod, state))
        {
            if (delegates is not null)
            {
                var rendersReturnedFragment = invocation.TargetMethod.Name == "AddContent" && invocation.TargetMethod.IsGenericMethod
                    && SymbolEqualityComparer.Default.Equals(invocation.TargetMethod.ContainingType, state.AvailableTypes[ComponentsApi.RenderTreeBuilder.MetadataName]);
                foreach (var argument in delegates.Values)
                {
                    var returned = AnalyzeInvokedDelegates(argument, state);
                    if (rendersReturnedFragment)
                    {
                        AnalyzeInvokedDelegates(returned, state);
                    }
                }
            }

            return ImmutableArray<DelegateValue>.Empty;
        }

        if (invocation.TargetMethod.MethodKind == MethodKind.DelegateInvoke)
        {
            if (invocation.Instance is IConditionalAccessInstanceOperation)
            {
                receiverDelegates = FindStoredDelegates(GetConditionalAccessReceiver(invocation), state);
            }

            return AnalyzeInvokedDelegates(receiverDelegates, state);
        }

        if (state.CurrentDepth < MaxNestedMethodDepth
            && state.BlockContext.OwningSymbol is IMethodSymbol methodSymbol
            && ComponentFacts.IsComponentBase(methodSymbol.ContainingType, state.AvailableTypes[ComponentsApi.ComponentBase.MetadataName]))
        {
            return AnalyzeMethodReference(invocation.TargetMethod, state, delegates);
        }

        return ImmutableArray<DelegateValue>.Empty;
    }

    /// <summary>
    /// Analyze argument evaluation and collect delegate arguments separately from their execution.
    /// </summary>
    private static Dictionary<ISymbol, ImmutableArray<DelegateValue>>? AnalyzeArguments(ImmutableArray<IArgumentOperation> arguments, JSInteropAnalyzerState state)
    {
        Dictionary<ISymbol, ImmutableArray<DelegateValue>>? delegates = null;
        foreach (var argument in arguments)
        {
            var parameter = argument.Parameter;
            ImmutableArray<DelegateValue> argumentDelegates;
            if (argument.ArgumentKind == ArgumentKind.ParamArray
                && argument.Value is IArrayCreationOperation { Initializer: { } paramsInitializer })
            {
                argumentDelegates = ImmutableArray<DelegateValue>.Empty;
                foreach (var element in paramsInitializer.ElementValues)
                {
                    argumentDelegates = argumentDelegates.AddRange(AnalyzeValue(element, state));
                }
            }
            else
            {
                argumentDelegates = AnalyzeValue(argument.Value, state);
            }

            if ((parameter?.RefKind == RefKind.Ref || parameter?.RefKind == RefKind.Out)
                && argument.Value is ILocalReferenceOperation localReference)
            {
                state.SymbolChecks.Remove(localReference.Local);
            }
            else if (!argumentDelegates.IsEmpty && parameter is not null && IsDelegateParameter(parameter))
            {
                delegates ??= new(SymbolEqualityComparer.Default);
                delegates[parameter.OriginalDefinition] = argumentDelegates;
            }
        }

        return delegates;
    }

    private static bool IsImmediateDelegateInvoker(IMethodSymbol method, JSInteropAnalyzerState state)
    {
        return state.ImmediateDelegateInvokers.TryGetValue(method.ContainingType.OriginalDefinition, out var methodNames)
            && (methodNames is null || Array.IndexOf(methodNames, method.Name) >= 0);
    }

    private static bool IsDelegateParameter(IParameterSymbol? parameter)
    {
        // The declared type excludes generic values such as AddContent<TValue>'s value, which is passed to the fragment rather than invoked.
        var parameterType = parameter?.OriginalDefinition.Type;
        if (parameterType is IArrayTypeSymbol arrayType)
        {
            parameterType = arrayType.ElementType;
        }

        return parameterType?.TypeKind == TypeKind.Delegate;
    }

    private static ImmutableArray<DelegateValue> AnalyzeValue(IOperation value, JSInteropAnalyzerState state)
    {
        value = UnwrapConversion(value);
        if (value is IDelegateCreationOperation { Target: var target })
        {
            if (target is IMethodReferenceOperation { Instance: { } receiver })
            {
                AnalyzeOperationsTree(receiver, state);
            }

            return ImmutableArray.Create(new DelegateValue(target));
        }

        if (value is IInvocationOperation invocation)
        {
            return AnalyzeInvocation(invocation, state);
        }

        AnalyzeOperationsTree(value, state);
        return FindStoredDelegates(value, state);
    }

    private static void AnalyzeReturn(IOperation value, JSInteropAnalyzerState state, List<DelegateValue> returnedDelegates)
    {
        var delegates = AnalyzeValue(value, state);
        if (delegates.IsEmpty)
        {
            return;
        }

        // Keep bindings from the frame that is exiting, not from scopes that are still live at invocation.
        ImmutableDictionary<ISymbol, ImmutableArray<DelegateValue>>.Builder? captures = null;
        foreach (var binding in state.StoredDelegates)
        {
            if (SymbolEqualityComparer.Default.Equals(binding.Key.ContainingSymbol, state.InvokedMethod))
            {
                captures ??= ImmutableDictionary.CreateBuilder<ISymbol, ImmutableArray<DelegateValue>>(SymbolEqualityComparer.Default);
                captures.Add(binding.Key, binding.Value);
            }
        }

        if (captures is null)
        {
            returnedDelegates.AddRange(delegates);
            return;
        }

        var bindings = captures.ToImmutable();
        foreach (var callback in delegates)
        {
            returnedDelegates.Add(new DelegateValue(callback.Target, callback.Captures is null ? bindings : bindings.SetItems(callback.Captures)));
        }
    }

    private static IOperation UnwrapConversion(IOperation value)
    {
        while (value is IConversionOperation conversion)
        {
            value = conversion.Operand;
        }

        return value;
    }

    private static ISymbol? GetReferencedLocalOrParameter(IOperation? operation)
    {
        return operation switch
        {
            ILocalReferenceOperation localReference => localReference.Local,
            IParameterReferenceOperation parameterReference => parameterReference.Parameter,
            _ => null,
        };
    }

    private static ImmutableArray<DelegateValue> FindStoredDelegates(IOperation? value, JSInteropAnalyzerState state)
    {
        return GetReferencedLocalOrParameter(value) is ISymbol delegateVariable
            && state.StoredDelegates.TryGetValue(delegateVariable, out var delegates)
            ? delegates
            : ImmutableArray<DelegateValue>.Empty;
    }

    private static IOperation? GetConditionalAccessReceiver(IInvocationOperation invocation)
    {
        for (var parent = invocation.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is IConditionalAccessOperation conditionalAccess)
            {
                return conditionalAccess.Operation;
            }
        }

        return null;
    }

    private static ImmutableArray<DelegateValue> AnalyzeInvokedDelegates(
        ImmutableArray<DelegateValue> invokedDelegates, JSInteropAnalyzerState state, bool isRenderTreeCallback = false)
    {
        if (state.CurrentDepth >= MaxNestedMethodDepth)
        {
            return ImmutableArray<DelegateValue>.Empty;
        }

        var returned = ImmutableArray<DelegateValue>.Empty;
        foreach (var invokedDelegate in invokedDelegates)
        {
            if (invokedDelegate.Target is IAnonymousFunctionOperation anonymousFunction)
            {
                var clonedState = state.CloneForInvocation(anonymousFunction.Symbol, invokedDelegate.Captures, incrementDepth: !isRenderTreeCallback);
                AnalyzeOperationsTree(anonymousFunction.Body, clonedState);
                returned = returned.AddRange(clonedState.GetReturnedDelegates());
            }
            else if (invokedDelegate.Target is IMethodReferenceOperation methodReference)
            {
                returned = returned.AddRange(AnalyzeMethodReference(methodReference.Method, state, invokedDelegate.Captures));
            }
        }

        return returned;
    }

    private static SemanticModel GetSemanticModel(SyntaxTree syntaxTree, JSInteropAnalyzerState state)
    {
        foreach (var operationBlock in state.BlockContext.OperationBlocks)
        {
            if (operationBlock.SemanticModel is SemanticModel semanticModel && semanticModel.SyntaxTree == syntaxTree)
            {
                return semanticModel;
            }
        }

        return state.BlockContext.Compilation.GetSemanticModel(syntaxTree);
    }

    private static ImmutableArray<DelegateValue> AnalyzeMethodReference(
        IMethodSymbol methodSymbol, JSInteropAnalyzerState state, IReadOnlyDictionary<ISymbol, ImmutableArray<DelegateValue>>? delegateArguments = null)
    {
        var returned = ImmutableArray<DelegateValue>.Empty;
        foreach (var syntaxRef in methodSymbol.DeclaringSyntaxReferences)
        {
            if (!state.BlockContext.Compilation.ContainsSyntaxTree(syntaxRef.SyntaxTree))
            {
                continue;
            }

            var syntaxNode = syntaxRef.GetSyntax(state.BlockContext.CancellationToken);
            var semanticModel = GetSemanticModel(syntaxNode.SyntaxTree, state);
            var methodOperation = syntaxNode switch
            {
                MethodDeclarationSyntax methodDeclaration => semanticModel.GetOperation(methodDeclaration),
                LocalFunctionStatementSyntax localFunctionDeclaration =>
                    semanticModel.GetOperation(localFunctionDeclaration) is ILocalFunctionOperation localFunction ? localFunction.Body : null,
                _ => null,
            };
            if (methodOperation is null)
            {
                continue;
            }
            var clonedState = state.CloneForInvocation(methodSymbol, delegateArguments);
            AnalyzeOperationsTree(methodOperation, clonedState);
            returned = returned.AddRange(clonedState.GetReturnedDelegates());
        }

        return returned;
    }

    /// <summary>
    /// Attribute and parameter callbacks registered on the render tree run when they are invoked, not while the tree is built.
    /// Their bodies are analyzed with the flow state where they are registered, and the registration itself is not treated as a call.
    /// </summary>
    private static bool TryAnalyzeRenderTreeCallbackRegistration(IInvocationOperation invocation, JSInteropAnalyzerState state)
    {
        var targetMethod = invocation.TargetMethod;
        if ((targetMethod.Name != "AddAttribute" && targetMethod.Name != "AddComponentParameter")
            || invocation.Arguments.Length < 3
            || !SymbolEqualityComparer.Default.Equals(targetMethod.ContainingType, state.AvailableTypes[ComponentsApi.RenderTreeBuilder.MetadataName]))
        {
            return false;
        }

        IOperation? name = null;
        IOperation? value = null;
        var callbacks = ImmutableArray<DelegateValue>.Empty;
        foreach (var argument in invocation.Arguments)
        {
            var argumentDelegates = AnalyzeValue(argument.Value, state);
            if (argument.Parameter?.Ordinal == 1)
            {
                name = argument.Value;
            }
            else if (argument.Parameter?.Ordinal == 2)
            {
                value = argument.Value;
                callbacks = argumentDelegates;
            }
        }

        if (value is null || (targetMethod.Name == "AddAttribute" && name is not null && IsInteractiveOnlyDomEventAttribute(name)))
        {
            return true;
        }

        var valueType = UnwrapConversion(value).Type as INamedTypeSymbol;
        var isTemplatedFragment = valueType is not null
            && SymbolEqualityComparer.Default.Equals(valueType.OriginalDefinition, state.AvailableTypes[TemplatedRenderFragmentMetadataName]);
        var registeredCallback = FindRegisteredCallback(value, state);
        if (registeredCallback is not null)
        {
            callbacks = ImmutableArray.Create(new DelegateValue(registeredCallback));
        }
        else if (!isTemplatedFragment && (valueType is null || !SymbolEqualityComparer.Default.Equals(valueType, state.AvailableTypes[RenderFragmentMetadataName])))
        {
            return true;
        }

        var returned = AnalyzeInvokedDelegates(callbacks, state, isRenderTreeCallback: registeredCallback is not null);
        if (isTemplatedFragment)
        {
            AnalyzeInvokedDelegates(returned, state, isRenderTreeCallback: registeredCallback is not null);
        }

        return true;
    }

    private static IOperation? FindRegisteredCallback(IOperation valueArgument, JSInteropAnalyzerState state)
    {
        IDelegateCreationOperation? delegateCreation = null;
        if (valueArgument is IInvocationOperation invocationOperation)
        {
            if (SymbolEqualityComparer.Default.Equals(invocationOperation.TargetMethod.ContainingType, state.AvailableTypes[ComponentsApi.EventCallbackFactory.MetadataName])
                && invocationOperation.TargetMethod.Name != "CreateBinder"
                && invocationOperation.Arguments.Length >= 2)
            {
                delegateCreation = invocationOperation.Arguments[1].Value as IDelegateCreationOperation;
            }
        }
        else if (valueArgument is IDelegateCreationOperation directDelegateCreation)
        {
            delegateCreation = directDelegateCreation;
        }
        else if (valueArgument is IConversionOperation conversionOperation
            && conversionOperation.Operand.Type is ITypeSymbol operandType
            && (operandType.TypeKind == TypeKind.Delegate
             || conversionOperation.Operand.Type.ContainingNamespace.ToString().StartsWith(ComponentsApi.AssemblyName, StringComparison.Ordinal)))
        {
            // If the value is a conversion operation, search if a delegate is created like RenderFragment or an EventCallback.
            // Multiple delegates at once shouldn't be possible.
            delegateCreation = FindFirstDelegateChild(conversionOperation.Operand);
        }

        return delegateCreation?.Target is IAnonymousFunctionOperation || delegateCreation?.Target is IMethodReferenceOperation
            ? delegateCreation.Target
            : null;
    }

    private static bool IsInteractiveOnlyDomEventAttribute(IOperation attributeNameOperation)
    {
        // Named "onsubmit" handlers are dispatched by static SSR form posts, where RendererInfo.IsInteractive is false.
        return attributeNameOperation.ConstantValue.HasValue
            && attributeNameOperation.ConstantValue.Value is string attributeName
            && attributeName.StartsWith("on", StringComparison.Ordinal)
            && !string.Equals(attributeName, "onsubmit", StringComparison.Ordinal);
    }

    /// <summary>
    /// Probe an operation for delegate creation. If found, return the first occurrence. Otherwise search only inside Conversion or Invocation operations.
    /// Should be more efficient than calling Descendants() and filtering for IDelegateCreationOperation, since we don't need to search inside all operations.
    /// </summary>
    private static IDelegateCreationOperation? FindFirstDelegateChild(IOperation currentOperation)
    {
        if (currentOperation is IDelegateCreationOperation delegateCreation)
        {
            return delegateCreation;
        }

        if (currentOperation is IArgumentOperation
            || currentOperation is IConversionOperation
            || currentOperation is IInvocationOperation)
        {
#pragma warning disable CS0618
            foreach (var child in currentOperation.Children)
#pragma warning restore CS0618
            {
                var result = FindFirstDelegateChild(child);
                if (result is not null)
                {
                    return result;
                }
            }
        }
        return null;
    }

    private readonly struct DelegateValue(IOperation target, ImmutableDictionary<ISymbol, ImmutableArray<DelegateValue>>? captures = null)
    {
        public IOperation Target { get; } = target;
        public ImmutableDictionary<ISymbol, ImmutableArray<DelegateValue>>? Captures { get; } = captures;
    }

    private class JSInteropAnalyzerState
    {
        public int CurrentDepth { get; set; }
        public bool IsInteractiveChecked { get; set; }
        public Dictionary<string, INamedTypeSymbol?> AvailableTypes { get; }
        public Dictionary<INamedTypeSymbol, string[]?> ImmediateDelegateInvokers { get; }
        public OperationBlockAnalysisContext BlockContext { get; }

        public HashSet<ILocalSymbol> SymbolChecks { get; set; } = new HashSet<ILocalSymbol>();

        // Delegates held by locals or parameters, keyed by the variable, analyzed where the variable is invoked.
        public Dictionary<ISymbol, ImmutableArray<DelegateValue>> StoredDelegates { get; private set; } = new(SymbolEqualityComparer.Default);
        public List<DelegateValue>? ReturnedDelegates { get; private set; }
        public IMethodSymbol? InvokedMethod { get; private set; }

        public JSInteropAnalyzerState(OperationBlockAnalysisContext blockContext, Dictionary<string, INamedTypeSymbol?> availableTypes, Dictionary<INamedTypeSymbol, string[]?> immediateDelegateInvokers)
        {
            BlockContext = blockContext;
            AvailableTypes = availableTypes;
            ImmediateDelegateInvokers = immediateDelegateInvokers;
        }

        public JSInteropAnalyzerState Clone()
        {
            return new JSInteropAnalyzerState(this.BlockContext, this.AvailableTypes, this.ImmediateDelegateInvokers)
            {
                CurrentDepth = this.CurrentDepth,
                IsInteractiveChecked = this.IsInteractiveChecked,
                SymbolChecks = new (this.SymbolChecks),
                StoredDelegates = new (this.StoredDelegates, SymbolEqualityComparer.Default),
                ReturnedDelegates = this.ReturnedDelegates,
                InvokedMethod = this.InvokedMethod
            };
        }

        public JSInteropAnalyzerState CloneForInvocation(
            IMethodSymbol method, IReadOnlyDictionary<ISymbol, ImmutableArray<DelegateValue>>? bindings, bool incrementDepth = true)
        {
            var state = Clone();
            if (incrementDepth)
            {
                state.CurrentDepth++;
            }

            if (bindings is not null)
            {
                foreach (var binding in bindings)
                {
                    state.StoredDelegates[binding.Key] = binding.Value;
                }
            }

            state.ReturnedDelegates = method.ReturnType.TypeKind == TypeKind.Delegate ? new() : null;
            state.InvokedMethod = method.OriginalDefinition;
            return state;
        }

        public ImmutableArray<DelegateValue> GetReturnedDelegates() =>
            ReturnedDelegates is null ? ImmutableArray<DelegateValue>.Empty : ImmutableArray.CreateRange(ReturnedDelegates);

        public void UpdateIsInteractiveChecked(bool value)
        {
            IsInteractiveChecked = IsInteractiveChecked || value;
        }
    }
}
