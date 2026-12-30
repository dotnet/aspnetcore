// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Xunit.Sdk;
using Xunit.v3;

namespace Microsoft.AspNetCore.InternalTesting;

public class AspNetTestFrameworkExecutor : XunitTestFrameworkExecutor
{
    public AspNetTestFrameworkExecutor(IXunitTestAssembly testAssembly)
        : base(testAssembly)
    {
    }

    public override async ValueTask RunTestCases(
        IReadOnlyCollection<IXunitTestCase> testCases,
        IMessageSink executionMessageSink,
        ITestFrameworkExecutionOptions executionOptions,
        CancellationToken cancellationToken)
    {
        var assembly = TestAssembly.Assembly;
        var assemblyTestLog = assembly.IsDefined(typeof(AssemblyTestLogFixtureAttribute), inherit: false)
            ? AssemblyTestLog.ForAssembly(assembly)
            : null;

        try
        {
            var runSummary = await XunitTestAssemblyRunner.Instance
                .Run(TestAssembly, testCases, executionMessageSink, executionOptions, cancellationToken)
                .ConfigureAwait(false);

            if (runSummary.Failed != 0)
            {
                assemblyTestLog?.ReportTestFailure();
            }
        }
        finally
        {
            ((IDisposable)assemblyTestLog)?.Dispose();
        }
    }
}
