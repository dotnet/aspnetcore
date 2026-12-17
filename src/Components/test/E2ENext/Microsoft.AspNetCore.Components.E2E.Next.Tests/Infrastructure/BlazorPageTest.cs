// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Reflection;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Base class of the suite's tests of an app that Components.Testing starts. On top of <see cref="PageTest{TApp}"/>, it
/// adds what the suite's tests of Blazor apps need:
/// <list type="bullet">
///   <item>Each browser context waits for Blazor with the readiness script (see <see cref="BlazorReadinessExtensions"/>), and starts Blazor with the test's <c>Blazor.start</c> options (see <see cref="BlazorStartOptionAttribute"/>).</item>
///   <item>Each browser context records its console (<see cref="BrowserConsole"/>), and each app that the test starts records what it logs for the test (<see cref="ServerLog"/>).</item>
///   <item>The test fails if the browser or an app logs an error that it doesn't expect (see <see cref="AllowErrorsAttribute"/>).</item>
///   <item>A failed test keeps each context's console (<c>console-N.txt</c>) and each app's server log, and its timeline lists them.</item>
/// </list>
/// </summary>
/// <typeparam name="TApp">Any public type from the app's assembly, which the test project references as an app.</typeparam>
public abstract class BlazorPageTest<TApp> : PageTest<TApp>
{
    private readonly object _lock = new();
    private readonly List<BrowserConsole> _consoles = new();
    private readonly Dictionary<AppInstance, ServerLogs?> _serverLogs = new();
    private IReadOnlyList<string> _unexpectedErrors = [];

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
    protected ServerLog GetServerLog(AppInstance app, ServerLogScope scope = ServerLogScope.Test)
    {
        ArgumentNullException.ThrowIfNull(app);

        ServerLogs? logs;
        lock (_lock)
        {
            if (!_serverLogs.TryGetValue(app, out logs))
            {
                throw new InvalidOperationException(
                    $"The test didn't start the app '{app.Name}'. Start it with {nameof(StartAppAsync)} in the test to read its log.");
            }
        }

        if (logs is null)
        {
            throw new ServerLogUnavailableException(
                $"The app '{app.Name}' doesn't record a server log. The suite records it only in apps that " +
                "Components.Testing starts with its startup hook, not in apps with a compiled (Native AOT) harness.");
        }

        return scope is ServerLogScope.App ? logs.App : logs.Test;
    }

    /// <summary>
    /// Adds the suite's infrastructure to every app that the test starts (see <see cref="SuiteAppServices"/>), and tells a
    /// dedicated app its test, so that its server log attributes everything to the test.
    /// </summary>
    /// <param name="options">The options that the app starts with.</param>
    protected override void ConfigureEveryApp(AppStartOptions options)
    {
        base.ConfigureEveryApp(options);
        options.ConfigureTestServices(SuiteAppServices.Add);
        if (options.Dedicated)
        {
            options.EnvironmentVariables[SuiteAppServices.DedicatedTestSessionVariable] = TestSessionId;
        }
    }

    /// <summary>Starts the test's view of what <paramref name="app"/> logs, from now on.</summary>
    /// <param name="app">The running app.</param>
    /// <returns>A task that completes when the test can read the app's log.</returns>
    protected override async Task OnAppStartedAsync(AppInstance app)
    {
        await base.OnAppStartedAsync(app);
        lock (_lock)
        {
            if (_serverLogs.ContainsKey(app))
            {
                return;
            }
        }

        var source = new HttpServerLogSource(app);
        ServerLogs? logs = null;
        try
        {
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var cursor = await source.GetCursorAsync(cancellation.Token);
            logs = new ServerLogs(
                new ServerLog(source, TestSessionId, ServerLogScope.Test, cursor),
                new ServerLog(source, TestSessionId, ServerLogScope.App, cursor));
            foreach (var attribute in GetAllowErrorsAttributes())
            {
                foreach (var log in new[] { logs.Test, logs.App })
                {
                    if (attribute.Text is { } text)
                    {
                        log.AllowErrors(text);
                    }
                    else
                    {
                        log.AllowAllErrors();
                    }
                }
            }
        }
        catch (ServerLogUnavailableException)
        {
        }

        lock (_lock)
        {
            _serverLogs.TryAdd(app, logs);
        }
    }

    /// <summary>
    /// Prepares each browser context of the test: records its console, installs the readiness script, and starts Blazor
    /// with the test's options. Derived classes call it first.
    /// </summary>
    /// <param name="context">The new browser context.</param>
    /// <returns>A task that completes when the context is ready.</returns>
    protected override async Task ConfigureContextAsync(IBrowserContext context)
    {
        await base.ConfigureContextAsync(context);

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

        lock (_lock)
        {
            _consoles.Add(console);
        }

        await BlazorReadinessExtensions.InstallAsync(context);
        if (Options.GetBlazorStartOptions() is { IsEmpty: false } blazorStart)
        {
            await context.ConfigureBlazorStartAsync(blazorStart);
        }
    }

    /// <summary>
    /// Fails the test if the browser or an app that the test started logged an error that the test doesn't expect (see
    /// <see cref="AllowErrorsAttribute"/>). If the test already failed, it writes the errors to the test's output instead,
    /// and the test's failure message ends with a summary of them.
    /// </summary>
    /// <returns>A task that completes when the checks have run.</returns>
    protected override async Task CleanupCoreAsync()
    {
        var reports = new List<UnexpectedErrorsReport>();
        await CollectBrowserErrorsAsync(reports);
        await CollectServerErrorsAsync(reports);
        _unexpectedErrors = reports.Select(report => report.Text).ToArray();
        if (!TestMethodPassed && reports.Count > 0)
        {
            AddToFailureMessage(
                string.Join(Environment.NewLine + Environment.NewLine, reports.Select(report => report.Summary)) +
                Environment.NewLine + "The test's output has the errors in full.");
        }

        await UnexpectedErrors.ReportAsync(reports, TestMethodPassed, Output);
        await base.CleanupCoreAsync();
    }

    /// <summary>
    /// Keeps each context's console and each app's server log with the artifacts of a failed test, and lists them in its
    /// timeline.
    /// </summary>
    /// <param name="artifacts">The artifacts of the failed test.</param>
    /// <returns>A task that completes when the files are written.</returns>
    protected override async Task SaveArtifactsAsync(FailedTestArtifacts artifacts)
    {
        await base.SaveArtifactsAsync(artifacts);

        BrowserConsole[] consoles;
        (AppInstance App, ServerLog Log)[] logs;
        lock (_lock)
        {
            consoles = _consoles.ToArray();
            logs = _serverLogs
                .Where(entry => entry.Value is not null)
                .Select(entry => (entry.Key, entry.Value!.App))
                .ToArray();
        }

        for (var i = 0; i < consoles.Length; i++)
        {
            await SaveBrowserConsoleAsync(artifacts, $"console-{i + 1}", consoles[i]);
        }

        foreach (var (app, log) in logs)
        {
            var otherInstances = logs.Count(other => other.App.Name == app.Name) > 1;
            await SaveServerLogAsync(artifacts, app, log, otherInstances);
        }
    }

    /// <summary>Adds the errors that the test didn't expect to the manifest of a failed test.</summary>
    /// <param name="details">The details, by name.</param>
    protected override void AddFailureDetails(IDictionary<string, string> details)
    {
        base.AddFailureDetails(details);
        if (_unexpectedErrors.Count > 0)
        {
            details["unexpectedErrors"] = string.Join(Environment.NewLine + Environment.NewLine, _unexpectedErrors);
        }
    }

    // The errors that the test's browser contexts logged and the test doesn't expect.
    private async Task CollectBrowserErrorsAsync(List<UnexpectedErrorsReport> reports)
    {
        BrowserConsole[] consoles;
        lock (_lock)
        {
            consoles = _consoles.ToArray();
        }

        var errors = new List<BrowserConsoleMessage>();
        foreach (var console in consoles)
        {
            // When the test method has failed, a page might not respond anymore, so only report what has arrived.
            errors.AddRange(TestMethodPassed
                ? await console.GetUnexpectedErrorsAsync()
                : console.GetReceivedUnexpectedErrors());
        }

        if (errors.Count > 0)
        {
            reports.Add(BrowserConsole.CreateUnexpectedErrorsReport(errors));
        }
    }

    // The errors that the apps logged for the test and the test doesn't expect.
    private async Task CollectServerErrorsAsync(List<UnexpectedErrorsReport> reports)
    {
        (AppInstance App, ServerLog Log)[] logs;
        lock (_lock)
        {
            logs = _serverLogs
                .Where(entry => entry.Value is not null)
                .Select(entry => (entry.Key, entry.Value!.Test))
                .ToArray();
        }

        foreach (var (app, log) in logs)
        {
            try
            {
                if (app.IsDedicated)
                {
                    // What finalizers log belongs to the test of a dedicated app, so it mustn't depend on when the
                    // runtime collects garbage.
                    await app.CollectGarbageAsync();
                }

                var errors = await log.GetUnexpectedErrorsAsync();
                if (errors.Count > 0)
                {
                    reports.Add(ServerLog.CreateUnexpectedErrorsReport(log.AppName, errors));
                }
            }
            catch (Exception exception) when (!TestMethodPassed)
            {
                // The test already failed, maybe because the app stopped, so don't hide its failure.
                var message = $"Couldn't read the server log of the app '{log.AppName}': {exception.Message}";
                reports.Add(new(message, message));
            }
        }
    }

    private IEnumerable<AllowErrorsAttribute> GetAllowErrorsAttributes()
    {
        var testClass = GetType();
        return testClass.Assembly.GetCustomAttributes<AllowErrorsAttribute>()
            .Concat(testClass.GetCustomAttributes<AllowErrorsAttribute>(inherit: true))
            .Concat(TestCase.Method.GetCustomAttributes<AllowErrorsAttribute>(inherit: true));
    }

    // Saves everything that a context's console logged, and adds it to the timeline. The suite numbers the consoles in
    // the order of the test's browser contexts.
    private static async Task SaveBrowserConsoleAsync(FailedTestArtifacts artifacts, string name, BrowserConsole console)
    {
        foreach (var message in console.GetAllMessages())
        {
            artifacts.AddTimelineEvent(name, message.ToString(), message.ReceivedAt);
        }

        await artifacts.WriteFileAsync($"{name}.txt", console.FormatAll(), "browser-console");
    }

    // Saves what the app logged since the test started, with the test's own entries marked, and adds the test's own
    // entries to its timeline.
    private static async Task SaveServerLogAsync(FailedTestArtifacts artifacts, AppInstance app, ServerLog log, bool otherInstances)
    {
        string text;
        try
        {
            text = await log.FormatAllAsync();
            var source = otherInstances ? $"server:{app.Name}-{app.Id}" : $"server:{app.Name}";
            foreach (var entry in await log.GetAllEntriesAsync())
            {
                if (entry.IsFromTest && TestTimeline.Lists(entry))
                {
                    artifacts.AddTimelineEvent(source, entry.ToString(), entry.Timestamp);
                }
            }
        }
        catch (Exception exception)
        {
            text = $"Couldn't read the server log: {exception.Message}";
        }

        await artifacts.WriteFileAsync($"{app.Name}-{app.Id}.server-log.txt", text, "server-log");
    }

    private sealed record ServerLogs(ServerLog Test, ServerLog App);
}
