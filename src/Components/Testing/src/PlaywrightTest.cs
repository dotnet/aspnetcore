// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Base class for MSTest tests that need access to a shared <see cref="IPlaywright"/>
/// instance and the static <see cref="Expect(IPage)"/> assertion helpers. Mirrors the
/// shape of <c>Microsoft.Playwright.MSTest.PlaywrightTest</c> without taking a
/// dependency on that package.
/// </summary>
/// <remarks>
/// The <see cref="IPlaywright"/> instance is created before the first test that needs it and is
/// shared by every test in the test assembly. It is intentionally not disposed —
/// the underlying Node.js driver process is reaped when the test host exits.
/// </remarks>
public abstract class PlaywrightTest : UITest
{
    private static IPlaywright? s_playwright;
    private static readonly SemaphoreSlim s_initLock = new(1, 1);

    /// <summary>The shared Playwright instance, which is initialized before each test.</summary>
    public IPlaywright Playwright =>
        s_playwright ?? throw new InvalidOperationException(
            "Playwright has not been initialized. It's initialized before each test; in an override of " +
            "InitializeCoreAsync, call base.InitializeCoreAsync() first.");

    /// <summary>Ensures that the shared Playwright instance is initialized before the test runs.</summary>
    protected internal override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync().ConfigureAwait(false);
        await EnsurePlaywrightAsync().ConfigureAwait(false);
    }

    // Returns the shared IPlaywright, creating it on first call. Initialization is serialized.
    internal static async Task<IPlaywright> EnsurePlaywrightAsync()
    {
        if (s_playwright is not null)
        {
            return s_playwright;
        }

        await s_initLock.WaitAsync().ConfigureAwait(false);
        try
        {
            s_playwright ??= await Microsoft.Playwright.Playwright.CreateAsync().ConfigureAwait(false);
            return s_playwright;
        }
        finally
        {
            s_initLock.Release();
        }
    }

    /// <summary>Returns assertions on the given <see cref="IPage"/>.</summary>
    public static IPageAssertions Expect(IPage page) => Assertions.Expect(page);

    /// <summary>Returns assertions on the given <see cref="ILocator"/>.</summary>
    public static ILocatorAssertions Expect(ILocator locator) => Assertions.Expect(locator);

    /// <summary>Returns assertions on the given <see cref="IAPIResponse"/>.</summary>
    public static IAPIResponseAssertions Expect(IAPIResponse response) => Assertions.Expect(response);

    /// <summary>Returns assertions on the given <see cref="IPage"/>, which report <paramref name="message"/> when they fail.</summary>
    /// <param name="page">The page to assert on.</param>
    /// <param name="message">The message that a failed assertion reports.</param>
    public static IPageAssertions Expect(IPage page, string message) => Assertions.Expect(page, message);

    /// <summary>Returns assertions on the given <see cref="ILocator"/>, which report <paramref name="message"/> when they fail.</summary>
    /// <param name="locator">The locator to assert on.</param>
    /// <param name="message">The message that a failed assertion reports.</param>
    public static ILocatorAssertions Expect(ILocator locator, string message) => Assertions.Expect(locator, message);

    /// <summary>Returns assertions on the given <see cref="IAPIResponse"/>, which report <paramref name="message"/> when they fail.</summary>
    /// <param name="response">The response to assert on.</param>
    /// <param name="message">The message that a failed assertion reports.</param>
    public static IAPIResponseAssertions Expect(IAPIResponse response, string message) => Assertions.Expect(response, message);
}
