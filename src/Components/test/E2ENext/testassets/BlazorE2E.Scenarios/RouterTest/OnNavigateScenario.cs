// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Routing;

namespace BlazorE2E.Scenarios.RouterTest;

/// <summary>
/// The <c>OnNavigateAsync</c> handler of the Selenium suite's <c>TestRouterWithOnNavigate</c>, for the app's router
/// (<c>Routes</c>). It does nothing until the <c>OnNavigateCases</c> page enables it. The service is scoped, so the
/// behaviors apply only to the circuit, WebAssembly app, or web view page of the test that enabled them.
/// </summary>
/// <remarks>
/// The Selenium suite delayed some navigations for 2 seconds. Here they wait until the test clicks
/// <c>#complete-navigation</c> (<see cref="CompleteNavigation"/>), and the handler records what it does in a log that
/// <c>OnNavigateStatus</c> renders.
/// </remarks>
public sealed class OnNavigateScenario
{
    public const string ExceptionMessage = "This is an uncaught exception.";

    private readonly List<string> _log = new();
    private TaskCompletionSource _navigationCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool IsEnabled { get; private set; }

    public IReadOnlyList<string> Log => _log;

    public event Action Changed;

    public event Action Enabled;

    public void Enable()
    {
        IsEnabled = true;
        Enabled?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>
    /// Completes the navigations that wait for the test.
    /// </summary>
    public void CompleteNavigation()
    {
        var completion = _navigationCompletion;
        _navigationCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        completion.SetResult();
    }

    public Task OnNavigateAsync(NavigationContext context)
    {
        if (!IsEnabled)
        {
            return Task.CompletedTask;
        }

        return context.Path switch
        {
            "router-test/LongPage1" => WaitForTestAsync(context),
            "router-test/LongPage2" => WaitForTestUnlessCanceledAsync(context),
            "router-test/Other" => ThrowAsync(),
            "router-test/WithLazyAssembly" => ThrowSynchronously(),
            "router-test/WithParameters/name/Abc" => WaitUntilCanceledAsync(context),
            _ => Task.CompletedTask,
        };
    }

    // The router shows its Navigating content until the test completes the navigation.
    private async Task WaitForTestAsync(NavigationContext context)
    {
        Add($"Started {context.Path}");
        await _navigationCompletion.Task;
        Add($"Completed {context.Path}");
    }

    // A later navigation cancels it before the test completes it.
    private async Task WaitForTestUnlessCanceledAsync(NavigationContext context)
    {
        Add($"Started {context.Path}");
        try
        {
            await _navigationCompletion.Task.WaitAsync(context.CancellationToken);
        }
        catch (OperationCanceledException)
        {
            Add($"Canceled {context.Path}");
            throw;
        }

        Add("I'm not happening...");
    }

    private static async Task ThrowAsync()
    {
        await Task.CompletedTask;
        throw new InvalidOperationException(ExceptionMessage);
    }

    private static Task ThrowSynchronously()
        => throw new InvalidOperationException(ExceptionMessage);

    private async Task WaitUntilCanceledAsync(NavigationContext context)
    {
        Add($"Started {context.Path}");
        await Task.Delay(Timeout.Infinite, context.CancellationToken);
    }

    private void Add(string entry)
    {
        _log.Add(entry);
        Changed?.Invoke();
    }
}
