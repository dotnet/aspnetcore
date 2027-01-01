// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Base class of the suite's tests of an app that Components.Testing starts. On top of <see cref="PageTest{TApp}"/>, it
/// adds what the suite's tests of Blazor apps need, each in a feature of its own that gets the events of the test's
/// lifecycle:
/// <list type="bullet">
///   <item>Each browser context records its console (<see cref="BrowserConsole"/>), and each app that the test starts records what it logs for the test (<see cref="ServerLog"/>).</item>
///   <item>The browser's and the apps' errors that the test doesn't expect are warnings, or failures with <c>E2E_UNEXPECTED_ERRORS=error</c> (see <see cref="AllowErrorsAttribute"/>).</item>
///   <item>A failed test keeps each context's console (<c>console-N.txt</c>) and each app's server log, and its timeline lists them.</item>
///   <item>Tests can sign browser contexts in as users of the apps (see <see cref="TestSignInExtensions"/>).</item>
///   <item>Each browser context waits for Blazor with the readiness script (see <see cref="BlazorReadinessExtensions"/>), and starts Blazor with the test's <c>Blazor.start</c> options (see <see cref="BlazorStartOptionAttribute"/>).</item>
/// </list>
/// </summary>
/// <typeparam name="TApp">Any public type from the app's assembly, which the test project references as an app.</typeparam>
public abstract class BlazorPageTest<TApp> : PageTest<TApp>, ITestFeatureHost
{
    private readonly ServerLogFeature _serverLog = new();
    private readonly TestFeature[] _features;

    /// <summary>Creates the test's features.</summary>
    protected BlazorPageTest()
    {
        // The browser's errors come before the apps' in the failure message.
        _features = [new BrowserConsoleFeature(), _serverLog, new TestSignInFeature(), new BlazorReadinessFeature(), new BlazorStartFeature()];
    }

    /// <summary>
    /// The console of <see cref="ContextTest.Context"/>. The test fails if it logs an error that the test doesn't expect
    /// (see <see cref="AllowErrorsAttribute"/>).
    /// </summary>
    public BrowserConsole BrowserConsole => Context.GetBrowserConsole();

    /// <summary>
    /// What <see cref="ContextTest{TApp}.App"/> logged for the test's requests and circuits. The test fails if the app logs
    /// an error for the test that the test doesn't expect (see <see cref="AllowErrorsAttribute"/>).
    /// </summary>
    public ServerLog ServerLog => GetServerLog(App);

    string ITestFeatureHost.TestSessionId => TestSessionId;

    Type ITestFeatureHost.TestClass => GetType();

    UITestCase ITestFeatureHost.TestCase => TestCase;

    bool ITestFeatureHost.TestMethodPassed => TestMethodPassed;

    /// <summary>
    /// Gets what <paramref name="app"/> logged while the test ran.
    /// </summary>
    /// <remarks>
    /// The log starts when the test starts the app, or gets the instance that already runs. The test fails if the app logs
    /// an error for the test's requests that the test doesn't expect (see <see cref="AllowErrorsAttribute"/>).
    /// </remarks>
    /// <param name="app">An app that the test started.</param>
    /// <param name="scope">Which entries to read: by default, what the app logged for the test's requests and circuits.</param>
    /// <returns>The log.</returns>
    protected ServerLog GetServerLog(AppInstance app, ServerLogScope scope = ServerLogScope.Test) => _serverLog.GetServerLog(app, scope);

    /// <inheritdoc/>
    protected override void OnAppStarting(AppStartOptions options)
    {
        base.OnAppStarting(options);
        foreach (var feature in _features)
        {
            feature.OnAppStarting(this, options);
        }
    }

    /// <inheritdoc/>
    protected override async Task OnAppStartedAsync(AppInstance app)
    {
        await base.OnAppStartedAsync(app);
        foreach (var feature in _features)
        {
            await feature.OnAppStartedAsync(this, app);
        }
    }

    /// <summary>
    /// Prepares each browser context of the test with the features. Derived classes call it first.
    /// </summary>
    /// <param name="context">The new browser context.</param>
    /// <returns>A task that completes when the context is ready.</returns>
    protected override async Task OnContextCreatedAsync(IBrowserContext context)
    {
        await base.OnContextCreatedAsync(context);
        foreach (var feature in _features)
        {
            await feature.OnContextCreatedAsync(this, context);
        }
    }

    /// <summary>
    /// Runs the features' checks for errors that the browser or an app that the test started logged and the test doesn't
    /// expect (see <see cref="AllowErrorsAttribute"/>). They report them as warnings, or as failures with
    /// <c>E2E_UNEXPECTED_ERRORS=error</c>.
    /// </summary>
    /// <returns>A task that completes when the checks have run.</returns>
    protected override async Task CleanupCoreAsync()
    {
        foreach (var feature in _features)
        {
            await feature.OnTestMethodCompletedAsync(this);
        }

        await base.CleanupCoreAsync();
    }

    /// <inheritdoc/>
    protected override async Task OnTestCompletedAsync(TestCompletion completion)
    {
        await base.OnTestCompletedAsync(completion);
        foreach (var feature in _features)
        {
            await feature.OnTestCompletedAsync(this, completion);
        }
    }

    void ITestFeatureHost.ReportFailure(string message, string? summary) => ReportFailure(message, summary);

    void ITestFeatureHost.ReportWarning(string message, string? summary) => ReportWarning(message, summary);
}