// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using Xunit.Sdk;
using Xunit.v3;

namespace Microsoft.AspNetCore.InternalTesting;

internal sealed class ConditionalTheoryDiscoverer : TheoryDiscoverer
{
    private sealed class OptionsWithPreEnumerationEnabled : ITestFrameworkDiscoveryOptions
    {
        private const string PreEnumerateTheories = "xunit.discovery.PreEnumerateTheories";

        private readonly ITestFrameworkDiscoveryOptions _original;

        public OptionsWithPreEnumerationEnabled(ITestFrameworkDiscoveryOptions original)
            => _original = original;

        public TValue GetValue<TValue>(string name)
            => (name == PreEnumerateTheories) ? (TValue)(object)true : _original.GetValue<TValue>(name);

        public void SetValue<TValue>(string name, TValue value)
            => _original.SetValue(name, value);

        public string ToJson()
            => _original.ToJson();
    }

    public override ValueTask<IReadOnlyCollection<IXunitTestCase>> Discover(ITestFrameworkDiscoveryOptions discoveryOptions, IXunitTestMethod testMethod, IFactAttribute factAttribute)
        => base.Discover(new OptionsWithPreEnumerationEnabled(discoveryOptions), testMethod, factAttribute);

    protected override async ValueTask<IReadOnlyCollection<IXunitTestCase>> CreateTestCasesForTheory(ITestFrameworkDiscoveryOptions discoveryOptions, IXunitTestMethod testMethod, ITheoryAttribute theoryAttribute)
    {
        var skipReason = testMethod.EvaluateSkipConditions();
        if (skipReason is null)
        {
            return await base.CreateTestCasesForTheory(discoveryOptions, testMethod, theoryAttribute).ConfigureAwait(false);
        }

        var details = TestIntrospectionHelper.GetTestCaseDetails(discoveryOptions, testMethod, theoryAttribute);
        var traits = new Dictionary<string, HashSet<string>>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var trait in testMethod.Traits)
        {
            traits[trait.Key] = new HashSet<string>(trait.Value);
        }

        return
        [
            new XunitTestCase(
                details.ResolvedTestMethod,
                details.TestCaseDisplayName,
                details.UniqueID,
                details.Explicit,
                details.SkipExceptions,
                skipReason,
                traits: traits,
                sourceFilePath: details.SourceFilePath,
                sourceLineNumber: details.SourceLineNumber,
                timeout: details.Timeout)
        ];
    }

    protected override async ValueTask<IReadOnlyCollection<IXunitTestCase>> CreateTestCasesForDataRow(
        ITestFrameworkDiscoveryOptions discoveryOptions,
        IXunitTestMethod testMethod,
        ITheoryAttribute theoryAttribute,
        ITheoryDataRow dataRow,
        object[] testMethodArguments,
        string index)
    {
        var testCases = await base.CreateTestCasesForDataRow(discoveryOptions, testMethod, theoryAttribute, dataRow, testMethodArguments, index).ConfigureAwait(false);

        var skipReason = testMethod.EvaluateSkipConditions();
        if (skipReason is null && testMethodArguments?.Length > 0 && testMethodArguments[0] is { } firstArgument)
        {
            // Legacy convention: a data row whose first argument has a string 'Skip' property is skipped with that reason.
            var property = firstArgument.GetType().GetProperty("Skip");
            if (property is not null && property.PropertyType == typeof(string))
            {
                skipReason = property.GetValue(firstArgument) as string;
            }
        }

        return skipReason is null
            ? testCases
            : testCases.Select(testCase => testCase.WithSkipReason(skipReason)).ToArray();
    }
}
