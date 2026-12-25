// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit.Sdk;
using Xunit.v3;

namespace Microsoft.AspNetCore.InternalTesting;

internal sealed class ConditionalFactDiscoverer : FactDiscoverer
{
    protected override IXunitTestCase CreateTestCase(ITestFrameworkDiscoveryOptions discoveryOptions, IXunitTestMethod testMethod, IFactAttribute factAttribute)
        => base.CreateTestCase(discoveryOptions, testMethod, factAttribute)
            .WithSkipReason(testMethod.EvaluateSkipConditions());
}
