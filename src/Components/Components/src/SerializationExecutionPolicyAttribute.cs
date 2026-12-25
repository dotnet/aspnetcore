// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components;

/// <summary>
/// Allows a <see cref="RenderFragment"/> parameter passed directly across an interactive render
/// mode boundary to execute for serialization if it was not invoked during prerendering.
/// </summary>
/// <remarks>
/// Requires prerendering to be enabled. If serialization executes the fragment, it also executes
/// its nested fragments to capture their output. These delegates run outside component rendering,
/// so they should not rely on rendering context or perform side effects. A fragment that
/// references itself through nested component parameters cannot be serialized. To bound
/// delegate execution, standalone capture is limited to 64 fragment levels, including the
/// root. This is not a transport guarantee: the JSON depth limit counts containers, so
/// serialization can reject shallower fragment trees.
/// </remarks>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SerializationExecutionPolicyAttribute : Attribute
{
}
