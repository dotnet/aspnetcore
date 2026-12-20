// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Identity.Test;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit.Sdk;
using Xunit.v3;

#nullable enable

/// <summary>
/// Test priority
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public class TestPriorityAttribute : Attribute
{
    /// <summary>
    /// ctor
    /// </summary>
    /// <param name="priority"></param>
    public TestPriorityAttribute(int priority)
    {
        Priority = priority;
    }

    /// <summary>
    /// Priority
    /// </summary>
    public int Priority { get; private set; }
}

/// <summary>
/// Used to run tests in order.
/// </summary>
public class PriorityOrderer : ITestMethodOrderer
{
    /// <summary>
    /// Orders test methods
    /// </summary>
    /// <typeparam name="TTestMethod"></typeparam>
    /// <param name="testMethods"></param>
    /// <returns></returns>
    public IReadOnlyCollection<TTestMethod?> OrderTestMethods<TTestMethod>(IReadOnlyCollection<TTestMethod?> testMethods) where TTestMethod : notnull, ITestMethod
    {
        var sortedMethods = new SortedDictionary<int, List<TTestMethod?>>();

        foreach (var testMethod in testMethods)
        {
            var priority = 0;

            if (testMethod is IXunitTestMethod xunitTestMethod &&
                xunitTestMethod.Method.GetCustomAttribute<TestPriorityAttribute>() is { } attr)
            {
                priority = attr.Priority;
            }

            GetOrCreate(sortedMethods, priority).Add(testMethod);
        }

        var result = new List<TTestMethod?>();
        foreach (var list in sortedMethods.Keys.Select(priority => sortedMethods[priority]))
        {
            list.Sort((x, y) => StringComparer.OrdinalIgnoreCase.Compare(x?.MethodName, y?.MethodName));
            result.AddRange(list);
        }

        return result;
    }

    static TValue GetOrCreate<TKey, TValue>(IDictionary<TKey, TValue> dictionary, TKey key) where TValue : new()
    {
        if (dictionary.TryGetValue(key, out var result))
        {
            return result;
        }

        result = new TValue();
        dictionary[key] = result;

        return result;
    }
}
