// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Http;

namespace Microsoft.AspNetCore.Internal;

internal static class UnionResultClassifier
{
    private static readonly ConditionalWeakTable<Type, Lazy<Type[]?>> CaseTypes = new();

    internal static IResult? GetRuntimeResult(object? value)
        => value is IUnion { Value: IResult result } && GetCaseTypes(value.GetType()) is not null ? result : null;

    internal static Type[]? GetCaseTypes(Type type)
    {
        var unionType = Nullable.GetUnderlyingType(type) ?? type;
        if (!typeof(IUnion).IsAssignableFrom(unionType))
        {
            return null;
        }

        return CaseTypes.GetValue(unionType, static type => new Lazy<Type[]?>(() => Classify(type))).Value;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070",
        Justification = "Union case discovery is only used by the reflection-based RequestDelegateFactory, which requires unreferenced code.")]
    private static Type[]? Classify(Type unionType)
    {
        if (!unionType.IsDefined(typeof(UnionAttribute), inherit: false))
        {
            return null;
        }

        // The public single-argument constructors describe the union's cases.
        var caseTypes = new List<Type>();
        foreach (var constructor in unionType.GetConstructors())
        {
            var parameters = constructor.GetParameters();
            if (parameters.Length == 1)
            {
                var caseType = parameters[0].ParameterType;
                if (!typeof(IResult).IsAssignableFrom(caseType))
                {
                    return null;
                }

                caseTypes.Add(caseType);
            }
        }

        return caseTypes.Count > 0 ? caseTypes.ToArray() : null;
    }
}
