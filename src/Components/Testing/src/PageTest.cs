// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Base class for MSTest tests that need a Playwright <see cref="IPage"/> per test.
/// Mirrors the shape of <c>Microsoft.Playwright.MSTest.PageTest</c>.
/// </summary>
/// <remarks>
/// A fresh <see cref="Page"/> is created in <c>[TestInitialize]</c> on top of the
/// <see cref="ContextTest.Context"/> and is closed when its parent context is disposed
/// at end of test. To test an app that the test infrastructure starts, derive from
/// <see cref="PageTest{TApp}"/> instead.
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
/// Before each test, the class starts the app with the options that the test declares, or gets the server that already
/// runs with them, and opens <see cref="Page"/> in a browser context whose requests reach the server (see
/// <see cref="ContextTest{TApp}"/>).
/// </remarks>
/// <example>
/// <code>
/// [UITest]
/// public partial class CounterTests : PageTest&lt;App&gt;
/// {
///     [TestMethod]
///     public async Task Increments()
///     {
///         await Page.GotoAsync("/counter");
///         await Page.WaitForInteractiveAsync("button");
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
