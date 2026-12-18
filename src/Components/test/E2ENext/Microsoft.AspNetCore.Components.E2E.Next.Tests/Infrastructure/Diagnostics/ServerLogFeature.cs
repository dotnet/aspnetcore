// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using Microsoft.AspNetCore.Components.Testing;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

// Records what each app that the test starts logs for the test (see ServerLog): it adds the recorder to the app
// (ServerLogAppServices), tells a dedicated app its test, so that the app attributes everything it logs to the test, and
// starts the test's view of the log when the test gets the app. It reports the errors that an app logs for the test and
// the test doesn't expect (see AllowErrorsAttribute, UnexpectedErrorsSettings), and keeps each app's log of a test that
// keeps its artifacts.
internal sealed class ServerLogFeature : TestFeature
{
    private readonly object _lock = new();
    private readonly Dictionary<AppInstance, ServerLogs?> _serverLogs = new();

    // What the app logged while the test ran (see BlazorPageTest.GetServerLog).
    public ServerLog GetServerLog(AppInstance app, ServerLogScope scope)
    {
        ArgumentNullException.ThrowIfNull(app);

        ServerLogs? logs;
        lock (_lock)
        {
            if (!_serverLogs.TryGetValue(app, out logs))
            {
                throw new InvalidOperationException(
                    $"The test didn't start the app '{app.Name}'. Start it with StartAppAsync in the test to read its log.");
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

    public override void OnAppStarting(ITestFeatureHost test, AppStartOptions options)
    {
        options.ConfigureTestServices(ServerLogAppServices.Add);
        if (options.Dedicated)
        {
            options.EnvironmentVariables[ServerLogAppServices.DedicatedTestSessionVariable] = test.TestSessionId;
        }
    }

    public override async Task OnAppStartedAsync(ITestFeatureHost test, AppInstance app)
    {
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
                new ServerLog(source, test.TestSessionId, ServerLogScope.Test, cursor),
                new ServerLog(source, test.TestSessionId, ServerLogScope.App, cursor));
            foreach (var attribute in AllowErrorsAttribute.GetAll(test.TestClass, test.TestCase.Method))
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

    public override async Task OnTestMethodCompletedAsync(ITestFeatureHost test)
    {
        if (UnexpectedErrorsSettings.Severity is UnexpectedErrorsSeverity.None)
        {
            return;
        }

        foreach (var (app, logs) in GetLogs())
        {
            try
            {
                if (app.IsDedicated)
                {
                    // What finalizers log belongs to the test of a dedicated app, so it mustn't depend on when the
                    // runtime collects garbage.
                    await app.CollectGarbageAsync();
                }

                var errors = await logs.Test.GetUnexpectedErrorsAsync();
                if (errors.Count > 0)
                {
                    var report = ServerLog.CreateUnexpectedErrorsReport(logs.Test.AppName, errors);
                    UnexpectedErrorsSettings.Report(test, report.Text, report.Summary);
                }
            }
            catch (Exception exception) when (!test.TestMethodPassed)
            {
                // The test already failed, maybe because the app stopped, so don't hide its failure.
                UnexpectedErrorsSettings.Report(test, $"Couldn't read the server log of the app '{logs.Test.AppName}': {exception.Message}", summary: null);
            }
        }
    }

    public override async Task OnTestCompletedAsync(ITestFeatureHost test, TestCompletion completion)
    {
        if (!completion.KeepsArtifacts)
        {
            return;
        }

        var logs = GetLogs();
        foreach (var (app, log) in logs)
        {
            var otherInstances = logs.Count(other => other.App.Name == app.Name) > 1;
            await SaveAsync(completion, app, log.App, otherInstances);
        }
    }

    private (AppInstance App, ServerLogs Logs)[] GetLogs()
    {
        lock (_lock)
        {
            return _serverLogs
                .Where(entry => entry.Value is not null)
                .Select(entry => (entry.Key, entry.Value!))
                .ToArray();
        }
    }

    // Saves what the app logged since the test started, with the test's own entries marked, and adds the test's own
    // entries to its timeline.
    private static async Task SaveAsync(TestCompletion completion, AppInstance app, ServerLog log, bool otherInstances)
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
                    completion.AddTimelineEvent(source, entry.ToString(), entry.Timestamp);
                }
            }
        }
        catch (Exception exception)
        {
            text = $"Couldn't read the server log: {exception.Message}";
        }

        await completion.WriteFileAsync($"{app.Name}-{app.Id}.server-log.txt", text, "server-log");
    }

    private sealed record ServerLogs(ServerLog Test, ServerLog App);
}
