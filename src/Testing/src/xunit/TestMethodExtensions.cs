// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit.v3;

namespace Microsoft.AspNetCore.InternalTesting;

public static class TestMethodExtensions
{
    public static string EvaluateSkipConditions(this IXunitTestMethod testMethod)
    {
        var testClass = testMethod.TestClass.Class;
        var assembly = testClass.Assembly;
        var conditionAttributes = testMethod.Method
            .GetCustomAttributes(inherit: true)
            .Concat(testClass.GetCustomAttributes(inherit: true))
            .Concat(assembly.GetCustomAttributes(inherit: true))
            .OfType<ITestCondition>();

        foreach (var condition in conditionAttributes)
        {
            if (!condition.IsMet)
            {
                return condition.SkipReason;
            }
        }

        return null;
    }

    internal static IXunitTestCase WithSkipReason(this IXunitTestCase testCase, string skipReason)
    {
        if (skipReason is null)
        {
            return testCase;
        }

        if (testCase is not XunitTestCase xunitTestCase)
        {
            throw new System.InvalidOperationException($"Cannot apply skip reason to test case of type '{testCase.GetType()}'.");
        }

        var traits = new Dictionary<string, HashSet<string>>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var trait in testCase.Traits)
        {
            traits[trait.Key] = new HashSet<string>(trait.Value);
        }

        return new XunitTestCase(
            testCase.TestMethod,
            testCase.TestCaseDisplayName,
            testCase.UniqueID,
            testCase.Explicit,
            xunitTestCase.TestLabel,
            testCase.DisableParallelization,
            testCase.SkipExceptions,
            skipReason,
            skipType: null,
            skipUnless: null,
            skipWhen: null,
            traits,
            xunitTestCase.TestMethodArguments,
            testCase.SourceFilePath,
            testCase.SourceLineNumber,
            testCase.Timeout);
    }
}
