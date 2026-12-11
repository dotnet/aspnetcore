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
        var dataSource = new ObservableEndpointDataSource();
        var cache = new DataSourceDependentCache<string>(dataSource, (endpoints) => "hello, world!");
        cache.EnsureInitialized();

        var registration = dataSource.Registration;

        var disposing = new Thread(cache.Dispose) { IsBackground = true };
        disposing.Start();
        Assert.True(registration.Disposing.Wait(TimeSpan.FromSeconds(10)));

        // The callback runs on this thread while the disposal is inside the registration.
        var firing = new Thread(dataSource.Fire) { IsBackground = true };
        firing.Start();

        Assert.True(
            firing.Join(TimeSpan.FromSeconds(10)),
            "The change callback could not finish while the cache was being disposed.");

        registration.Continue.Set();
        Assert.True(disposing.Join(TimeSpan.FromSeconds(10)));
        Assert.Equal("hello, world!", cache.Value);
    }

    // Wraps the real registration so the test can hold the disposal at the point where it waits for a change
    // callback that has already started.
    private sealed class ObservableRegistration : IDisposable
    {
        private readonly IDisposable _registration;

        public ObservableRegistration(IDisposable registration) => _registration = registration;

        public ManualResetEventSlim Disposing { get; } = new ManualResetEventSlim();

        public ManualResetEventSlim Continue { get; } = new ManualResetEventSlim();

        public void Dispose()
        {
            Disposing.Set();
            Continue.Wait(TimeSpan.FromSeconds(10));
            _registration.Dispose();
        }
    }

    private sealed class ObservableChangeToken : IChangeToken
    {
        private readonly IChangeToken _token;

        public ObservableChangeToken(IChangeToken token) => _token = token;

        public bool HasChanged => _token.HasChanged;

        public bool ActiveChangeCallbacks => _token.ActiveChangeCallbacks;

        public ObservableRegistration Registration { get; private set; }

        public IDisposable RegisterChangeCallback(Action<object> callback, object state)
        {
            Registration = new ObservableRegistration(_token.RegisterChangeCallback(callback, state));
            return Registration;
        }
    }

    private sealed class ObservableEndpointDataSource : EndpointDataSource
    {
        private CancellationTokenSource _cts = new CancellationTokenSource();
        private ObservableChangeToken _token;

        public override IReadOnlyList<Endpoint> Endpoints { get; } = new List<Endpoint>();

        public ObservableRegistration Registration => _token?.Registration;

        public override IChangeToken GetChangeToken()
        {
            _token ??= new ObservableChangeToken(new CancellationChangeToken(_cts.Token));
            return _token;
        }

        public void Fire()
        {
            var cts = _cts;
            _cts = new CancellationTokenSource();
            _token = null;
            cts.Cancel();
        }
    }
}
