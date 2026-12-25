// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks.Sources;
using Microsoft.AspNetCore.Connections;

namespace Microsoft.AspNetCore.Server.IIS.Core.IO;

internal abstract class AsyncIOOperation : IValueTaskSource<int>, IValueTaskSource
{
    private static readonly Action<object?> CallbackCompleted = _ => { Debug.Assert(false, "Should not be invoked"); };

    private readonly object _continuationLock = new();
    private Action<object?>? _continuation;
    private object? _state;
    private bool _continuationRegistered;
    private int _result;

    private Exception? _exception;

    public ValueTaskSourceStatus GetStatus(short token)
    {
        if (!ReferenceEquals(Volatile.Read(ref _continuation), CallbackCompleted))
        {
            return ValueTaskSourceStatus.Pending;
        }

        return _exception == null ? ValueTaskSourceStatus.Succeeded : ValueTaskSourceStatus.Faulted;
    }

    public void OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags)
    {
        bool invokeImmediately;

        lock (_continuationLock)
        {
            if (_continuationRegistered)
            {
                ThrowMultipleContinuations();
            }

            _continuationRegistered = true;
            _state = state;
            invokeImmediately = ReferenceEquals(_continuation, CallbackCompleted);

            if (!invokeImmediately)
            {
                Volatile.Write(ref _continuation, continuation);
            }
        }

        if (invokeImmediately)
        {
            new AsyncContinuation(continuation, state).Invoke();
        }
    }

    private static void ThrowMultipleContinuations()
    {
        throw new InvalidOperationException("Multiple awaiters are not allowed");
    }

    void IValueTaskSource.GetResult(short token)
    {
        var exception = _exception;

        ResetOperation();

        if (exception != null)
        {
            throw exception;
        }
    }

    public int GetResult(short token)
    {
        var exception = _exception;
        var result = _result;

        ResetOperation();

        if (exception != null)
        {
            throw exception;
        }

        return result;
    }

    public AsyncContinuation? Invoke()
    {
        if (InvokeOperation(out var hr, out var bytes))
        {
            return Complete(hr, bytes);
        }
        return null;
    }

    protected abstract bool InvokeOperation(out int hr, out int bytes);

    public AsyncContinuation Complete(int hr, int bytes)
    {
        if (hr != NativeMethods.ERROR_OPERATION_ABORTED)
        {
            _result = bytes;
            if (hr != NativeMethods.HR_OK && !IsSuccessfulResult(hr))
            {
                // Treat all errors as the client disconnect
                _exception = new ConnectionResetException("The client has disconnected", Marshal.GetExceptionForHR(hr)!);
            }
        }
        else
        {
            _result = -1;
            _exception = null;
        }

        // Release resources before publishing completion. A continuation registered after
        // completion is published may immediately consume and reuse this operation.
        // In that case, the previous operation must no longer own resources that could
        // be released from the newly initialized operation.
        try
        {
            FreeOperationResources(hr, bytes);
        }
        catch (Exception cleanupException)
        {
            // Do not leave the ValueTask permanently pending if resource cleanup fails.
            _exception = _exception == null
                ? cleanupException
                : new AggregateException("The I/O operation and its resource cleanup both failed.", _exception, cleanupException);
        }

        AsyncContinuation asyncContinuation = default;

        lock (_continuationLock)
        {
            var continuation = _continuation;
            Volatile.Write(ref _continuation, CallbackCompleted);

            if (continuation != null && !ReferenceEquals(continuation, CallbackCompleted))
            {
                asyncContinuation = new AsyncContinuation(continuation, _state);
            }
        }

        return asyncContinuation;
    }

    protected virtual bool IsSuccessfulResult(int hr) => false;

    public virtual void FreeOperationResources(int hr, int bytes) { }

    protected virtual void ResetOperation()
    {
        _exception = null;
        _result = int.MinValue;

        lock (_continuationLock)
        {
            _state = null;
            Volatile.Write(ref _continuation, null);
            _continuationRegistered = false;
        }
    }

    public bool InUse() => Volatile.Read(ref _continuation) is not null;

    public readonly struct AsyncContinuation
    {
        public Action<object?> Continuation { get; }
        public object? State { get; }

        public AsyncContinuation(Action<object?> continuation, object? state)
        {
            Continuation = continuation;
            State = state;
        }

        public void Invoke()
        {
            if (Continuation != null)
            {
                ThreadPool.UnsafeQueueUserWorkItem(Continuation, State, preferLocal: false);
            }
        }
    }
}
