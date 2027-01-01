// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

// Records the console of each browser context of the test (see BrowserConsole), reports the errors that the browser logs
// and the test doesn't expect (see AllowErrorsAttribute, UnexpectedErrorsSettings), and keeps each console of a test that
// keeps its artifacts in console-N.txt, numbered in the order of the test's browser contexts.
internal sealed class BrowserConsoleFeature : TestFeature
{
    private readonly object _lock = new();
    private readonly List<BrowserConsole> _consoles = new();

    public override Task OnContextCreatedAsync(ITestFeatureHost test, IBrowserContext context)
    {
        var console = context.GetBrowserConsole();
        foreach (var attribute in AllowErrorsAttribute.GetAll(test.TestClass, test.TestCase.Method))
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

        return Task.CompletedTask;
    }

    public override async Task OnTestMethodCompletedAsync(ITestFeatureHost test)
    {
        if (UnexpectedErrorsSettings.Severity is UnexpectedErrorsSeverity.None)
        {
            return;
        }

        var errors = new List<BrowserConsoleMessage>();
        foreach (var console in GetConsoles())
        {
            // When the test method has failed, a page might not respond anymore, so only report what has arrived.
            errors.AddRange(test.TestMethodPassed
                ? await console.GetUnexpectedErrorsAsync()
                : console.GetReceivedUnexpectedErrors());
        }

        if (errors.Count > 0)
        {
            var report = BrowserConsole.CreateUnexpectedErrorsReport(errors);
            UnexpectedErrorsSettings.Report(test, report.Text, report.Summary);
        }
    }

    public override async Task OnTestCompletedAsync(ITestFeatureHost test, TestCompletion completion)
    {
        if (!completion.KeepsArtifacts)
        {
            return;
        }

        var consoles = GetConsoles();
        for (var i = 0; i < consoles.Length; i++)
        {
            var name = $"console-{i + 1}";
            foreach (var message in consoles[i].GetAllMessages())
            {
                completion.AddTimelineEvent(name, message.ToString(), message.ReceivedAt);
            }

            await completion.WriteFileAsync($"{name}.txt", consoles[i].FormatAll(), "browser-console");
        }
    }

    private BrowserConsole[] GetConsoles()
    {
        lock (_lock)
        {
            return _consoles.ToArray();
        }
    }
}
