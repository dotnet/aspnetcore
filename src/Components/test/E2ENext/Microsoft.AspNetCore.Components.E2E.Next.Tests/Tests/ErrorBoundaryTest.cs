// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.Scenarios.ErrorBoundaries;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[UITest]
[RequiresInteractivity]
// The scenarios throw InvalidTimeZoneException on purpose, and error boundaries log the exceptions that they catch.
[AllowErrors(nameof(InvalidTimeZoneException))]
public partial class ErrorBoundaryTest : ScenarioTest
{
    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await NavigateToScenarioAsync("error-boundary");
    }

    [TestMethod]
    [DataRow("event-sync")]
    [DataRow("event-async")]
    [DataRow("event-nonrendering-sync")]
    [DataRow("event-nonrendering-async")]
    [DataRow("parametersset-sync")]
    [DataRow("parametersset-async")]
    [DataRow("parametersset-cascade-sync")]
    [DataRow("parametersset-cascade-async")]
    [DataRow("afterrender-sync")]
    [DataRow("afterrender-async")]
    [DataRow("while-rendering")]
    [DataRow("dispatch-sync-exception")]
    [DataRow("dispatch-async-exception")]
    public async Task CanHandleExceptions(string triggerId)
    {
        var container = Page.Locator("#error-boundary-container");
        await container.Locator($"#{triggerId}").ClickAsync();

        // The whole UI within the container is replaced by the default error UI
        var descendants = container.Locator("*");
        await Expect(descendants).ToHaveCountAsync(1);
        await Expect(descendants).ToHaveAttributeAsync("class", "blazor-error-boundary");

        await AssertGlobalErrorStateAsync(hasGlobalError: false);
    }

    [TestMethod]
    public async Task CanCreateCustomErrorBoundary()
    {
        var container = Page.Locator("#custom-error-boundary-test");
        var incrementButton = container.Locator(".increment-count");
        var currentCount = container.Locator(".current-count");
        var receivedExceptions = container.Locator(".received-exception");

        await incrementButton.ClickAsync();
        await incrementButton.ClickAsync();
        await Expect(currentCount).ToHaveTextAsync("2");

        // If it throws, we see the custom error boundary
        await container.Locator(".throw-counter-exception").ClickAsync();
        await Expect(receivedExceptions).ToHaveTextAsync(new[] { $"Exception from {nameof(ErrorCausingCounter)}" });
        await AssertGlobalErrorStateAsync(hasGlobalError: false);

        // On recovery, the count is reset, because it's a new instance
        await container.Locator(".recover").ClickAsync();
        await Expect(currentCount).ToHaveTextAsync("0");
        await incrementButton.ClickAsync();
        await Expect(currentCount).ToHaveTextAsync("1");
        await Expect(receivedExceptions).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task HandleCustomErrorBoundaryThatIgnoresErrors()
    {
        var container = Page.Locator("#error-ignorer-test");
        var incrementButton = container.Locator(".increment-count");
        var currentCount = container.Locator(".current-count");

        await incrementButton.ClickAsync();
        await incrementButton.ClickAsync();
        await Expect(currentCount).ToHaveTextAsync("2");

        // If it throws, the child content gets forcibly rebuilt even if the error boundary tries to retain it
        await container.Locator(".throw-counter-exception").ClickAsync();
        await Expect(currentCount).ToHaveTextAsync("0");
        await incrementButton.ClickAsync();
        await Expect(currentCount).ToHaveTextAsync("1");
        await AssertGlobalErrorStateAsync(hasGlobalError: false);
    }

    [TestMethod]
    public async Task CanHandleErrorsInlineInErrorBoundaryContent()
    {
        var container = Page.Locator("#inline-error-test");
        var errorMessage = container.Locator(".error-message");
        await Expect(container.Locator(".normal-content")).ToHaveTextAsync("Hello!");
        await Expect(errorMessage).ToHaveCountAsync(0);

        // If ChildContent throws during rendering, the error boundary handles it
        await container.Locator(".throw-in-childcontent").ClickAsync();
        await Expect(errorMessage).ToContainTextAsync("There was an error: System.InvalidTimeZoneException: Inline exception");
        await AssertGlobalErrorStateAsync(hasGlobalError: false);

        // If the ErrorContent throws during rendering, it gets caught by the "infinite error loop" detection logic and is fatal
        await container.Locator(".throw-in-errorcontent").ClickAsync();
        await AssertGlobalErrorStateAsync(hasGlobalError: true);
        await BrowserConsole.WaitForErrorAsync("Inline exception in error content");
    }

    [TestMethod]
    public async Task CanHandleErrorsAfterDisposingComponent()
    {
        var container = Page.Locator("#error-after-disposal-test");

        await container.Locator(".throw-after-disposing-component").ClickAsync();
        await Expect(container.Locator(".received-exception"))
            .ToHaveTextAsync(new[] { "Delayed asynchronous exception in OnParametersSetAsync" });

        await AssertGlobalErrorStateAsync(hasGlobalError: false);
    }

    [TestMethod]
    [AllowErrors("Non-rendering event failed after removal")]
    public async Task CanHandleNonRenderingEventErrorsAfterDisposingComponent()
    {
        var container = Page.Locator("#nonrendering-error-after-disposal-test");

        await container.Locator(".throw-nonrendering-after-disposal").ClickAsync();
        await Expect(container.Locator(".received-exception"))
            .ToHaveTextAsync(new[] { "Non-rendering event failed after removal" });

        await AssertGlobalErrorStateAsync(hasGlobalError: false);
    }

    [TestMethod]
    [AllowErrors("OnInitializedAsyncError")]
    [AllowErrors("BuildRenderTreeError")]
    public async Task CanHandleErrorsAfterDisposingErrorBoundaryComponent()
    {
        var container = Page.Locator("#multiple-errors-at-once-test");

        await container.Locator(".throw-multiple-errors").ClickAsync();

        // The error boundary is still there, so we see the error message
        await Expect(container.Locator(".error-message")).ToHaveTextAsync(new[] { "OnInitializedAsyncError" });

        await AssertGlobalErrorStateAsync(hasGlobalError: false);
    }

    [TestMethod]
    public async Task CanHandleErrorsAfterDisposingErrorBoundary()
    {
        var container = Page.Locator("#error-after-disposal-test");

        await container.Locator(".throw-after-disposing-errorboundary").ClickAsync();

        // The removed error boundary leaves no UI behind, but it still receives the exception and reports it to its
        // parent. Waiting for that report proves the exception has been handled before checking that it wasn't fatal.
        await Expect(container.Locator(".errors-received-after-disposal")).ToHaveTextAsync("1");

        // We succeed as long as there's no global error and the rest of the UI is still there
        await Expect(container).ToBeVisibleAsync();
        await AssertGlobalErrorStateAsync(hasGlobalError: false);
    }

    [TestMethod]
    public async Task CanHandleMultipleAsyncErrorsFromDescendants()
    {
        var container = Page.Locator("#multiple-child-errors-test");
        var message = "Delayed asynchronous exception in OnParametersSetAsync";

        await container.Locator(".throw-in-children").ClickAsync();
        await Expect(container.Locator(".received-exception")).ToHaveTextAsync(new[] { message, message, message });

        await AssertGlobalErrorStateAsync(hasGlobalError: false);
    }

    private Task AssertGlobalErrorStateAsync(bool hasGlobalError)
        => Expect(Page.Locator("#blazor-error-ui")).ToHaveCSSAsync("display", hasGlobalError ? "block" : "none");
}
