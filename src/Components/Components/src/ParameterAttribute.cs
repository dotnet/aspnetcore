// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Rendering;

namespace Microsoft.AspNetCore.Components;

/// <summary>
/// Denotes the target member as a component parameter.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class ParameterAttribute : Attribute
{
    /// <summary>
    /// Gets or sets a value that determines whether the parameter will capture values that
    /// don't match any other parameter.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="CaptureUnmatchedValues"/> allows a component to accept arbitrary additional
    /// attributes, and pass them to another component, or some element of the underlying markup.
    /// </para>
    /// <para>
    /// <see cref="CaptureUnmatchedValues"/> can be used on at most one parameter per component.
    /// </para>
    /// <para>
    /// <see cref="CaptureUnmatchedValues"/> should only be applied to parameters of a type that
    /// can be used with <see cref="RenderTreeBuilder.AddMultipleAttributes(int, System.Collections.Generic.IEnumerable{System.Collections.Generic.KeyValuePair{string, System.Object}})"/>
    /// such as <see cref="Dictionary{String, Object}"/>.
    /// </para>
    /// <para>
    /// When a subsequent parent parameter update supplies no unmatched values, and does not
    /// explicitly supply this parameter, automatically captured values are replaced with the value
    /// the property held before capture. The original value can be <see langword="null"/>.
    /// For properties without a getter, an empty dictionary is assigned instead.
    /// This also applies when the parent supplies no parameters. Internal lifecycle-only calls
    /// do not independently trigger restoration.
    /// </para>
    /// </remarks>
    public bool CaptureUnmatchedValues { get; set; }
}
