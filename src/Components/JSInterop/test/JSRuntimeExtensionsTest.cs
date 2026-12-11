// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Threading.Tasks.Sources;
using Microsoft.JSInterop.Infrastructure;
using Moq;

namespace Microsoft.JSInterop;

public class JSRuntimeExtensionsTest
{
    [Fact]
    public async Task InvokeAsync_WithParamsArgs()
    {
        // Arrange
        var method = "someMethod";
        var expected = new[] { "a", "b" };
        var jsRuntime = new Mock<IJSRuntime>(MockBehavior.Strict);
        jsRuntime.Setup(s => s.InvokeAsync<string>(method, It.IsAny<object[]>()))
            .Callback<string, object[]>((method, args) =>
            {
                Assert.Equal(expected, args);
            })
            .Returns(new ValueTask<string>("Hello"))
            .Verifiable();

        // Act
        var result = await jsRuntime.Object.InvokeAsync<string>(method, "a", "b");

        // Assert
        Assert.Equal("Hello", result);
        jsRuntime.Verify();
    }

    [Fact]
    public async Task InvokeAsync_WithParamsArgsAndCancellationToken()
    {
        // Arrange
        var method = "someMethod";
        var expected = new[] { "a", "b" };
        var cancellationToken = new CancellationToken();
        var jsRuntime = new Mock<IJSRuntime>(MockBehavior.Strict);
        jsRuntime.Setup(s => s.InvokeAsync<string>(method, cancellationToken, It.IsAny<object[]>()))
            .Callback<string, CancellationToken, object[]>((method, cts, args) =>
            {
                Assert.Equal(expected, args);
            })
            .Returns(new ValueTask<string>("Hello"))
            .Verifiable();

        // Act
        var result = await jsRuntime.Object.InvokeAsync<string>(method, cancellationToken, "a", "b");

        // Assert
        Assert.Equal("Hello", result);
        jsRuntime.Verify();
    }

    [Fact]
    public async Task InvokeVoidAsync_WithoutCancellationToken()
    {
        // Arrange
        var method = "someMethod";
        var args = new[] { "a", "b" };
        var jsRuntime = new Mock<IJSRuntime>(MockBehavior.Strict);
        jsRuntime.Setup(s => s.InvokeAsync<IJSVoidResult>(method, args)).Returns(new ValueTask<IJSVoidResult>(Mock.Of<IJSVoidResult>()));

        // Act
        await jsRuntime.Object.InvokeVoidAsync(method, args);

        jsRuntime.Verify();
    }

    [Fact]
    public async Task InvokeVoidAsync_WithCancellationToken()
    {
        // Arrange
        var method = "someMethod";
        var args = new[] { "a", "b" };
        var jsRuntime = new Mock<IJSRuntime>(MockBehavior.Strict);
        jsRuntime.Setup(s => s.InvokeAsync<IJSVoidResult>(method, It.IsAny<CancellationToken>(), args)).Returns(new ValueTask<IJSVoidResult>(Mock.Of<IJSVoidResult>()));

        // Act
        await jsRuntime.Object.InvokeVoidAsync(method, new CancellationToken(), args);

        jsRuntime.Verify();
    }

    [Fact]
    public async Task InvokeAsync_WithTimeout()
    {
        // Arrange
        var expected = "Hello";
        var method = "someMethod";
        var args = new[] { "a", "b" };
        var jsRuntime = new Mock<IJSRuntime>(MockBehavior.Strict);
        jsRuntime.Setup(s => s.InvokeAsync<string>(method, It.IsAny<CancellationToken>(), args))
            .Callback<string, CancellationToken, object[]>((method, cts, args) =>
            {
                // There isn't a very good way to test when the cts will cancel. We'll just verify that
                // it'll get cancelled eventually.
                Assert.True(cts.CanBeCanceled);
            })
            .Returns(new ValueTask<string>(expected));

        // Act
        var result = await jsRuntime.Object.InvokeAsync<string>(method, TimeSpan.FromMinutes(5), args);

        Assert.Equal(expected, result);
        jsRuntime.Verify();
    }

    [Fact]
    public async Task InvokeAsync_WithTimeout_DoesNotWrapUnrelatedCancellation()
    {
        using var otherCancellation = new CancellationTokenSource();
        CancellationTokenSource? linkedCancellation = null;
        var callStarted = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var jsRuntime = new Mock<IJSRuntime>(MockBehavior.Strict);
        jsRuntime.Setup(s => s.InvokeAsync<string>("someMethod", It.IsAny<CancellationToken>(), It.IsAny<object[]>()))
            .Returns((string identifier, CancellationToken token, object[] args) =>
            {
                linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(token, otherCancellation.Token);
                var linkedToken = linkedCancellation.Token;
                var completion = new TaskCompletionSource<string>();
                linkedToken.Register(() => completion.TrySetCanceled(linkedToken));
                callStarted.TrySetResult(linkedToken);
                return new ValueTask<string>(completion.Task);
            });

        try
        {
            var operation = jsRuntime.Object.InvokeAsync<string>("someMethod", TimeSpan.FromSeconds(10), Array.Empty<object>());
            var linkedToken = await callStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            otherCancellation.Cancel();

            var exception = await Assert.ThrowsAsync<TaskCanceledException>(async () => await operation);
            Assert.Equal(linkedToken, exception.CancellationToken);
        }
        finally
        {
            linkedCancellation?.Dispose();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvokeAsync_WithTimeout_WrapsCancellationFromLinkedToken(bool invokeVoid)
    {
        using var runtimeLifetime = new CancellationTokenSource();
        CancellationTokenSource? linkedCancellation = null;
        CancellationToken linkedToken = default;
        var jsRuntime = new Mock<IJSRuntime>(MockBehavior.Strict);
        jsRuntime.Setup(s => s.InvokeAsync<string>("someMethod", It.IsAny<CancellationToken>(), It.IsAny<object[]>()))
            .Returns((string identifier, CancellationToken token, object[] args) => InvokeWithLinkedToken<string>(token));
        jsRuntime.Setup(s => s.InvokeAsync<IJSVoidResult>("someMethod", It.IsAny<CancellationToken>(), It.IsAny<object[]>()))
            .Returns((string identifier, CancellationToken token, object[] args) => InvokeWithLinkedToken<IJSVoidResult>(token));

        try
        {
            var timeout = TimeSpan.FromMilliseconds(100);
            Func<Task> invoke = invokeVoid
                ? () => jsRuntime.Object.InvokeVoidAsync("someMethod", timeout, Array.Empty<object>()).AsTask()
                : async () => await jsRuntime.Object.InvokeAsync<string>("someMethod", timeout, Array.Empty<object>());

            var exception = await Assert.ThrowsAsync<JSException>(invoke);

            Assert.Equal("The JS interop call 'someMethod' timed out after 100ms.", exception.Message);
            Assert.Equal(linkedToken, Assert.IsType<TaskCanceledException>(exception.InnerException).CancellationToken);
        }
        finally
        {
            linkedCancellation?.Dispose();
        }

        ValueTask<T> InvokeWithLinkedToken<T>(CancellationToken timeoutToken)
        {
            linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(timeoutToken, runtimeLifetime.Token);
            linkedToken = linkedCancellation.Token;
            var completion = new TaskCompletionSource<T>();
            linkedToken.Register(() => completion.TrySetCanceled(linkedToken));
            return new ValueTask<T>(completion.Task);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvokeAsync_WithTimeout_WrapsTokenlessCancellationAfterTimeout(bool invokeVoid)
    {
        var jsRuntime = new Mock<IJSRuntime>(MockBehavior.Strict);
        jsRuntime.Setup(s => s.InvokeAsync<string>("someMethod", It.IsAny<CancellationToken>(), It.IsAny<object[]>()))
            .Returns((string identifier, CancellationToken token, object[] args) => InvokeWithTokenlessCancellation<string>(token));
        jsRuntime.Setup(s => s.InvokeAsync<IJSVoidResult>("someMethod", It.IsAny<CancellationToken>(), It.IsAny<object[]>()))
            .Returns((string identifier, CancellationToken token, object[] args) => InvokeWithTokenlessCancellation<IJSVoidResult>(token));

        var timeout = TimeSpan.FromMilliseconds(100);
        Func<Task> invoke = invokeVoid
            ? () => jsRuntime.Object.InvokeVoidAsync("someMethod", timeout, Array.Empty<object>()).AsTask()
            : async () => await jsRuntime.Object.InvokeAsync<string>("someMethod", timeout, Array.Empty<object>());

        var exception = await Assert.ThrowsAsync<JSException>(invoke);

        Assert.Equal("The JS interop call 'someMethod' timed out after 100ms.", exception.Message);
        Assert.Equal(CancellationToken.None, Assert.IsType<TaskCanceledException>(exception.InnerException).CancellationToken);

        static ValueTask<T> InvokeWithTokenlessCancellation<T>(CancellationToken timeoutToken)
        {
            var completion = new TaskCompletionSource<T>();
            timeoutToken.Register(() => completion.TrySetCanceled());
            return new ValueTask<T>(completion.Task);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvokeAsync_WithTimeout_DoesNotWrapCancellationObservedAfterTimeout(bool invokeVoid)
    {
        using var runtimeLifetime = new CancellationTokenSource();
        CancellationTokenSource? linkedCancellation = null;
        CancellationToken timeoutToken = default;
        CancellationToken linkedToken = default;
        var jsRuntime = new Mock<IJSRuntime>(MockBehavior.Strict);
        jsRuntime.Setup(s => s.InvokeAsync<string>("someMethod", It.IsAny<CancellationToken>(), It.IsAny<object[]>()))
            .Returns((string identifier, CancellationToken token, object[] args) => InvokeWithLinkedToken<string>(token));
        jsRuntime.Setup(s => s.InvokeAsync<IJSVoidResult>("someMethod", It.IsAny<CancellationToken>(), It.IsAny<object[]>()))
            .Returns((string identifier, CancellationToken token, object[] args) => InvokeWithLinkedToken<IJSVoidResult>(token));

        var originalContext = SynchronizationContext.Current;
        var delayedContext = new QueueingSynchronizationContext();
        Task operation;
        try
        {
            SynchronizationContext.SetSynchronizationContext(delayedContext);
            var timeout = TimeSpan.FromMilliseconds(100);
            operation = invokeVoid
                ? jsRuntime.Object.InvokeVoidAsync("someMethod", timeout, Array.Empty<object>()).AsTask()
                : jsRuntime.Object.InvokeAsync<string>("someMethod", timeout, Array.Empty<object>()).AsTask();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(originalContext);
        }

        try
        {
            runtimeLifetime.Cancel();
            Assert.True(timeoutToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(5)));
            Assert.False(operation.IsCompleted);

            delayedContext.RunPendingCallbacks();

            var exception = await Assert.ThrowsAsync<TaskCanceledException>(() => operation);
            Assert.Equal(linkedToken, exception.CancellationToken);
        }
        finally
        {
            linkedCancellation?.Dispose();
        }

        ValueTask<T> InvokeWithLinkedToken<T>(CancellationToken token)
        {
            timeoutToken = token;
            linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(token, runtimeLifetime.Token);
            linkedToken = linkedCancellation.Token;
            var completion = new TaskCompletionSource<T>();
            linkedToken.Register(() => completion.TrySetCanceled(linkedToken));
            return new ValueTask<T>(completion.Task);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvokeAsync_WithTimeout_DoesNotWrapCancellationCompletedBeforeTimeoutWithDelayedContinuations(bool invokeVoid)
    {
        using var runtimeLifetime = new CancellationTokenSource();
        CancellationToken timeoutToken = default;
        HeldContinuationValueTaskSource? operationSource = null;
        var jsRuntime = new Mock<IJSRuntime>(MockBehavior.Strict);
        jsRuntime.Setup(s => s.InvokeAsync<string>("someMethod", It.IsAny<CancellationToken>(), It.IsAny<object[]>()))
            .Returns((string identifier, CancellationToken token, object[] args) => new ValueTask<string>(StartOperation(token), 0));
        jsRuntime.Setup(s => s.InvokeAsync<IJSVoidResult>("someMethod", It.IsAny<CancellationToken>(), It.IsAny<object[]>()))
            .Returns((string identifier, CancellationToken token, object[] args) => new ValueTask<IJSVoidResult>(StartOperation(token), 0));

        var timeout = TimeSpan.FromMilliseconds(100);
        var operation = invokeVoid
            ? jsRuntime.Object.InvokeVoidAsync("someMethod", timeout, Array.Empty<object>()).AsTask()
            : jsRuntime.Object.InvokeAsync<string>("someMethod", timeout, Array.Empty<object>()).AsTask();

        runtimeLifetime.Cancel();
        operationSource!.Cancel(runtimeLifetime.Token);
        Assert.True(timeoutToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(5)));
        Assert.False(operation.IsCompleted);

        operationSource.ReleaseContinuations();

        var exception = await Assert.ThrowsAsync<OperationCanceledException>(() => operation);
        Assert.Equal(runtimeLifetime.Token, exception.CancellationToken);

        HeldContinuationValueTaskSource StartOperation(CancellationToken token)
        {
            timeoutToken = token;
            operationSource = new HeldContinuationValueTaskSource();
            return operationSource;
        }
    }

    [Theory]
    [InlineData("Get")]
    [InlineData("Set")]
    public void Timeout_WrapsSynchronousCancellation(string operation)
    {
        var jsRuntime = new Mock<IJSRuntime>(MockBehavior.Strict);
        jsRuntime.Setup(s => s.GetValueAsync<object>("someProperty", It.IsAny<CancellationToken>()))
            .Returns((string identifier, CancellationToken token) =>
            {
                WaitForCancellation(token);
                token.ThrowIfCancellationRequested();
                return new ValueTask<object>(new object());
            });
        jsRuntime.Setup(s => s.SetValueAsync("someProperty", "value", It.IsAny<CancellationToken>()))
            .Returns((string identifier, string value, CancellationToken token) =>
            {
                WaitForCancellation(token);
                token.ThrowIfCancellationRequested();
                return ValueTask.CompletedTask;
            });

        var timeout = TimeSpan.FromMilliseconds(100);
        Action invoke = operation switch
        {
            "Get" => () => jsRuntime.Object.GetValueAsync<object>("someProperty", timeout),
            "Set" => () => jsRuntime.Object.SetValueAsync("someProperty", "value", timeout),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

        var exception = Assert.Throws<JSException>(invoke);
        Assert.Equal("The JS interop call 'someProperty' timed out after 100ms.", exception.Message);
        Assert.IsType<OperationCanceledException>(exception.InnerException);

        static void WaitForCancellation(CancellationToken token)
        {
            Assert.True(token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5)));
        }
    }

    [Fact]
    public async Task InvokeAsync_WithInfiniteTimeout()
    {
        // Arrange
        var expected = "Hello";
        var method = "someMethod";
        var args = new[] { "a", "b" };
        var jsRuntime = new Mock<IJSRuntime>(MockBehavior.Strict);
        jsRuntime.Setup(s => s.InvokeAsync<string>(method, It.IsAny<CancellationToken>(), args))
            .Callback<string, CancellationToken, object[]>((method, cts, args) =>
            {
                Assert.False(cts.CanBeCanceled);
                Assert.True(cts == CancellationToken.None);
            })
            .Returns(new ValueTask<string>(expected));

        // Act
        var result = await jsRuntime.Object.InvokeAsync<string>(method, Timeout.InfiniteTimeSpan, args);

        Assert.Equal(expected, result);
        jsRuntime.Verify();
    }

    [Fact]
    public async Task InvokeVoidAsync_WithTimeout()
    {
        // Arrange
        var method = "someMethod";
        var args = new[] { "a", "b" };
        var jsRuntime = new Mock<IJSRuntime>(MockBehavior.Strict);
        jsRuntime.Setup(s => s.InvokeAsync<IJSVoidResult>(method, It.IsAny<CancellationToken>(), args))
            .Callback<string, CancellationToken, object[]>((method, cts, args) =>
            {
                // There isn't a very good way to test when the cts will cancel. We'll just verify that
                // it'll get cancelled eventually.
                Assert.True(cts.CanBeCanceled);
            })
            .Returns(new ValueTask<IJSVoidResult>(Mock.Of<IJSVoidResult>()));

        // Act
        await jsRuntime.Object.InvokeVoidAsync(method, TimeSpan.FromMinutes(5), args);

        jsRuntime.Verify();
    }

    [Fact]
    public async Task InvokeVoidAsync_WithInfiniteTimeout()
    {
        // Arrange
        var method = "someMethod";
        var args = new[] { "a", "b" };
        var jsRuntime = new Mock<IJSRuntime>(MockBehavior.Strict);
        jsRuntime.Setup(s => s.InvokeAsync<IJSVoidResult>(method, It.IsAny<CancellationToken>(), args))
            .Callback<string, CancellationToken, object[]>((method, cts, args) =>
            {
                Assert.False(cts.CanBeCanceled);
                Assert.True(cts == CancellationToken.None);
            })
            .Returns(new ValueTask<IJSVoidResult>(Mock.Of<IJSVoidResult>()));

        // Act
        await jsRuntime.Object.InvokeVoidAsync(method, Timeout.InfiniteTimeSpan, args);

        jsRuntime.Verify();
    }

    // Completes immediately but holds completion callbacks, like a runtime that runs continuations later.
    private sealed class HeldContinuationValueTaskSource : IValueTaskSource<string>, IValueTaskSource<IJSVoidResult>
    {
        private readonly object _lock = new();
        private OperationCanceledException? _exception;
        private Action<object?>? _continuation;
        private object? _continuationState;
        private bool _continuationsReleased;

        public void Cancel(CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                _exception = new OperationCanceledException(cancellationToken);
            }
        }

        public void ReleaseContinuations()
        {
            Action<object?>? continuation;
            object? continuationState;
            lock (_lock)
            {
                _continuationsReleased = true;
                continuation = _continuation;
                continuationState = _continuationState;
                _continuation = null;
            }

            continuation?.Invoke(continuationState);
        }

        public ValueTaskSourceStatus GetStatus(short token)
        {
            lock (_lock)
            {
                return _exception is null ? ValueTaskSourceStatus.Pending : ValueTaskSourceStatus.Canceled;
            }
        }

        public void OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags)
        {
            lock (_lock)
            {
                if (!_continuationsReleased)
                {
                    _continuation = continuation;
                    _continuationState = state;
                    return;
                }
            }

            continuation(state);
        }

        string IValueTaskSource<string>.GetResult(short token) => throw GetException();

        IJSVoidResult IValueTaskSource<IJSVoidResult>.GetResult(short token) => throw GetException();

        private OperationCanceledException GetException()
        {
            lock (_lock)
            {
                return _exception ?? throw new InvalidOperationException("The operation has not completed.");
            }
        }
    }

    private sealed class QueueingSynchronizationContext : SynchronizationContext
    {
        private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _callbacks = new();

        public override void Post(SendOrPostCallback d, object? state) => _callbacks.Enqueue((d, state));

        public void RunPendingCallbacks()
        {
            while (_callbacks.TryDequeue(out var callback))
            {
                callback.Callback(callback.State);
            }
        }
    }
}
