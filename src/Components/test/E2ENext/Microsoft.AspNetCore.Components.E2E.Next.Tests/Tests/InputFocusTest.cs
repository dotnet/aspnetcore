// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Migrated from InputFocusTest in InputActionsTest.cs.
[UITest]
[RequiresInteractivity]
public partial class InputFocusTest : ScenarioTest
{
    [TestMethod]
    public async Task InputElementsGetFocusedSuccessfully()
    {
        await NavigateToScenarioAsync("forms/input-focus");
        var inputGroups = Page.Locator(".input-group");
        await Expect(inputGroups).ToHaveCountAsync(8);

        for (var i = 0; i < 8; i++)
        {
            var group = inputGroups.Nth(i);
            await group.Locator("button").ClickAsync();
            await Expect(group.Locator(".input-control")).ToBeFocusedAsync();
        }
    }
}
