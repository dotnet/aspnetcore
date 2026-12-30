// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Xunit.v3;

namespace Microsoft.AspNetCore.InternalTesting;

/// <summary>
/// Adds support for <see cref="RetryAttribute"/>, <see cref="RepeatAttribute"/>, and
/// <see cref="ITestMethodLifecycle"/> to the xUnit.net v3 test pipeline.
/// </summary>
internal sealed class AspNetTestRunner : XunitTestRunner
{
    private static readonly AspNetTestRunner _instance = new();

    private AspNetTestRunner()
    {
    }

    public static void Install() => XunitTestRunner.Instance = _instance;

    protected override async ValueTask<TimeSpan> RunTest(XunitTestRunnerContext ctxt)
    {
        var retryAttribute = GetAttribute<RetryAttribute>(ctxt);
        if (retryAttribute is null)
        {
            return await RunTestWithRepeatAsync(ctxt).ConfigureAwait(false);
        }

        var totalTimeTaken = TimeSpan.Zero;
        var numAttempts = Math.Max(1, retryAttribute.MaxRetries);
        for (var attempt = 1; attempt <= numAttempts; attempt++)
        {
            totalTimeTaken += await RunTestWithRepeatAsync(ctxt).ConfigureAwait(false);
            if (!ctxt.Aggregator.HasExceptions)
            {
                break;
            }
            else if (attempt < numAttempts)
            {
                Xunit.TestContext.Current.TestOutputHelper?.WriteLine(
                    $"[{ctxt.Test.TestDisplayName}] Attempt {attempt} of {retryAttribute.MaxRetries} failed due to {ctxt.Aggregator.ToException()}");
                await Task.Delay(5000).ConfigureAwait(false);
                ctxt.Aggregator.Clear();
            }
        }

        return totalTimeTaken;
    }

    private async ValueTask<TimeSpan> RunTestWithRepeatAsync(XunitTestRunnerContext ctxt)
    {
        var repeatAttribute = GetAttribute<RepeatAttribute>(ctxt);
        if (repeatAttribute is null)
        {
            return await base.RunTest(ctxt).ConfigureAwait(false);
        }

        var repeatContext = new RepeatContext(repeatAttribute.RunCount);
        RepeatContext.Current = repeatContext;

        var timeTaken = TimeSpan.Zero;
        for (repeatContext.CurrentIteration = 0; repeatContext.CurrentIteration < repeatContext.Limit; repeatContext.CurrentIteration++)
        {
            timeTaken = await base.RunTest(ctxt).ConfigureAwait(false);
            if (ctxt.Aggregator.HasExceptions)
            {
                return timeTaken;
            }
        }

        return timeTaken;
    }

    protected override async ValueTask<TimeSpan> InvokeTest(XunitTestRunnerContext ctxt, object testClassInstance)
    {
        var testClass = ctxt.Test.TestMethod.TestClass.Class;
        var context = new TestContext(testClass, ctxt.ConstructorArguments, ctxt.Method, ctxt.MethodArguments, Xunit.TestContext.Current.TestOutputHelper);
        var lifecycleHooks = GetLifecycleHooks(testClassInstance, testClass, ctxt.Method).ToList();
        var cancellationToken = ctxt.CancellationTokenSource.Token;

        await ctxt.Aggregator.RunAsync(async () =>
        {
            foreach (var lifecycleHook in lifecycleHooks)
            {
                await lifecycleHook.OnTestStartAsync(context, cancellationToken).ConfigureAwait(false);
            }
        }).ConfigureAwait(false);

        var time = TimeSpan.Zero;
        if (!ctxt.Aggregator.HasExceptions)
        {
            // xUnit.net v2 ran tests under a synchronization context that posted continuations to dedicated threads. v3
            // does not, so a continuation can run inline on the thread that completes a task. Preserve the v2 behavior.
            var previousSyncContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(previousSyncContext ?? DedicatedThreadSynchronizationContext.Instance);
            ValueTask<TimeSpan> invokeTask;
            try
            {
                invokeTask = base.InvokeTest(ctxt, testClassInstance);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previousSyncContext);
            }

            time = await invokeTask.ConfigureAwait(false);
        }

        await ctxt.Aggregator.RunAsync(async () =>
        {
            var exception = ctxt.Aggregator.HasExceptions ? ctxt.Aggregator.ToException() : null;
            foreach (var lifecycleHook in lifecycleHooks)
            {
                await lifecycleHook.OnTestEndAsync(context, exception, cancellationToken).ConfigureAwait(false);
            }
        }).ConfigureAwait(false);

        return time;
    }

    protected override async ValueTask DisposeTestClassInstance(XunitTestRunnerContext ctxt, object testClassInstance)
    {
        await base.DisposeTestClassInstance(ctxt, testClassInstance).ConfigureAwait(false);

        // xUnit.net v2 called both IAsyncLifetime.DisposeAsync and IDisposable.Dispose, but v3 only calls
        // DisposeAsync when it is available. Preserve the v2 behavior for test classes that implement both.
        if (testClassInstance is IAsyncLifetime && testClassInstance is IDisposable disposable)
        {
            ctxt.Aggregator.Run(disposable.Dispose);
        }
    }

    private static TAttribute GetAttribute<TAttribute>(XunitTestRunnerContext ctxt)
        where TAttribute : Attribute
    {
        var testMethod = ctxt.Test.TestMethod.Method;
        return testMethod.GetCustomAttribute<TAttribute>()
            ?? testMethod.DeclaringType.GetCustomAttribute<TAttribute>()
            ?? testMethod.DeclaringType.Assembly.GetCustomAttribute<TAttribute>();
    }

    private static IEnumerable<ITestMethodLifecycle> GetLifecycleHooks(object testClassInstance, Type testClass, MethodInfo testMethod)
    {
        foreach (var attribute in testMethod.GetCustomAttributes(inherit: true).OfType<ITestMethodLifecycle>())
        {
            yield return attribute;
        }

        if (testClassInstance is ITestMethodLifecycle instance)
        {
            yield return instance;
        }

        foreach (var attribute in testClass.GetCustomAttributes(inherit: true).OfType<ITestMethodLifecycle>())
        {
            yield return attribute;
        }

        foreach (var attribute in testClass.Assembly.GetCustomAttributes(inherit: true).OfType<ITestMethodLifecycle>())
        {
            yield return attribute;
        }
    }

    // Like the xUnit.net v2 AsyncTestSyncContext without an inner context, runs each posted continuation on a dedicated
    // thread without a synchronization context, so test code does not compete with the thread pool.
    private sealed class DedicatedThreadSynchronizationContext : SynchronizationContext
    {
        public static readonly DedicatedThreadSynchronizationContext Instance = new();

        public override SynchronizationContext CreateCopy() => this;

        public override void Post(SendOrPostCallback d, object state) =>
            Task.Factory.StartNew(() => d(state), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }
}
