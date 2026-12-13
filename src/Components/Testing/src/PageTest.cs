// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Base class for tests that need a Playwright <see cref="IPage"/> per test, without an app that the test
/// infrastructure starts. Mirrors the shape of <c>Microsoft.Playwright.MSTest.PageTest</c>.
/// </summary>
/// <remarks>
/// To test an app that the test infrastructure starts, derive from <see cref="PageTest{TApp}"/> instead. A fresh
/// <see cref="Page"/> is created on <see cref="ContextTest.Context"/> before each test.
/// </remarks>
public abstract class PageTest : ContextTest
{
    private IPage? _page;

    /// <summary>The page for the current test.</summary>
    public IPage Page => _page ?? throw NotStarted(nameof(Page));

    /// <summary>Creates the per-test <see cref="Page"/>.</summary>
    protected internal override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync().ConfigureAwait(false);
        _page = await Context.NewPageAsync().ConfigureAwait(false);
    }
}

/// <summary>
/// Base class for tests of an app that the test infrastructure starts, which need a Playwright <see cref="IPage"/> per
/// test.
/// </summary>
/// <remarks>
/// Before each test, the class starts the app with the options that the test declares, or gets the instance that already
/// runs with them, and opens <see cref="Page"/> in a browser context whose requests reach the app (see
/// <see cref="ContextTest{TApp}"/>).
/// </remarks>
/// <example>
/// <code>
/// [TestClass]
/// public partial class CounterTests : PageTest&lt;App&gt;
/// {
///     [TestMethod]
///     public async Task Increments()
///     {
///         await Page.GotoAsync("/counter");
///         await Page.WaitForBlazorReadyAsync();
///         await Page.GetByRole(AriaRole.Button, new() { Name = "Click me" }).ClickAsync();
///         await Expect(Page.GetByRole(AriaRole.Status)).ToHaveTextAsync("Current count: 1");
///     }
/// }
/// </code>
/// </example>
/// <typeparam name="TApp">Any public type from the app's assembly, which the test project references as an app.</typeparam>
public abstract class PageTest<TApp> : ContextTest<TApp>
{
    private IPage? _page;

    /// <summary>The page for the current test.</summary>
    public IPage Page => _page ?? throw NotStarted(nameof(Page));

    /// <summary>Creates the per-test <see cref="Page"/>.</summary>
    protected internal override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync().ConfigureAwait(false);
        _page = await Context.NewPageAsync().ConfigureAwait(false);
    }
}
