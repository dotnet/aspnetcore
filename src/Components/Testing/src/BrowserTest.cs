// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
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
    internal const string ConsoleFileName = "console.txt";

    private const string SlowMoVariable = "PLAYWRIGHT_SLOWMO";

    private static BrowserState? s_browserState;
    private static readonly SemaphoreSlim s_browserInitLock = new(1, 1);

    private readonly List<BrowserConsole> _consoles = new();
    private readonly List<ContextArtifacts> _contextArtifacts = new();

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
    /// Creates a new <see cref="IBrowserContext"/> on the shared browser. The test traces it, records its console, and
    /// closes it when the test ends.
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
    /// with relative URLs. Like <see cref="NewContextAsync"/>, the test traces it, records its console, and closes it
    /// when the test ends.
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
        await tracedContext.Context.AddTestCookiesAsync(app, TestSessionId).ConfigureAwait(false);
        RecordBrowserConsole(tracedContext, directory);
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
    internal override async Task CollectUnexpectedErrorsAsync(List<UnexpectedErrorsReport> reports)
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

        errors.RemoveAll(IsReportedByTheFailure);
        if (errors.Count > 0)
        {
            reports.Add(BrowserConsole.CreateUnexpectedErrorsReport(errors));
        }

        await base.CollectUnexpectedErrorsAsync(reports).ConfigureAwait(false);
    }

    // Adds the browser, and the Playwright calls and the console messages of the test's browser contexts, to the report
    // of a failed test.
    internal override void AddToFailureReport(FailureReport report)
    {
        report.Environment["browser"] = s_browserState is { } state ? $"{state.BrowserName} {state.Browser.Version}" : BrowserName;
        ContextArtifacts[] contexts;
        lock (_consoles)
        {
            contexts = _contextArtifacts.ToArray();
        }

        foreach (var context in contexts)
        {
            var name = Path.GetFileName(context.Directory);
            var consoleSource = "console" + name["context".Length..];
            foreach (var message in context.Console.GetAllMessages())
            {
                report.Timeline.Add(new(message.ReceivedAt, consoleSource, message.ToString()));
            }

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

    // Records the console of a context that the test created, with the errors that the test's attributes expect, so
    // that the test can't miss an error and the console is saved in the context's artifact directory when the test fails.
    private void RecordBrowserConsole(TracedContext tracedContext, string directory)
    {
        var console = tracedContext.Context.GetBrowserConsole();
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
            _contextArtifacts.Add(new(directory, console, tracedContext.Tracing));
        }

        RegisterForDisposal(new BrowserConsoleArtifact(console, ArtifactManager, directory));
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

    // A browser context that the test created: its artifact directory, its console, and its trace.
    private sealed record ContextArtifacts(string Directory, BrowserConsole Console, TracingSession Tracing);

    // Saves everything that a context's console logged next to the context's trace when the test fails. It runs at
    // disposal, once the test's outcome is final, like the trace.
    private sealed class BrowserConsoleArtifact(BrowserConsole console, ITestArtifactManager artifactManager, string directory) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            if (!artifactManager.ShouldSaveArtifacts())
            {
                return;
            }

            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, ConsoleFileName);
            await File.WriteAllTextAsync(path, console.FormatAll()).ConfigureAwait(false);
            artifactManager.AddArtifacts([path]);
        }
    }
}
