// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Interactions with form fields that the tests share.
/// </summary>
public static class FormFieldExtensions
{
    /// <summary>
    /// Replaces the value of a field and commits it the way a user does, so that the field fires <c>change</c>: it fills
    /// the field, then takes the focus away from it.
    /// </summary>
    /// <remarks>
    /// <see cref="ILocator.FillAsync(string, LocatorFillOptions?)"/> only fires <c>input</c> for text fields, number fields
    /// and text areas, and the browser fires <c>change</c> when they lose the focus. For date and time fields, it sets the
    /// value and fires <c>input</c> and <c>change</c> itself, and losing the focus doesn't fire <c>change</c> again. As for
    /// a user, a text field that already had the value doesn't fire <c>change</c>.
    /// </remarks>
    /// <param name="field">The field.</param>
    /// <param name="value">The new value.</param>
    public static async Task ChangeValueAsync(this ILocator field, string value)
    {
        await field.FillAsync(value);
        await field.BlurAsync();
    }
}
