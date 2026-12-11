// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR.Internal;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.AspNetCore.SignalR.Specification.Tests;
using Microsoft.AspNetCore.SignalR.Tests;
using Microsoft.AspNetCore.InternalTesting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using Xunit;

namespace Microsoft.AspNetCore.SignalR.StackExchangeRedis.Tests;

public class RedisHubLifetimeManagerTests : ScaleoutHubLifetimeManagerTests<TestRedisServer>
{
    private TestRedisServer _server;

    public class TestObject
    {
        public string TestProperty { get; set; }
    }

    private RedisHubLifetimeManager<Hub> CreateLifetimeManager(TestRedisServer server, MessagePackHubProtocolOptions messagePackOptions = null, NewtonsoftJsonHubProtocolOptions jsonOptions = null)
    {
        var options = new RedisOptions() { ConnectionFactory = async (t) => await Task.FromResult(new TestConnectionMultiplexer(server)) };
        messagePackOptions = messagePackOptions ?? new MessagePackHubProtocolOptions();
        jsonOptions = jsonOptions ?? new NewtonsoftJsonHubProtocolOptions();
        return new RedisHubLifetimeManager<Hub>(
            NullLogger<RedisHubLifetimeManager<Hub>>.Instance,
            Options.Create(options),
            new DefaultHubProtocolResolver(new IHubProtocol[]
            {
                    new NewtonsoftJsonHubProtocol(Options.Create(jsonOptions)),
                    new MessagePackHubProtocol(Options.Create(messagePackOptions)),
            }, NullLogger<DefaultHubProtocolResolver>.Instance));
    }

    [Fact]
    public async Task CamelCasedJsonIsPreservedAcrossRedisBoundary()
    {
        var server = new TestRedisServer();

        var messagePackOptions = new MessagePackHubProtocolOptions();

        var jsonOptions = new NewtonsoftJsonHubProtocolOptions();
        jsonOptions.PayloadSerializerSettings.ContractResolver = new CamelCasePropertyNamesContractResolver();

        using (var client1 = new TestClient())
        using (var client2 = new TestClient())
        {
            // The sending manager has serializer settings
            var manager1 = CreateLifetimeManager(server, messagePackOptions, jsonOptions);

            // The receiving one doesn't matter because of how we serialize!
            var manager2 = CreateLifetimeManager(server);

            var connection1 = HubConnectionContextUtils.Create(client1.Connection);
            var connection2 = HubConnectionContextUtils.Create(client2.Connection);

            await manager1.OnConnectedAsync(connection1).DefaultTimeout();
            await manager2.OnConnectedAsync(connection2).DefaultTimeout();

            await manager1.SendAllAsync("Hello", new object[] { new TestObject { TestProperty = "Foo" } });

            var message = Assert.IsType<InvocationMessage>(await client2.ReadAsync().DefaultTimeout());
            Assert.Equal("Hello", message.Target);
            Assert.Collection(
                message.Arguments,
                arg0 =>
                {
                    var dict = Assert.IsType<JObject>(arg0);
                    Assert.Collection(dict.Properties(),
                        prop =>
                        {
                            Assert.Equal("testProperty", prop.Name);
                            Assert.Equal("Foo", prop.Value.Value<string>());
                        });
                });
        }
    }

    [Fact]
    public async Task ErrorFromConnectionFactoryLogsAndAllowsDisconnect()
    {
        var server = new TestRedisServer();

        var testSink = new TestSink();
        var logger = new TestLogger("", testSink, true);
        var mockLoggerFactory = new Mock<ILoggerFactory>();
        mockLoggerFactory
            .Setup(m => m.CreateLogger(It.IsAny<string>()))
            .Returns((string categoryName) => (ILogger)logger);
        var loggerT = mockLoggerFactory.Object.CreateLogger<RedisHubLifetimeManager<Hub>>();

        var manager = new RedisHubLifetimeManager<Hub>(
            loggerT,
            Options.Create(new RedisOptions()
            {
                ConnectionFactory = _ => throw new ApplicationException("throw from connect")
            }),
            new DefaultHubProtocolResolver(new IHubProtocol[]
            {
            }, NullLogger<DefaultHubProtocolResolver>.Instance));

        using (var client = new TestClient())
        {
            var connection = HubConnectionContextUtils.Create(client.Connection);

            var ex = await Assert.ThrowsAsync<ApplicationException>(() => manager.OnConnectedAsync(connection)).DefaultTimeout();
            Assert.Equal("throw from connect", ex.Message);

            await manager.OnDisconnectedAsync(connection).DefaultTimeout();
        }

        var logs = testSink.Writes.ToArray();
        Assert.Single(logs);
        Assert.Equal("Error connecting to Redis.", logs[0].Message);
        Assert.Equal("throw from connect", logs[0].Exception.Message);
    }

    // Smoke test that Debug.Asserts in TestSubscriber aren't hit
    [Fact]
    public async Task PatternGroupAndUser()
    {
        var server = new TestRedisServer();
        using (var client = new TestClient())
        {
            var manager = CreateLifetimeManager(server);

            var connection = HubConnectionContextUtils.Create(client.Connection);
            connection.UserIdentifier = "*";

            await manager.OnConnectedAsync(connection).DefaultTimeout();

            var groupName = "*";

            await manager.AddToGroupAsync(connection.ConnectionId, groupName).DefaultTimeout();
        }
    }

    // Regression test:
    // There was a bug where internal state removed the group from the connection on mismatched casing.
    // Meaning we wouldn't remove the connection from the internal group collection and unsubscribe from the Redis channel when the group was empty.
    [Fact]
    public async Task GroupCasingIsRespected()
    {
        var server = new TestRedisServer();

        using (var client = new TestClient())
        {
            var manager = CreateLifetimeManager(server);

            var connection = HubConnectionContextUtils.Create(client.Connection);
            await manager.OnConnectedAsync(connection).DefaultTimeout();

            await manager.AddToGroupAsync(connection.ConnectionId, "customgroup").DefaultTimeout();

            await manager.RemoveFromGroupAsync(connection.ConnectionId, "CUSTOMGROUP").DefaultTimeout();

            var subscriptions = Assert.Single(server.GetSubscriptions(),
            // Using 'Contains' so we don't have to worry about the format of the channel prefix
            channel => channel.Key.ToString().Contains("customgroup"));

            Assert.Single(subscriptions.Value);

            await manager.OnDisconnectedAsync(connection).DefaultTimeout();
        }

        var subscription = Assert.Single(server.GetSubscriptions(),
            // Using 'Contains' so we don't have to worry about the format of the channel prefix
            channel => channel.Key.ToString().Contains("customgroup"));

        // Our TestSubscriber doesn't remove the subscription when the last subscriber leaves, but it does remove the callbacks which we can check
        Assert.Empty(subscription.Value);
    }

    [Fact]
    public async Task OnDisconnectedAsyncRemovesRemainingGroupsWhenOneUnsubscribeFails()
    {
        var server = new TestRedisServer();

        using (var client = new TestClient())
        {
            var manager = CreateLifetimeManager(server);

            var connection = HubConnectionContextUtils.Create(client.Connection);
            await manager.OnConnectedAsync(connection).DefaultTimeout();

            await manager.AddToGroupAsync(connection.ConnectionId, "group1").DefaultTimeout();
            await manager.AddToGroupAsync(connection.ConnectionId, "group2").DefaultTimeout();

            server.UnsubscribeExceptionFactory = channel =>
                channel.ToString().Contains("group1") ? new InvalidOperationException("Unsubscribe failed.") : null;

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => manager.OnDisconnectedAsync(connection)).DefaultTimeout();
            Assert.Equal("Unsubscribe failed.", exception.Message);
        }

        var subscription = Assert.Single(server.GetSubscriptions(),
            channel => channel.Key.ToString().Contains("group2"));
        Assert.Empty(subscription.Value);
    }

    [Fact]
    public async Task FailedGroupSubscribeRollsBackGroupAndSubscriptionState()
    {
        var server = new TestRedisServer();

        using (var client1 = new TestClient())
        using (var client2 = new TestClient())
        {
            var manager = CreateLifetimeManager(server);

            var connection1 = HubConnectionContextUtils.Create(client1.Connection);
            var connection2 = HubConnectionContextUtils.Create(client2.Connection);
            await manager.OnConnectedAsync(connection1).DefaultTimeout();
            await manager.OnConnectedAsync(connection2).DefaultTimeout();

            server.SubscribeExceptionFactory = channel =>
                channel.ToString().Contains("retry-group") ? new InvalidOperationException("Subscribe failed.") : null;

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => manager.AddToGroupAsync(connection1.ConnectionId, "retry-group")).DefaultTimeout();
            Assert.Equal("Subscribe failed.", exception.Message);

            server.SubscribeExceptionFactory = null;
            await manager.AddToGroupAsync(connection2.ConnectionId, "retry-group").DefaultTimeout();
            await manager.AddToGroupAsync(connection1.ConnectionId, "retry-group").DefaultTimeout();

            var subscription = Assert.Single(server.GetSubscriptions(),
                channel => channel.Key.ToString().Contains("retry-group"));
            Assert.Single(subscription.Value);

            await manager.OnDisconnectedAsync(connection2).DefaultTimeout();
            Assert.Single(subscription.Value);

            await manager.OnDisconnectedAsync(connection1).DefaultTimeout();
            Assert.Empty(subscription.Value);
        }
    }

    [Fact]
    public async Task OnConnectedAsyncWaitsForRedisConnectionStartedByConstructor()
    {
        var server = new TestRedisServer();
        var subscriberRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseSubscriber = new ManualResetEventSlim();

        var options = new RedisOptions()
        {
            ConnectionFactory = async _ =>
            {
                // Finish connecting off the constructor's thread, so blocking GetSubscriber below does not block the test.
                await Task.Yield();
                return new TestConnectionMultiplexer(server)
                {
                    // Hold the startup connection between getting the multiplexer and getting its subscriber.
                    OnGetSubscriber = () =>
                    {
                        subscriberRequested.TrySetResult();
                        releaseSubscriber.Wait(TimeSpan.FromSeconds(30));
                    }
                };
            }
        };

        // Create the manager on the thread pool, so the connection its constructor starts does not block a thread of the test's
        // synchronization context.
        var manager = await Task.Run(() => new RedisHubLifetimeManager<Hub>(
            NullLogger<RedisHubLifetimeManager<Hub>>.Instance,
            Options.Create(options),
            new DefaultHubProtocolResolver(new IHubProtocol[] { new NewtonsoftJsonHubProtocol() }, NullLogger<DefaultHubProtocolResolver>.Instance)));

        await subscriberRequested.Task.DefaultTimeout();

        using var client = new TestClient();
        var connection = HubConnectionContextUtils.Create(client.Connection);

        // The client connects while the manager is still connecting to Redis, so it must wait for that to finish.
        var connectTask = manager.OnConnectedAsync(connection);
        Assert.False(connectTask.IsCompleted, connectTask.Exception?.ToString());

        releaseSubscriber.Set();
        await connectTask.DefaultTimeout();

        await manager.SendConnectionAsync(connection.ConnectionId, "Hello", new object[] { "World" }).DefaultTimeout();
        var message = Assert.IsType<InvocationMessage>(await client.ReadAsync().DefaultTimeout());
        Assert.Equal("Hello", message.Target);
    }

    [Fact]
    public async Task OnConnectedAsyncWaitsForStartupSubscriptionsToComplete()
    {
        var server = new TestRedisServer();
        var subscribeRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseSubscription = new ManualResetEventSlim();

        // Hold the last startup subscription, so the subscriber is set and the earlier subscriptions are done, but startup is not.
        server.SubscribeExceptionFactory = channel =>
        {
            if (channel.ToString().Contains(":internal:return:") && subscribeRequested.TrySetResult())
            {
                releaseSubscription.Wait(TimeSpan.FromSeconds(30));
            }
            return null;
        };

        var options = new RedisOptions()
        {
            ConnectionFactory = async _ =>
            {
                // Finish connecting off the constructor's thread, so blocking the subscription above does not block the test.
                await Task.Yield();
                return new TestConnectionMultiplexer(server);
            }
        };

        var manager = await Task.Run(() => new RedisHubLifetimeManager<Hub>(
            NullLogger<RedisHubLifetimeManager<Hub>>.Instance,
            Options.Create(options),
            new DefaultHubProtocolResolver(new IHubProtocol[] { new NewtonsoftJsonHubProtocol() }, NullLogger<DefaultHubProtocolResolver>.Instance)));

        await subscribeRequested.Task.DefaultTimeout();

        using var client = new TestClient();
        var connection = HubConnectionContextUtils.Create(client.Connection);

        // The client connects while the startup subscriptions are still in progress, so it must wait for them to finish.
        var connectTask = manager.OnConnectedAsync(connection);
        Assert.False(connectTask.IsCompleted, connectTask.Exception?.ToString());

        releaseSubscription.Set();
        await connectTask.DefaultTimeout();

        // SendAllAsync goes through the Redis "all" channel, so this checks the backplane, not just the local connection.
        await manager.SendAllAsync("Hello", new object[] { "World" }).DefaultTimeout();
        var message = Assert.IsType<InvocationMessage>(await client.ReadAsync().DefaultTimeout());
        Assert.Equal("Hello", message.Target);

        await manager.OnDisconnectedAsync(connection).DefaultTimeout();
    }

    [Fact]
    public async Task OnConnectedAsyncDisposesConnectionWhenSetupFailsBeforeSubscribing()
    {
        var server = new TestRedisServer();
        var connections = new List<TestConnectionMultiplexer>();
        var throwingLogger = new ThrowOnceLogger();

        var options = new RedisOptions()
        {
            ConnectionFactory = _ =>
            {
                var connection = new TestConnectionMultiplexer(server);
                lock (connections)
                {
                    connections.Add(connection);
                }
                return Task.FromResult<StackExchange.Redis.IConnectionMultiplexer>(connection);
            }
        };

        // The logger throws while the constructor's startup logs its connection status, after the multiplexer is created.
        var manager = new RedisHubLifetimeManager<Hub>(
            throwingLogger,
            Options.Create(options),
            new DefaultHubProtocolResolver(new IHubProtocol[] { new NewtonsoftJsonHubProtocol() }, NullLogger<DefaultHubProtocolResolver>.Instance));

        using var client = new TestClient();
        var connection = HubConnectionContextUtils.Create(client.Connection);
        await manager.OnConnectedAsync(connection).DefaultTimeout();

        lock (connections)
        {
            Assert.Equal(2, connections.Count);
            Assert.True(connections[0].IsDisposed);
            Assert.False(connections[1].IsDisposed);
        }

        await manager.OnDisconnectedAsync(connection).DefaultTimeout();
    }

    private sealed class ThrowOnceLogger : ILogger<RedisHubLifetimeManager<Hub>>
    {
        private int _thrown;

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
        {
            if ((eventId.Name == "Connected" || eventId.Name == "NotConnected") && Interlocked.Exchange(ref _thrown, 1) == 0)
            {
                throw new InvalidOperationException("Logging failed.");
            }
        }
    }

    [Fact]
    public async Task OnConnectedAsyncRetriesWithNewConnectionWhenStartupSubscriptionFails()
    {
        var server = new TestRedisServer();
        var connections = new List<TestConnectionMultiplexer>();
        var failedSubscription = 0;

        // Fail the first subscription the manager makes, which is part of its startup.
        server.SubscribeExceptionFactory = _ =>
            Interlocked.Exchange(ref failedSubscription, 1) == 0 ? new InvalidOperationException("Subscribe failed.") : null;

        var options = new RedisOptions()
        {
            ConnectionFactory = _ =>
            {
                var connection = new TestConnectionMultiplexer(server);
                lock (connections)
                {
                    connections.Add(connection);
                }
                return Task.FromResult<StackExchange.Redis.IConnectionMultiplexer>(connection);
            }
        };

        var manager = new RedisHubLifetimeManager<Hub>(
            NullLogger<RedisHubLifetimeManager<Hub>>.Instance,
            Options.Create(options),
            new DefaultHubProtocolResolver(new IHubProtocol[] { new NewtonsoftJsonHubProtocol() }, NullLogger<DefaultHubProtocolResolver>.Instance));

        using var client = new TestClient();
        var connection = HubConnectionContextUtils.Create(client.Connection);

        // The constructor's startup failed, so connecting must start again on a new Redis connection.
        await manager.OnConnectedAsync(connection).DefaultTimeout();

        lock (connections)
        {
            Assert.Equal(2, connections.Count);
            Assert.True(connections[0].IsDisposed);
            Assert.False(connections[1].IsDisposed);
        }

        await manager.SendAllAsync("Hello", new object[] { "World" }).DefaultTimeout();
        var message = Assert.IsType<InvocationMessage>(await client.ReadAsync().DefaultTimeout());
        Assert.Equal("Hello", message.Target);

        await manager.OnDisconnectedAsync(connection).DefaultTimeout();
    }

    [Fact]
    public async Task OnDisconnectedAsyncIgnoresConnectionThatFailedToConnectWhileAnotherConnectIsInProgress()
    {
        var server = new TestRedisServer();
        var connectAttempts = 0;
        var subscribeRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseSubscriptions = new ManualResetEventSlim();

        // Hold the retry's first subscription, so the retry has set the subscriber but its subscriptions are not ready.
        server.SubscribeExceptionFactory = _ =>
        {
            if (subscribeRequested.TrySetResult())
            {
                releaseSubscriptions.Wait(TimeSpan.FromSeconds(30));
            }
            return null;
        };

        var options = new RedisOptions()
        {
            ConnectionFactory = async _ =>
            {
                await Task.Yield();
                var attempt = Interlocked.Increment(ref connectAttempts);
                if (attempt == 1)
                {
                    throw new InvalidOperationException("Connect failed.");
                }

                return new TestConnectionMultiplexer(server);
            }
        };

        var manager = await Task.Run(() => new RedisHubLifetimeManager<Hub>(
            NullLogger<RedisHubLifetimeManager<Hub>>.Instance,
            Options.Create(options),
            new DefaultHubProtocolResolver(new IHubProtocol[] { new NewtonsoftJsonHubProtocol() }, NullLogger<DefaultHubProtocolResolver>.Instance)));

        using var failedClient = new TestClient();
        var failedConnection = HubConnectionContextUtils.Create(failedClient.Connection);
        using var client = new TestClient();
        var connection = HubConnectionContextUtils.Create(client.Connection);

        // The constructor made the first, failing, attempt. Wait for it so the next attempt is the retry below.
        await WaitForConnectAttempts(1);

        var retryTask = Task.Run(() => manager.OnConnectedAsync(connection));
        await subscribeRequested.Task.DefaultTimeout();

        // The hub calls OnDisconnectedAsync even when OnConnectedAsync failed. It must not try to clean up Redis state
        // for a connection that never got any, even though the retry above has started.
        await manager.OnDisconnectedAsync(failedConnection).DefaultTimeout();

        releaseSubscriptions.Set();
        await retryTask.DefaultTimeout();
        await manager.OnDisconnectedAsync(connection).DefaultTimeout();

        async Task WaitForConnectAttempts(int count)
        {
            while (Volatile.Read(ref connectAttempts) < count)
            {
                await Task.Delay(10);
            }
        }
    }

    public override TestRedisServer CreateBackplane()
    {
        return new TestRedisServer();
    }

    public override HubLifetimeManager<Hub> CreateNewHubLifetimeManager()
    {
        _server = new TestRedisServer();
        return CreateLifetimeManager(_server);
    }

    public override HubLifetimeManager<Hub> CreateNewHubLifetimeManager(TestRedisServer backplane)
    {
        return CreateLifetimeManager(backplane);
    }
}
