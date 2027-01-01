// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Interactions with form fields.
/// </summary>
public static class FormFieldExtensions
{
    /// <summary>
    /// Replaces the value of a field and commits it the way a user does, so that the field fires <c>change</c>: it
    /// fills the field, then takes the focus away from it. A field bound with <c>@bind</c> updates its value on
    /// <c>change</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="ILocator.FillAsync(string, LocatorFillOptions?)"/> only fires <c>input</c> for text fields, number
    /// fields and text areas, and the browser fires <c>change</c> when they lose the focus. For date and time fields,
    /// it sets the value and fires <c>input</c> and <c>change</c> itself, and losing the focus doesn't fire
    /// <c>change</c> again. As for a user, a field that already had the value doesn't fire <c>change</c>.
    /// </para>
    /// <para>
    /// The method returns once the browser has fired the events. To wait until the app has handled them, call it from
    /// <see cref="BlazorReadinessExtensions.RunAndWaitForBlazorEventsAsync(IPage, Func{Task}, TimeSpan?)"/>.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// await page.Locator("#quantity").ChangeValueAsync("42");
    /// await Expect(page.Locator("#total")).ToHaveTextAsync("$42.00");
    /// </code>
    /// </example>
    /// <param name="field">The field.</param>
    /// <param name="value">The new value.</param>
    public static async Task ChangeValueAsync(this ILocator field, string value)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(value);

        await field.FillAsync(value);
        await field.BlurAsync();
    }
}
