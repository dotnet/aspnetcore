// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Net.Http;
using System.Threading;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Microsoft.AspNetCore.Mvc.FunctionalTests;

// Regression tests for https://github.com/dotnet/aspnetcore/issues/67223:
// concurrent List.Add on the factory's _clients / _derivedFactories tore the
// backing array, surfacing as a NullReferenceException on dispose. Each test
// repeats a few times so the race reproduces reliably against the unfixed code.
public class WebApplicationFactoryThreadSafetyTests
{
    // Enough parallelism to reproduce the race, capped so high-core CI agents aren't overloaded.
    private static int WorkerCount => Math.Clamp(Environment.ProcessorCount, 4, 16);

    private static readonly TimeSpan BarrierTimeout = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task WithWebHostBuilder_ConcurrentCalls_DoNotCorruptDerivedFactories()
    {
        const int perWorker = 50;
        var expected = WorkerCount * perWorker;

        for (var iteration = 0; iteration < 10; iteration++)
        {
            // No server needed: WithWebHostBuilder just appends a derived factory.
            await using var root = new WebApplicationFactory<BasicWebSite.Startup>();

            await RunConcurrently(() =>
            {
                for (var i = 0; i < perWorker; i++)
                {
                    root.WithWebHostBuilder(_ => { });
                }
            });

            var factories = root.Factories;

            // A short count means an entry was dropped; a null slot means the array tore.
            Assert.Equal(expected, factories.Count);
            Assert.All(factories, factory => Assert.NotNull(factory));
        }
    }

    [Fact]
    public async Task CreateClient_ConcurrentCalls_DoNotCorruptClientList()
    {
        const int perWorker = 20;
        var expected = WorkerCount * perWorker;

        for (var iteration = 0; iteration < 5; iteration++)
        {
            var handlers = new ConcurrentBag<DisposeTrackingHandler>();

            await using (var factory = new WebApplicationFactory<BasicWebSite.Startup>())
            {
                // Start the server once so the concurrent calls race only _clients.Add, not StartServer.
                factory.CreateClient().Dispose();

                await RunConcurrently(() =>
                {
                    for (var i = 0; i < perWorker; i++)
                    {
                        var handler = new DisposeTrackingHandler();
                        handlers.Add(handler);
                        factory.CreateDefaultClient(handler);
                    }
                });
            }

            // Only the factory disposes the clients, so an undisposed handler means its client was dropped from the list.
            Assert.Equal(expected, handlers.Count);
            Assert.All(handlers, handler => Assert.True(handler.IsDisposed));
        }
    }

    [Fact]
    public async Task DisposeAsync_DisposesDerivedFactoriesRegisteredDuringClientCleanup()
    {
        var root = new WebApplicationFactory<BasicWebSite.Startup>();
        var childHandler = new DisposeTrackingHandler();
        var registered = false;

        root.CreateDefaultClient(new DisposeTrackingHandler(() =>
        {
            // Registers and starts a child while the root is still disposing its clients.
            root.WithWebHostBuilder(_ => { }).CreateDefaultClient(childHandler);
            registered = true;
        }));

        await root.DisposeAsync();

        Assert.True(registered);
        Assert.True(childHandler.IsDisposed);
    }

    // Lines all workers up on a barrier so the Add calls collide as tightly as possible.
    private static async Task RunConcurrently(Action body)
    {
        var workerCount = WorkerCount;
        using var gate = new Barrier(workerCount);
        var workers = new Task[workerCount];

        for (var w = 0; w < workerCount; w++)
        {
            // Dedicated threads, so workers blocked on the barrier can't starve the thread pool.
            workers[w] = Task.Factory.StartNew(() =>
            {
                if (!gate.SignalAndWait(BarrierTimeout))
                {
                    throw new TimeoutException($"Not all {workerCount} workers reached the barrier within {BarrierTimeout}.");
                }

                body();
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        await Task.WhenAll(workers);
    }

    private sealed class DisposeTrackingHandler(Action onDispose = null) : DelegatingHandler
    {
        public bool IsDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed)
            {
                IsDisposed = true;
                onDispose?.Invoke();
            }

            base.Dispose(disposing);
        }
    }
}
