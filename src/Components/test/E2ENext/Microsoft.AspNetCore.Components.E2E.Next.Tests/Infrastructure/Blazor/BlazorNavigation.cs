// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// A navigation that <see cref="BlazorReadinessExtensions.RunAndWaitForBlazorNavigationAsync(Microsoft.Playwright.IPage, Func{Task}, TimeSpan?)"/>
/// waited for.
/// </summary>
public sealed class BlazorNavigation
{
    internal BlazorNavigation(BlazorNavigationKind kind, string url)
    {
        Kind = kind;
        Url = url;
    }

    /// <summary>Gets how the page navigated.</summary>
    public BlazorNavigationKind Kind { get; }

    /// <summary>Gets the URL of the page after the navigation.</summary>
    public string Url { get; }

    /// <inheritdoc/>
    public override string ToString() => $"{Kind} navigation to {Url}";
}

/// <summary>
/// How a page navigated.
/// </summary>
public enum BlazorNavigationKind
{
    /// <summary>
    /// Blazor fetched the new page and updated the document with it, without loading a document.
    /// </summary>
    Enhanced,

    /// <summary>
    /// The browser loaded a new document.
    /// </summary>
    FullPageLoad,

    /// <summary>
    /// The URL changed without loading a document or an enhanced navigation, for example when an interactive router or
    /// a link to a fragment navigates.
    /// </summary>
    SameDocument,
}
