// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

// A part of the suite's test infrastructure, such as the browser console. BlazorPageTest creates its features for each
// test, and passes them the events of the test's lifecycle that Components.Testing raises, in the order of its list.
internal abstract class TestFeature
{
    // The test is about to start an app, or to get the instance that already runs with the same options.
    public virtual void OnAppStarting(ITestFeatureHost test, AppStartOptions options)
    {
    }

    // The test got a running app.
    public virtual Task OnAppStartedAsync(ITestFeatureHost test, AppInstance app) => Task.CompletedTask;

    // The test created a browser context, before any page loads.
    public virtual Task OnContextCreatedAsync(ITestFeatureHost test, IBrowserContext context) => Task.CompletedTask;

    // The test method ended: the feature's checks report what they find (ITestFeatureHost.ReportFailure, ReportWarning).
    public virtual Task OnTestMethodCompletedAsync(ITestFeatureHost test) => Task.CompletedTask;

    // The test ended, and its outcome is final: a failed test keeps what the feature recorded.
    public virtual Task OnTestCompletedAsync(ITestFeatureHost test, TestCompletion completion) => Task.CompletedTask;
}

// What a feature knows about its test, and how it reports a failure. BlazorPageTest implements it.
internal interface ITestFeatureHost
{
    string TestSessionId { get; }

    Type TestClass { get; }

    UITestCase TestCase { get; }

    TestOptions Options { get; }

    bool TestMethodPassed { get; }

    void ReportFailure(string message, string? summary);

    void ReportWarning(string message, string? summary);
}
