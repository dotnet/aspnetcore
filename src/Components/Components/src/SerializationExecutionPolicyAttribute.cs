// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components;

/// <summary>
/// Allows a <see cref="RenderFragment"/> parameter passed directly across an interactive render
/// mode boundary to execute for serialization if it was not invoked during prerendering.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SerializationExecutionPolicyAttribute : Attribute
{
}
