// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Base class for MSTest tests that need a Playwright <see cref="IBrowserContext"/> per
/// test. Mirrors the shape of <c>Microsoft.Playwright.MSTest.ContextTest</c>.
/// </summary>
/// <remarks>
/// A fresh <see cref="Context"/> is created in <c>[TestInitialize]</c> using the options
/// returned by <see cref="GetContextOptions"/> and is automatically disposed at end of
/// test via the <see cref="BrowserTest"/> base. To test an app that the test infrastructure
/// starts, derive from <see cref="ContextTest{TApp}"/> instead.
/// </remarks>
public abstract class ContextTest : BrowserTest
{
    /// <summary>The browser context for the current test.</summary>
    public IBrowserContext Context { get; private set; } = null!;

    /// <summary>
    /// Override to customize the <see cref="BrowserNewContextOptions"/> used to create
    /// <see cref="Context"/>. Default returns an empty options object.
    /// </summary>
    public virtual BrowserNewContextOptions GetContextOptions() => new();

    /// <summary>Creates the per-test <see cref="Context"/>.</summary>
    protected internal override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync().ConfigureAwait(false);
        Context = await CreateContextAsync().ConfigureAwait(false);
    }

    private protected virtual Task<IBrowserContext> CreateContextAsync() => NewContext(GetContextOptions());
}

/// <summary>
/// Base class for tests of an app that the test infrastructure starts, which need a Playwright
/// <see cref="IBrowserContext"/> per test. Derive from <see cref="PageTest{TApp}"/> when the test needs one page.
/// </summary>
/// <remarks>
/// Before each test, the class starts the app with the options that the test sets in
/// <see cref="ConfigureServerAsync(TestOptions)"/>, or gets the server that already runs with them. Then it creates a
/// traced browser context whose requests reach the server, with the server's URL as
/// <see cref="BrowserNewContextOptions.BaseURL"/>, so tests navigate with relative URLs. The trace is kept when the test
/// fails.
/// </remarks>
/// <example>
/// <code>
/// [UITest]
/// public partial class WeatherTests : ContextTest&lt;App&gt;
/// {
///     protected override Task ConfigureServerAsync(TestOptions options)
///     {
///         options.Server.ConfigureServices&lt;TestServices&gt;(nameof(TestServices.UseFakeWeather));
///         return Task.CompletedTask;
///     }
///
///     [TestMethod]
///     public async Task ShowsTheForecast()
///     {
///         var page = await Context.NewPageAsync();
///         await page.GotoAsync("/weather");
///         await Expect(page.Locator("table")).ToBeVisibleAsync();
///     }
/// }
/// </code>
/// </example>
/// <typeparam name="TApp">Any public type from the app's assembly, which the test project references as an app.</typeparam>
public abstract class ContextTest<TApp> : ContextTest
{
    private ServerInstance? _server;
    private TestOptions? _options;

    /// <summary>The test's server.</summary>
    public ServerInstance Server => _server ?? throw NotStarted(nameof(Server));

    /// <summary>The options that the test's server started with.</summary>
    public TestOptions Options => _options ?? throw NotStarted(nameof(Options));

    /// <summary>
    /// Override to set the options that the test's server starts with, before it starts. The options can depend on
    /// values that are only known at run time, such as the URL of another server that the test starts.
    /// </summary>
    /// <param name="options">The options to set.</param>
    /// <returns>A task that completes when the options are set.</returns>
    protected virtual Task ConfigureServerAsync(TestOptions options) => Task.CompletedTask;

    /// <summary>
    /// Starts the test's server with <paramref name="options"/>, or gets the server that already runs with them.
    /// Override to choose the app at run time.
    /// </summary>
    /// <param name="options">The options to start the server with.</param>
    /// <param name="cancellationToken">Stops waiting for the server.</param>
    /// <returns>The running server.</returns>
    protected virtual Task<ServerInstance> StartServerAsync(ServerStartOptions options, CancellationToken cancellationToken = default)
        => StartServerAsync<TApp>(options, cancellationToken);

    /// <summary>
    /// Creates another traced browser context for <see cref="Server"/>, like <see cref="ContextTest.Context"/>, for
    /// example for a second user. The test disposes it when it ends.
    /// </summary>
    /// <param name="options">
    /// The context options, or <see langword="null"/> for <see cref="ContextTest.GetContextOptions"/>. The server's URL is
    /// the default <see cref="BrowserNewContextOptions.BaseURL"/>.
    /// </param>
    /// <returns>The browser context.</returns>
    protected Task<IBrowserContext> NewTracedContextAsync(BrowserNewContextOptions? options = null)
    {
        options ??= GetContextOptions();
        options.BaseURL ??= Server.TestUrl;
        return NewTracedContextAsync(Server, options);
    }

    private protected override async Task<IBrowserContext> CreateContextAsync()
    {
        var options = _options = new TestOptions();
        await ConfigureServerAsync(options).ConfigureAwait(false);
        _server = await StartServerAsync(options.Server).ConfigureAwait(false);
        return await NewTracedContextAsync().ConfigureAwait(false);
    }

    private static InvalidOperationException NotStarted(string member)
        => new($"{member} is available once the test has started its server. In an override of InitializeCoreAsync, " +
            "call base.InitializeCoreAsync() first.");
}
