// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Sdk;
using Xunit.v3;

#nullable enable

namespace Microsoft.AspNetCore.InternalTesting;

public class AlphabeticalOrderer : ITestMethodOrderer
{
    public IReadOnlyCollection<TTestMethod?> OrderTestMethods<TTestMethod>(IReadOnlyCollection<TTestMethod?> testMethods)
            where TTestMethod : notnull, ITestMethod
    {
        var result = testMethods.ToList();
        result.Sort((x, y) => StringComparer.OrdinalIgnoreCase.Compare(x?.MethodName, y?.MethodName));
        return result;
    }
}
