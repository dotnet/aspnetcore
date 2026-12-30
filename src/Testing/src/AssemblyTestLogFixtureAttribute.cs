// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;

namespace Microsoft.AspNetCore.InternalTesting;

/// <summary>
/// Marks a test assembly whose <see cref="AssemblyTestLog"/> is created and disposed by <see cref="AspNetTestFramework"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
public class AssemblyTestLogFixtureAttribute : Attribute
{
}
