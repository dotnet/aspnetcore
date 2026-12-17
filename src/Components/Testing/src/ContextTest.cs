// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Base class for tests that need a Playwright <see cref="IBrowserContext"/> per test, without an app that the test
/// infrastructure starts. Mirrors the shape of <c>Microsoft.Playwright.MSTest.ContextTest</c>.
/// </summary>
/// <remarks>
/// <para>
/// To test an app that the test infrastructure starts, derive from <see cref="ContextTest{TApp}"/> instead. Use this
/// class for an app that runs elsewhere, such as an app that <c>WebApplicationFactory</c> hosts on Kestrel or a
/// deployed environment: set its URL as <see cref="BrowserNewContextOptions.BaseURL"/> in
/// <see cref="ContextOptions"/>.
/// </para>
/// <para>
/// A fresh, traced <see cref="Context"/> is created before each test, and disposed after it. The trace is kept when the
/// test fails.
/// </para>
/// </remarks>
public abstract class ContextTest : BrowserTest
{
    private IBrowserContext? _context;
    private TestOptions? _options;

    /// <summary>The browser context for the current test.</summary>
    public IBrowserContext Context => _context ?? throw NotStarted(nameof(Context));

    /// <summary>The options that the test declared (see <see cref="TestOptionAttribute"/>).</summary>
    public TestOptions Options => _options ?? throw NotStarted(nameof(Options));

    /// <summary>
    /// Override to customize the <see cref="BrowserNewContextOptions"/> used to create <see cref="Context"/>, and the
    /// other contexts that <see cref="ContextTest{TApp}.NewAppContextAsync(BrowserNewContextOptions?)"/> creates
    /// without options. The default sets <see cref="BrowserNewContextOptions.Locale"/> to <c>en-US</c>, so the
    /// browser's language doesn't depend on the machine.
    /// </summary>
    /// <remarks>
    /// The class calls it before each test, so the options can depend on the test and its data row (see
    /// <see cref="UITest.TestCase"/>).
    /// </remarks>
    /// <example>
    /// <code>
    /// [TestMethod]
    /// [DataRow(390, true)]
    /// [DataRow(1280, false)]
    /// public async Task NavigationMenu_CollapsesOnNarrowScreens(int width, bool collapsed)
    /// {
    ///     await Page.GotoAsync("/");
    ///     await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Navigation menu" }))
    ///         .ToBeVisibleAsync(new() { Visible = collapsed });
    /// }
    ///
    /// public override BrowserNewContextOptions ContextOptions()
    /// {
    ///     var options = base.ContextOptions();
    ///     if (TestCase.Method.Name == nameof(NavigationMenu_CollapsesOnNarrowScreens))
    ///     {
    ///         options.ViewportSize = new() { Width = TestCase.GetArgument&lt;int&gt;("width"), Height = 800 };
    ///     }
    ///
    ///     return options;
    /// }
    /// </code>
    /// </example>
    /// <returns>The context options.</returns>
    public virtual BrowserNewContextOptions ContextOptions() => new() { Locale = "en-US" };

    /// <summary>Creates the per-test <see cref="Context"/>.</summary>
    protected internal override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync().ConfigureAwait(false);
        _context = await CreateContextAsync().ConfigureAwait(false);
    }

    // For the members that exist once the test has started, which a [TestInitialize] method of a base class can't use.
    private protected static InvalidOperationException NotStarted(string member)
        => new($"{member} is available once the test has started. A [TestInitialize] method of a base class runs before that: " +
            "override ConfigureContextAsync to prepare each browser context, or override InitializeCoreAsync and call " +
            "base.InitializeCoreAsync() first.");

    // Resolves the test's options before the test creates its browser contexts, which can read them.
    private protected TestOptions ResolveOptions(bool withApp)
        => _options = withApp ? TestOptions.Resolve(GetType(), TestCase) : ResolveOptionsWithoutApp(GetType(), TestCase);

    private protected virtual async Task<IBrowserContext> CreateContextAsync()
    {
        ResolveOptions(withApp: false);
        return await NewContextAsync(ContextOptions()).ConfigureAwait(false);
    }

    // A test without an app can declare options for its browser contexts, but not for an app. The assembly's app options
    // are for its tests with an app.
    internal static TestOptions ResolveOptionsWithoutApp(Type testClass, UITestCase testCase)
    {
        var options = TestOptions.Resolve(testClass, testCase, withAssemblyAppOptions: false);
        if (!options.App.IsEmpty)
        {
            throw new InvalidOperationException(
                $"{testClass.Name} declares options for its app ({options.App}), but it has no app that the test " +
                $"infrastructure starts. Derive from ContextTest<TApp> or PageTest<TApp> to start the app with these options.");
        }

        return options;
    }
}

/// <summary>
/// Base class for tests of an app that the test infrastructure starts, which need a Playwright
/// <see cref="IBrowserContext"/> per test. Derive from <see cref="PageTest{TApp}"/> when the test needs one page.
/// </summary>
/// <remarks>
/// <para>
/// Before each test, the class starts the app with the options that the test declares (see
/// <see cref="TestOptionAttribute"/> and <see cref="ConfigureAppAsync(TestOptions)"/>), or gets the instance that already
/// runs with them. Then it creates a traced browser context whose requests reach the app, with the app's URL as
/// <see cref="BrowserNewContextOptions.BaseURL"/>, so tests navigate with relative URLs.
/// </para>
/// </remarks>
/// <typeparam name="TApp">
/// Any public type from the app's assembly, which the test project references as an app. If the test project references
/// more than one app, use a type other than <c>Program</c>: each app has a public <c>Program</c> in the global namespace,
/// so the name is ambiguous.
/// </typeparam>
public abstract class ContextTest<TApp> : ContextTest
{
    private AppInstance? _app;

    /// <summary>The test's app.</summary>
    public AppInstance App => _app ?? throw NotStarted(nameof(App));

    /// <summary>
    /// Gets the lock named <paramref name="name"/> that the test holds on the code of <see cref="App"/> (see
    /// <see cref="UITest.GetServerLock(AppInstance, string)"/>).
    /// </summary>
    /// <param name="name">The name of the lock that the app's code waits for.</param>
    /// <returns>The lock.</returns>
    protected ServerLock GetServerLock(string name) => GetServerLock(App, name);

    /// <summary>
    /// Override to add options that are only known at run time, such as the URL of another app. Runs after the options
    /// that <see cref="TestOptionAttribute"/> attributes declare, before the app starts.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The values that it sets replace those that the attributes set. To set a default that a test's attribute can change,
    /// set it only when it's missing, for example with <c>options.App.Configuration.TryAdd(key, value)</c>.
    /// </para>
    /// <para>
    /// The attributes configure only the test's app. Start the other apps that the test needs here, with their own
    /// options, and pass their URLs to the test's app.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// protected override async Task ConfigureAppAsync(TestOptions options)
    /// {
    ///     var api = await StartAppAsync&lt;CatalogApi.CatalogDb&gt;(api =&gt;
    ///         api.ConfigureTestServices(static services =&gt; services.AddSingleton&lt;IPayments, FakePayments&gt;()));
    ///     options.App.Configuration.TryAdd("services:catalogapi:http:0", api.DirectUrl);
    /// }
    /// </code>
    /// </example>
    /// <param name="options">The options that the test declared.</param>
    protected virtual Task ConfigureAppAsync(TestOptions options) => Task.CompletedTask;

    /// <summary>
    /// Starts the test's app with <paramref name="options"/>, or gets the instance that already runs with them. Override
    /// to choose the app at run time.
    /// </summary>
    /// <param name="options">The options to start the app with.</param>
    /// <param name="cancellationToken">
    /// Stops waiting for the app, as the test framework's cancellation of the test also does. The class passes the test's
    /// cancellation.
    /// </param>
    /// <returns>The running app.</returns>
    protected virtual Task<AppInstance> StartAppAsync(AppStartOptions options, CancellationToken cancellationToken = default)
        => StartAppAsync<TApp>(options, cancellationToken);

    /// <summary>
    /// Creates another browser context like <see cref="ContextTest.Context"/>, for example for a second user. The test
    /// disposes it when it ends.
    /// </summary>
    /// <param name="options">The context options, or <see langword="null"/> for <see cref="ContextTest.ContextOptions"/>.</param>
    /// <returns>The browser context.</returns>
    protected Task<IBrowserContext> NewAppContextAsync(BrowserNewContextOptions? options = null)
        => NewAppContextAsync(App, options ?? ContextOptions());

    private protected override async Task<IBrowserContext> CreateContextAsync()
    {
        var options = ResolveOptions(withApp: true);
        await ConfigureAppAsync(options).ConfigureAwait(false);
        _app = await StartAppAsync(options.App, TestCancellation).ConfigureAwait(false);
        return await NewAppContextAsync().ConfigureAwait(false);
    }
}