// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using Microsoft.AspNetCore.Components;

namespace TestContentPackage;

public abstract class ConditionalRenderFragmentBase : ComponentBase
{
    [Parameter, SerializationExecutionPolicy]
    public virtual RenderFragment? ChildContent { get; set; }
}

public sealed class ConditionalRenderFragmentWithHiddenProperty : ConditionalRenderFragment
{
    public new string? ChildContent { get; set; }
}
