// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Linq;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Playwright;
using Microsoft.Playwright.TestAdapter;

namespace Microsoft.AspNetCore.Components.Testing.Playwright;

/// <summary>
/// Base class for MSTest tests that need a Playwright <see cref="IBrowser"/>. Mirrors the
/// shape of <c>Microsoft.Playwright.MSTest.BrowserTest</c> without taking a dependency on
/// that package.
/// </summary>
/// <remarks>
/// <para>
/// One <see cref="IBrowser"/> is created per test assembly (lazily, on first use) and
/// shared across every test. Browser type and launch options are configured using
/// Playwright's environment variables and runsettings support: for example,
/// <c>BROWSER=firefox</c> chooses the browser, and <c>HEADED=1</c> shows its window.
/// <c>PLAYWRIGHT_SLOWMO</c> sets the delay before each browser operation in milliseconds, for example
/// <c>PLAYWRIGHT_SLOWMO=500</c>, to follow a test's steps in a visible window.
/// </para>
/// <para>
/// Use <see cref="NewContext"/> to create a per-test <see cref="IBrowserContext"/>; every
/// context obtained that way is tracked and closed automatically when the per-test instance
/// is disposed. MSTest runs tests sequentially by default, and contexts remain isolated
/// per test if the consumer opts into parallel execution.
/// </para>
/// </remarks>
public abstract class BrowserTest : PlaywrightTest
{
    private const string SlowMoVariable = "PLAYWRIGHT_SLOWMO";

    private static BrowserState? s_browserState;
    private static readonly SemaphoreSlim s_browserInitLock = new(1, 1);

    private readonly List<BrowserConsole> _consoles = new();

    /// <summary>The shared <see cref="IBrowser"/>. Initialized on first use by <see cref="EnsureBrowserAsync"/>.</summary>
    public IBrowser Browser =>
        s_browserState?.Browser ?? throw new InvalidOperationException(
            $"Browser has not been initialized. {nameof(EnsureBrowserAsync)} is called automatically " +
            "by the BrowserTest initialization hook; ensure your derived class calls base.InitializeCoreAsync().");

    /// <summary>Gets the configured browser type shared by all tests in the test assembly.</summary>
    public string BrowserName { get; private set; } = null!;

    /// <summary>
    /// Returns the shared <see cref="IBrowser"/>, creating it on first call. Safe to
    /// invoke concurrently — initialization is serialized.
    /// </summary>
    public async Task<IBrowser> EnsureBrowserAsync()
    {
        var state = s_browserState;
        if (state is not null)
        {
            BrowserName = state.BrowserName;
            return state.Browser;
        }

        var pw = await EnsurePlaywrightAsync().ConfigureAwait(false);

        await s_browserInitLock.WaitAsync().ConfigureAwait(false);
        try
        {
            state = s_browserState;
            if (state is null)
            {
                PlaywrightSettingsProvider.LoadViaEnvIfNeeded();
                var browserName = PlaywrightSettingsProvider.BrowserName;
                var launchOptions = new BrowserTypeLaunchOptions(PlaywrightSettingsProvider.LaunchOptions);
                if (GetSlowMo() is { } slowMo)
                {
                    launchOptions.SlowMo = slowMo;
                }

                var browser = await pw[browserName]
                    .LaunchAsync(launchOptions)
                    .ConfigureAwait(false);
                state = new(browser, browserName);
                s_browserState = state;
            }

            BrowserName = state.BrowserName;
            return state.Browser;
        }
        finally
        {
            s_browserInitLock.Release();
        }
    }

    /// <summary>
    /// Creates a new <see cref="IBrowserContext"/> on the shared browser and tracks it for
    /// automatic disposal after the current test outcome has been finalized.
    /// </summary>
    /// <param name="options">Optional browser-context options.</param>
    public async Task<IBrowserContext> NewContext(BrowserNewContextOptions? options = null)
    {
        await EnsureBrowserAsync().ConfigureAwait(false);
        options = WithTestSession(options ?? new());
        var ctx = await Browser.NewContextAsync(options).ConfigureAwait(false);
        RegisterForDisposal(ctx);
        await AddTestCookiesAsync(ctx, options).ConfigureAwait(false);
        RecordBrowserConsole(ctx);
        await BlazorReadinessExtensions.InstallAsync(ctx).ConfigureAwait(false);
        return ctx;
    }

    /// <summary>
    /// Creates a routed browser context with tracing and optional video capture. The context is
    /// disposed automatically after the test framework finalizes the test outcome.
    /// </summary>
    /// <param name="server">The application server to route requests to.</param>
    /// <param name="options">Optional browser-context options.</param>
    /// <returns>The traced browser context.</returns>
    protected async Task<IBrowserContext> NewTracedContextAsync(
        ServerInstance server,
        BrowserNewContextOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        return await NewTracedContextCoreAsync(server, options).ConfigureAwait(false);
    }

    // Creates a traced browser context, routed to server when the test has one, and tracks it like NewContext does.
    internal async Task<IBrowserContext> NewTracedContextCoreAsync(ServerInstance? server, BrowserNewContextOptions? options)
    {
        var directory = ArtifactManager.CreateArtifactDirectory("browser");
        options = WithTestSession(options ?? new());
        var tracedContext = await Infrastructure.PlaywrightExtensions.NewTracedContextAsync(
            Browser, server, directory, ArtifactManager, options).ConfigureAwait(false);
        RegisterForDisposal(tracedContext);
        await AddTestCookiesAsync(tracedContext.Context, options).ConfigureAwait(false);
        RecordBrowserConsole(tracedContext.Context);
        await BlazorReadinessExtensions.InstallAsync(tracedContext.Context).ConfigureAwait(false);
        return tracedContext.Context;
    }

    /// <summary>Ensures the shared browser is initialized before the test runs.</summary>
    protected internal override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync().ConfigureAwait(false);
        await EnsureBrowserAsync().ConfigureAwait(false);
    }

    // Adds the errors that the consoles of the test's browser contexts logged and the test doesn't expect.
    internal override async Task CollectUnexpectedErrorsAsync(List<string> reports)
    {
        BrowserConsole[] consoles;
        lock (_consoles)
        {
            consoles = _consoles.ToArray();
        }

        var errors = new List<BrowserConsoleMessage>();
        foreach (var console in consoles)
        {
            // When the test method has failed, a page might not respond anymore, so only report what has arrived.
            errors.AddRange(TestMethodPassed
                ? await console.GetUnexpectedErrorsAsync().ConfigureAwait(false)
                : console.GetReceivedUnexpectedErrors());
        }

        if (errors.Count > 0)
        {
            reports.Add(BrowserConsole.FormatUnexpectedErrors(errors));
        }

        await base.CollectUnexpectedErrorsAsync(reports).ConfigureAwait(false);
    }

    // The requests of every context that the test creates carry the test's session, so that the apps attribute what
    // they log for these requests to the test (see ServerLog).
    private BrowserNewContextOptions WithTestSession(BrowserNewContextOptions options)
    {
        var headers = options.ExtraHTTPHeaders?.ToDictionary(header => header.Key, header => header.Value)
            ?? new Dictionary<string, string>();
        headers[ServerLogRecorder.SessionHeader] = TestSessionId;
        options.ExtraHTTPHeaders = headers;
        return options;
    }

    // Browsers send some requests without the context's extra HTTP headers, such as the beacons that a page sends while
    // it unloads. Cookies carry the same routing and session for them. The apps run on localhost, and cookies don't
    // depend on the port, so the cookies reach every app instance.
    private async Task AddTestCookiesAsync(IBrowserContext context, BrowserNewContextOptions options)
    {
        var cookies = new List<Cookie>
        {
            new() { Name = ServerLogRecorder.SessionCookie, Value = TestSessionId, Url = "http://localhost", HttpOnly = true },
        };

        if (options.ExtraHTTPHeaders?.FirstOrDefault(header => header.Key == ServerFactory.BackendHeader).Value is { } backend)
        {
            cookies.Add(new() { Name = ServerFactory.BackendCookie, Value = backend, Url = "http://localhost", HttpOnly = true });
        }

        await context.AddCookiesAsync(cookies).ConfigureAwait(false);
    }

    // Records the console of a context that the test created, with the errors that the test's attributes expect, so
    // that the test can't miss an error and the console is saved when the test fails.
    private void RecordBrowserConsole(IBrowserContext context)
    {
        var console = context.GetBrowserConsole();
        foreach (var attribute in GetAllowErrorsAttributes())
        {
            if (attribute.Text is { } text)
            {
                console.AllowErrors(text);
            }
            else
            {
                console.AllowAllErrors();
            }
        }

        lock (_consoles)
        {
            _consoles.Add(console);
        }

        RegisterForDisposal(new BrowserConsoleArtifact(console, ArtifactManager));
    }

    private static float? GetSlowMo()
    {
        var value = Environment.GetEnvironmentVariable(SlowMoVariable);
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var slowMo) && slowMo >= 0
            ? slowMo
            : throw new InvalidOperationException(
                $"The {SlowMoVariable} environment variable is '{value}'. It must be a delay in milliseconds, such as 500.");
    }

    private sealed record BrowserState(IBrowser Browser, string BrowserName);

    // Saves everything that a context's console logged when the test fails. It runs at disposal, once the test's
    // outcome is final, like the trace.
    private sealed class BrowserConsoleArtifact(BrowserConsole console, ITestArtifactManager artifactManager) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            if (!artifactManager.ShouldSaveArtifacts())
            {
                return;
            }

            var directory = artifactManager.CreateArtifactDirectory("browser-console");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "browser-console.txt");
            await File.WriteAllTextAsync(path, console.FormatAll()).ConfigureAwait(false);
            artifactManager.AddArtifacts([path]);
        }
    }
}
