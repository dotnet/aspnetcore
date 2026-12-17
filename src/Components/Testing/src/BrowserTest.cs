// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Linq;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Playwright;
using Microsoft.Playwright.TestAdapter;

namespace Microsoft.AspNetCore.Components.Testing;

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
/// Use <see cref="NewContextAsync"/> or <see cref="NewAppContextAsync(AppInstance, BrowserNewContextOptions?)"/> to
/// create a per-test <see cref="IBrowserContext"/>; every context obtained that way is tracked and closed automatically
/// when the per-test instance is disposed. MSTest runs tests sequentially by default, and contexts remain isolated
/// per test if the consumer opts into parallel execution.
/// </para>
/// <para>
/// Every context that the test creates is traced. <c>PLAYWRIGHT_TRACE</c> sets which traces are kept, with the values
/// of Playwright Test's <c>trace</c> option: <c>retain-on-failure</c> (the default) keeps the traces of failed tests,
/// <c>on</c> keeps every trace, and <c>off</c> doesn't trace. <c>PLAYWRIGHT_TRACE_SNAPSHOTS=off</c> traces without DOM
/// snapshots and the network, which record the body of every response and slow down tests of WebAssembly apps.
/// </para>
/// </remarks>
public abstract class BrowserTest : PlaywrightTest
{
    private const string SlowMoVariable = "PLAYWRIGHT_SLOWMO";

    private static BrowserState? s_browserState;
    private static readonly SemaphoreSlim s_browserInitLock = new(1, 1);

    private readonly Dictionary<IBrowserContext, ContextArtifacts> _contextArtifacts = new();

    /// <summary>The shared <see cref="IBrowser"/>, which is initialized before each test.</summary>
    public IBrowser Browser =>
        s_browserState?.Browser ?? throw new InvalidOperationException(
            "Browser has not been initialized. It's initialized before each test; in an override of " +
            "InitializeCoreAsync, call base.InitializeCoreAsync() first.");

    /// <summary>Gets the configured browser type shared by all tests in the test assembly.</summary>
    public string BrowserName { get; private set; } = null!;

    // Returns the shared IBrowser, creating it on first call. Initialization is serialized.
    internal async Task<IBrowser> EnsureBrowserAsync()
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
    /// Creates a new <see cref="IBrowserContext"/> on the shared browser. The test traces it, prepares it with
    /// <see cref="ConfigureContextAsync(IBrowserContext)"/>, and closes it when the test ends.
    /// </summary>
    /// <param name="options">The context options, or <see langword="null"/> for the defaults.</param>
    /// <returns>The browser context.</returns>
    public async Task<IBrowserContext> NewContextAsync(BrowserNewContextOptions? options = null)
    {
        await EnsureBrowserAsync().ConfigureAwait(false);
        return await NewContextCoreAsync(options ?? new()).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates a new <see cref="IBrowserContext"/> whose requests reach <paramref name="app"/>, with the app's URL as
    /// <see cref="BrowserNewContextOptions.BaseURL"/> unless <paramref name="options"/> sets one, so the test navigates
    /// with relative URLs. Like <see cref="NewContextAsync"/>, the test traces it, prepares it, and closes it when the
    /// test ends.
    /// </summary>
    /// <param name="app">An app that the test started.</param>
    /// <param name="options">The context options, or <see langword="null"/> for the defaults.</param>
    /// <returns>The browser context.</returns>
    protected async Task<IBrowserContext> NewAppContextAsync(AppInstance app, BrowserNewContextOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        await EnsureBrowserAsync().ConfigureAwait(false);

        options ??= new();
        options.BaseURL ??= app.Url;
        return await NewContextCoreAsync(options, app).ConfigureAwait(false);
    }

    // Creates a traced browser context with the test's session, and tracks it until the test ends.
    private async Task<IBrowserContext> NewContextCoreAsync(BrowserNewContextOptions options, AppInstance? app = null)
    {
        var directory = ArtifactManager.CreateArtifactDirectory("context");
        var tracedContext = await PlaywrightExtensions.NewTracedContextAsync(
            Browser, directory, ArtifactManager, options).ConfigureAwait(false);
        RegisterForDisposal(tracedContext);
        var contextName = Path.GetFileName(directory);
        AddTimelineEvent(
            "test",
            $"Created browser {contextName}{(options.BaseURL is { } baseUrl ? $" for {baseUrl}" : string.Empty)}.",
            tracedContext.Tracing.StartedAfter);
        lock (_contextArtifacts)
        {
            _contextArtifacts.Add(tracedContext.Context, new(directory, tracedContext.Tracing));
        }

        await tracedContext.Context.AddTestCookiesAsync(app, TestSessionId).ConfigureAwait(false);
        await ConfigureContextAsync(tracedContext.Context).ConfigureAwait(false);
        return tracedContext.Context;
    }

    /// <summary>
    /// Override to prepare each browser context that the test creates before any page loads, for example with scripts
    /// that the context's pages run (<see cref="IBrowserContext.AddInitScriptAsync(string?, string?)"/>), or to record
    /// what the context's pages do.
    /// </summary>
    /// <remarks>
    /// The test calls it for every context that it creates with <see cref="NewContextAsync"/> or
    /// <see cref="NewAppContextAsync(AppInstance, BrowserNewContextOptions?)"/>, including the contexts of
    /// <see cref="ContextTest"/> and <see cref="PageTest"/>. Call the base implementation first.
    /// </remarks>
    /// <param name="context">The new browser context.</param>
    /// <returns>A task that completes when the context is ready.</returns>
    protected virtual Task ConfigureContextAsync(IBrowserContext context) => Task.CompletedTask;

    /// <summary>
    /// Gets the directory of the artifacts of <paramref name="context"/>, such as its trace, under
    /// <see cref="UITest.ArtifactDirectory"/>, where a test keeps what else it records for the context.
    /// </summary>
    /// <param name="context">A browser context that the test created.</param>
    /// <returns>The directory. It's created when the test saves the first artifact.</returns>
    protected string GetArtifactDirectory(IBrowserContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        lock (_contextArtifacts)
        {
            return _contextArtifacts.TryGetValue(context, out var artifacts)
                ? artifacts.Directory
                : throw new InvalidOperationException("The test didn't create the browser context.");
        }
    }

    /// <summary>Ensures the shared browser is initialized before the test runs.</summary>
    protected internal override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync().ConfigureAwait(false);
        await EnsureBrowserAsync().ConfigureAwait(false);
    }

    // Adds the browser, and the Playwright calls of the test's browser contexts, to the report of a failed test.
    internal override void AddToFailureReport(FailureReport report)
    {
        report.Environment["browser"] = s_browserState is { } state ? $"{state.BrowserName} {state.Browser.Version}" : BrowserName;
        ContextArtifacts[] contexts;
        lock (_contextArtifacts)
        {
            contexts = _contextArtifacts.Values.ToArray();
        }

        foreach (var context in contexts)
        {
            var name = Path.GetFileName(context.Directory);
            var trace = Path.Combine(context.Directory, TracingSession.TraceFileName);
            if (File.Exists(trace))
            {
                try
                {
                    report.Timeline.AddRange(TestTimeline.ReadTrace(trace, name, context.Tracing.StartedAfter, context.Tracing.StartedBefore));
                }
                catch (Exception exception)
                {
                    report.Timeline.Add(new(report.EndedAt, name, $"Couldn't read the trace: {exception.Message}"));
                }
            }
        }

        base.AddToFailureReport(report);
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

    // A browser context that the test created: its artifact directory and its trace.
    private sealed record ContextArtifacts(string Directory, TracingSession Tracing);
}
