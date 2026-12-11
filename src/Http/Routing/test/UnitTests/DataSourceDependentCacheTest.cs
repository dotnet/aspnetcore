// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing.TestObjects;
using Microsoft.Extensions.Primitives;

namespace Microsoft.AspNetCore.Routing;

public class DataSourceDependentCacheTest
{
    [Fact]
    public void Cache_Initializes_WhenEnsureInitializedCalled()
    {
        // Arrange
        var called = false;

        var dataSource = new DynamicEndpointDataSource();
        var cache = new DataSourceDependentCache<string>(dataSource, (endpoints) =>
        {
            called = true;
            return "hello, world!";
        });

        // Act
        cache.EnsureInitialized();

        // Assert
        Assert.True(called);
        Assert.Equal("hello, world!", cache.Value);
    }

    [Fact]
    public void Cache_DoesNotInitialize_WhenValueCalled()
    {
        // Arrange
        var called = false;

        var dataSource = new DynamicEndpointDataSource();
        var cache = new DataSourceDependentCache<string>(dataSource, (endpoints) =>
        {
            called = true;
            return "hello, world!";
        });

        // Act
        GC.KeepAlive(cache.Value);

        // Assert
        Assert.False(called);
        Assert.Null(cache.Value);
    }

    [Fact]
    public void Cache_Reinitializes_WhenDataSourceChanges()
    {
        // Arrange
        var count = 0;

        var dataSource = new DynamicEndpointDataSource();
        var cache = new DataSourceDependentCache<string>(dataSource, (endpoints) =>
        {
            count++;
            return $"hello, {count}!";
        });

        cache.EnsureInitialized();
        Assert.Equal("hello, 1!", cache.Value);

        // Act
        dataSource.AddEndpoint(null);

        // Assert
        Assert.Equal(2, count);
        Assert.Equal("hello, 2!", cache.Value);
    }

    [Fact]
    public void Cache_CanDispose_WhenUninitialized()
    {
        // Arrange
        var count = 0;

        var dataSource = new DynamicEndpointDataSource();
        var cache = new DataSourceDependentCache<string>(dataSource, (endpoints) =>
        {
            count++;
            return $"hello, {count}!";
        });

        // Act
        cache.Dispose();

        // Assert
        dataSource.AddEndpoint(null);
        Assert.Null(cache.Value);
    }

    [Fact]
    public void Cache_CanDispose_WhenInitialized()
    {
        // Arrange
        var count = 0;

        var dataSource = new DynamicEndpointDataSource();
        var cache = new DataSourceDependentCache<string>(dataSource, (endpoints) =>
        {
            count++;
            return $"hello, {count}!";
        });

        cache.EnsureInitialized();
        Assert.Equal("hello, 1!", cache.Value);

        // Act
        cache.Dispose();

        // Assert
        dataSource.AddEndpoint(null);
        Assert.Equal("hello, 1!", cache.Value); // Ignores update
    }

    [Fact]
    public void Dispose_DoesNotWaitForChangeCallbackUnderTheLock()
    {
        // A change callback that has already started needs the lock to finish, so the registration cannot be
        // disposed while the lock is held. If it is, the callback waits for the lock, the disposal waits for
        // the callback, and disposing the host never completes.
        //
        // The token below hands the test the callback, and its registration waits for that callback to finish
        // the way CancellationChangeToken's registration does. The callback is started only once Dispose is
        // inside the registration, and the test asserts that it finished before the registration returned, so
        // the test cannot pass by letting a wait expire.
        var dataSource = new GatedEndpointDataSource();
        var calls = 0;
        var cache = new DataSourceDependentCache<string>(dataSource, (endpoints) => $"value {++calls}");
        cache.EnsureInitialized();
        Assert.Equal("value 1", cache.Value);

        var token = dataSource.Token;
        var registration = Assert.IsType<GatedRegistration>(token.Registration);
        var callback = Assert.IsAssignableFrom<Action<object>>(token.Callback);

        var disposing = new Thread(cache.Dispose) { IsBackground = true };
        disposing.Start();

        // Dispose has taken the registration and is waiting for a callback. If it were still holding the
        // lock, the callback below could not finish.
        Assert.True(registration.DisposalStarted.Wait(TimeSpan.FromSeconds(10)), "Dispose never reached the registration.");

        var firing = new Thread(() =>
        {
            callback(null);
            registration.CallbackFinishedRunning();
        })
        { IsBackground = true };
        firing.Start();

        Assert.True(firing.Join(TimeSpan.FromSeconds(10)), "The change callback could not finish while the cache was being disposed.");
        Assert.True(disposing.Join(TimeSpan.FromSeconds(10)), "Dispose did not complete.");
        Assert.True(registration.CallbackFinishedBeforeDisposalReturned, "The registration returned before the change callback finished.");
        Assert.Equal(2, calls);
        Assert.Equal("value 2", cache.Value);
    }

    // Hands the test the callback that was registered, and a registration that waits for that callback to
    // finish, which is what CancellationChangeToken's registration does when it is disposed while a callback
    // is running.
    private sealed class GatedChangeToken : IChangeToken
    {
        public Action<object> Callback { get; private set; }

        public GatedRegistration Registration { get; private set; }

        public bool HasChanged => false;

        public bool ActiveChangeCallbacks => true;

        public IDisposable RegisterChangeCallback(Action<object> callback, object state)
        {
            Callback = callback;
            Registration = new GatedRegistration();
            return Registration;
        }
    }

    private sealed class GatedRegistration : IDisposable
    {
        private readonly ManualResetEventSlim _callbackFinishedRunning = new ManualResetEventSlim();

        public ManualResetEventSlim DisposalStarted { get; } = new ManualResetEventSlim();

        // Set only when the callback finished while Dispose was still waiting for it. A callback that finishes
        // after the wait has expired leaves this false, so the test fails instead of passing on a timeout.
        public bool CallbackFinishedBeforeDisposalReturned { get; private set; }

        public void CallbackFinishedRunning() => _callbackFinishedRunning.Set();

        public void Dispose()
        {
            DisposalStarted.Set();
            CallbackFinishedBeforeDisposalReturned = _callbackFinishedRunning.Wait(TimeSpan.FromSeconds(10));
        }
    }

    private sealed class GatedEndpointDataSource : EndpointDataSource
    {
        public GatedChangeToken Token { get; } = new GatedChangeToken();

        public override IReadOnlyList<Endpoint> Endpoints { get; } = new List<Endpoint>();

        public override IChangeToken GetChangeToken() => Token;
    }
}
