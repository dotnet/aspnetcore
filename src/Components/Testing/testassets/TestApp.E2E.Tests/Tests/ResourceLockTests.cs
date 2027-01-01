// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

[UITest]
public partial class ResourceLockTests : PageTest<App>
{
    [TestMethod]
    public async Task WaitForRequestAsync_FailsWhenThePageDoesNotRequestTheResource()
    {
        await using var resource = await ResourceLock.CreateAsync(Page, new Regex(@"not-requested\.js"));
        await Page.GotoAsync("/");

        var exception = await Assert.ThrowsExactlyAsync<TimeoutException>(
            () => resource.WaitForRequestAsync(TimeSpan.FromMilliseconds(200)));
        Assert.Contains(@"didn't request a resource that matches 'not-requested\.js'", exception.Message);
    }
}
