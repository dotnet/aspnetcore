// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using Xunit.v3;

namespace Microsoft.AspNetCore.InternalTesting;

public class AspNetTestFramework : XunitTestFramework
{
    private readonly string _configFileName;

    public AspNetTestFramework()
    {
        AspNetTestRunner.Install();
    }

    public AspNetTestFramework(string configFileName)
        : base(configFileName)
    {
        _configFileName = configFileName;
        AspNetTestRunner.Install();
    }

    protected override ITestFrameworkExecutor CreateExecutor(Assembly assembly)
        => new AspNetTestFrameworkExecutor(new XunitTestAssembly(assembly, _configFileName));
}
