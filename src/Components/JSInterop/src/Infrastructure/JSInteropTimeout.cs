// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.JSInterop.Infrastructure;

internal static class JSInteropTimeout
{
    public static ValueTask<T> InvokeAsync<T>(string identifier, TimeSpan timeout, Func<CancellationToken, ValueTask<T>> invoke)
    {
        var timeoutScope = timeout == Timeout.InfiniteTimeSpan ? null : new TimeoutScope(timeout);
        try
        {
            var task = invoke(timeoutScope?.Token ?? CancellationToken.None);
            timeoutScope?.SetOperation(() => task.IsCompleted);
            return AwaitAsync(task, identifier, timeout, timeoutScope);
        }
        catch (OperationCanceledException ex) when (timeoutScope is not null && timeoutScope.TimedOut)
        {
            timeoutScope.Dispose();
            throw CreateTimeoutException(identifier, timeout, ex);
        }
        catch
        {
            timeoutScope?.Dispose();
            throw;
        }
    }

    public static ValueTask InvokeAsync(string identifier, TimeSpan timeout, Func<CancellationToken, ValueTask> invoke)
    {
        var timeoutScope = timeout == Timeout.InfiniteTimeSpan ? null : new TimeoutScope(timeout);
        try
        {
            var task = invoke(timeoutScope?.Token ?? CancellationToken.None);
            timeoutScope?.SetOperation(() => task.IsCompleted);
            return AwaitAsync(task, identifier, timeout, timeoutScope);
        }
        catch (OperationCanceledException ex) when (timeoutScope is not null && timeoutScope.TimedOut)
        {
            timeoutScope.Dispose();
            throw CreateTimeoutException(identifier, timeout, ex);
        }
        catch
        {
            timeoutScope?.Dispose();
            throw;
        }
    }

    private static async ValueTask<T> AwaitAsync<T>(ValueTask<T> task, string identifier, TimeSpan timeout, TimeoutScope? timeoutScope)
    {
        if (timeoutScope is null)
        {
            return await task;
        }

        using (timeoutScope)
        {
            if (!task.IsCompleted)
            {
                // Wait without consuming the result, so the timeout callback can still inspect the operation.
                var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                task.ConfigureAwait(false).GetAwaiter().UnsafeOnCompleted(() => completion.TrySetResult());
                await completion.Task;
            }

            timeoutScope.StopTimeout();
            try
            {
                return await task;
            }
            catch (OperationCanceledException ex) when (timeoutScope.TimedOut)
            {
                throw CreateTimeoutException(identifier, timeout, ex);
            }
        }
    }

    private static async ValueTask AwaitAsync(ValueTask task, string identifier, TimeSpan timeout, TimeoutScope? timeoutScope)
    {
        if (timeoutScope is null)
        {
            await task;
            return;
        }

        using (timeoutScope)
        {
            if (!task.IsCompleted)
            {
                // Wait without consuming the result, so the timeout callback can still inspect the operation.
                var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                task.ConfigureAwait(false).GetAwaiter().UnsafeOnCompleted(() => completion.TrySetResult());
                await completion.Task;
            }

            timeoutScope.StopTimeout();
            try
            {
                await task;
            }
            catch (OperationCanceledException ex) when (timeoutScope.TimedOut)
            {
                throw CreateTimeoutException(identifier, timeout, ex);
            }
        }
    }

    private static JSException CreateTimeoutException(string identifier, TimeSpan timeout, OperationCanceledException innerException)
        => new($"The JS interop call '{identifier}' timed out after {timeout.TotalMilliseconds}ms.", innerException);

    // Runtimes can cancel through a linked token or without a token, and can run completion
    // continuations late, so neither the exception token nor the observation time identifies the cause.
    // The timer callback records whether the operation was still pending before it cancels the token
    // passed to the runtime.
    private sealed class TimeoutScope : IDisposable
    {
        private readonly object _lock = new();
        private readonly CancellationTokenSource _operationCancellation = new();
        private readonly CancellationTokenSource _timeoutCancellation;
        private readonly CancellationTokenRegistration _timeoutRegistration;
        private Func<bool>? _isOperationCompleted;
        private bool _timedOut;

        public TimeoutScope(TimeSpan timeout)
        {
            _timeoutCancellation = new CancellationTokenSource(timeout);
            _timeoutRegistration = _timeoutCancellation.Token.UnsafeRegister(static state => ((TimeoutScope)state!).OnTimeout(), this);
        }

        public CancellationToken Token => _operationCancellation.Token;

        public bool TimedOut
        {
            get
            {
                lock (_lock)
                {
                    return _timedOut;
                }
            }
        }

        public void SetOperation(Func<bool> isOperationCompleted)
        {
            lock (_lock)
            {
                _isOperationCompleted = isOperationCompleted;
            }
        }

        public void StopTimeout() => _timeoutRegistration.Dispose();

        public void Dispose()
        {
            _timeoutRegistration.Dispose();
            _timeoutCancellation.Dispose();
            _operationCancellation.Dispose();
        }

        private void OnTimeout()
        {
            lock (_lock)
            {
                // A timeout that fires before the runtime returns its operation precedes completion.
                _timedOut = _isOperationCompleted is null || !_isOperationCompleted();
            }

            _operationCancellation.Cancel();
        }
    }
}