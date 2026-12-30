// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Xunit;
using Xunit.Sdk;
using Xunit.v3;

namespace Microsoft.AspNetCore.InternalTesting;

/// <summary>
/// Supplies a <see cref="ConditionalTheoryAttribute"/> data row that is quarantined on the specified operating systems.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class QuarantinedTestDataAttribute : DataAttribute
{
    private readonly object[] _data;

    /// <summary>
    /// Initializes a new instance of the <see cref="QuarantinedTestDataAttribute"/> class for use with <see cref="ConditionalTheoryAttribute"/>.
    /// </summary>
    /// <param name="reason">A reason that this test data row is quarantined. Preferably a GitHub issue URL.</param>
    /// <param name="operatingSystems">The operating systems where the test data row is quarantined.</param>
    /// <param name="data">The data values to pass to the theory.</param>
    public QuarantinedTestDataAttribute(string reason, OperatingSystems operatingSystems, params object[] data)
    {
        Reason = reason;
        OperatingSystems = operatingSystems;
        _data = data;

        if (QuarantinedTestTraitDiscoverer.IsQuarantined(new QuarantinedTestAttribute(reason, operatingSystems)))
        {
            Traits = ["Quarantined", "true"];
        }
    }

    /// <summary>
    /// Gets the reason for quarantining the test data row.
    /// </summary>
    public string Reason { get; }

    /// <summary>
    /// Gets the operating systems where the test data row is quarantined.
    /// </summary>
    public OperatingSystems OperatingSystems { get; }

    /// <inheritdoc />
    public override ValueTask<IReadOnlyCollection<ITheoryDataRow>> GetData(MethodInfo testMethod, DisposalTracker disposalTracker)
        => new([ConvertDataRow(_data)]);

    /// <inheritdoc />
    public override bool SupportsDiscoveryEnumeration() => true;
}
