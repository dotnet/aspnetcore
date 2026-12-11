// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Async DataAnnotations validation of statically rendered forms: the server awaits the async validators while it
// handles the post, and renders their messages in the response. One form validates through the static Validator, the
// other through Microsoft.Extensions.Validation.
[TestClass]
[RequiresStaticRendering]
public partial class AsyncValidationStaticSsrTest : ScenarioTest
{
    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await NavigateToScenarioAsync("forms/async-validation-static-ssr");
        await Expect(Page.Locator("#validator-form")).ToBeAttachedAsync();
        await Expect(Page.Locator("#is-interactive")).ToHaveCountAsync(0);
    }

    // "taken" fails the async [ValidationAttribute] of the property. "reserved" passes it, but the object-level
    // IAsyncValidatableObject check rejects it.
    [TestMethod]
    [DataRow("validator")]
    [DataRow("mev")]
    public async Task FormLevelAsyncValidation_RendersMessagesOnPost(string form)
    {
        await SubmitAsync(form, "taken");
        await Expect(Page.Locator($"#{form}-form .validation-message")).ToHaveTextAsync(["Username is taken"]);

        await SubmitAsync(form, "reserved");
        await Expect(Page.Locator($"#{form}-form .validation-message")).ToHaveTextAsync(["Username is reserved"]);
    }

    private async Task SubmitAsync(string form, string username)
    {
        await Page.Locator($"#{form}-username").FillAsync(username);
        await Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator($"#{form}-submit").ClickAsync());
    }
}
