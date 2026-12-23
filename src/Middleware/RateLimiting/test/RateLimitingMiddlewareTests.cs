// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.Metrics;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.InternalTesting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;

namespace Microsoft.AspNetCore.RateLimiting;

public class RateLimitingMiddlewareTests
{
    [Fact]
    public void Ctor_ThrowsExceptionsWhenNullArgs()
    {
        var options = CreateOptionsAccessor();
        options.Value.GlobalLimiter = new TestPartitionedRateLimiter<HttpContext>();

        Assert.Throws<ArgumentNullException>(() => new RateLimitingMiddleware(
            null,
            new NullLoggerFactory().CreateLogger<RateLimitingMiddleware>(),
            options,
            Mock.Of<IServiceProvider>(),
            new RateLimitingMetrics(new TestMeterFactory())));

        Assert.Throws<ArgumentNullException>(() => new RateLimitingMiddleware(c =>
            {
                return Task.CompletedTask;
            },
            null,
            options,
            Mock.Of<IServiceProvider>(),
            new RateLimitingMetrics(new TestMeterFactory())));

        Assert.Throws<ArgumentNullException>(() => new RateLimitingMiddleware(c =>
            {
                return Task.CompletedTask;
            },
            new NullLoggerFactory().CreateLogger<RateLimitingMiddleware>(),
            options,
            null,
            new RateLimitingMetrics(new TestMeterFactory())));

        Assert.Throws<ArgumentNullException>(() => new RateLimitingMiddleware(c =>
            {
                return Task.CompletedTask;
            },
            new NullLoggerFactory().CreateLogger<RateLimitingMiddleware>(),
            options,
            Mock.Of<IServiceProvider>(),
            null));
    }

    [Fact]
    public async Task RequestsCallNextIfAccepted()
    {
        // Arrange
        var flag = false;
        var options = CreateOptionsAccessor();
        options.Value.GlobalLimiter = new TestPartitionedRateLimiter<HttpContext>(new TestRateLimiter(true));

        var middleware = new RateLimitingMiddleware(c =>
            {
                flag = true;
                return Task.CompletedTask;
            },
            new NullLoggerFactory().CreateLogger<RateLimitingMiddleware>(),
            options,
            Mock.Of<IServiceProvider>(),
            new RateLimitingMetrics(new TestMeterFactory()));

        // Act
        await middleware.Invoke(new DefaultHttpContext());

        // Assert
        Assert.True(flag);
    }

    [Fact]
    public async Task RequestRejected_CallsOnRejectedAndGives503()
    {
        // Arrange
        var onRejectedInvoked = false;
        var options = CreateOptionsAccessor();
        options.Value.GlobalLimiter = new TestPartitionedRateLimiter<HttpContext>(new TestRateLimiter(false));
        options.Value.OnRejected = (context, token) =>
        {
            onRejectedInvoked = true;
            return ValueTask.CompletedTask;
        };

        var middleware = CreateTestRateLimitingMiddleware(options);

        var context = new DefaultHttpContext();

        // Act
        await middleware.Invoke(context).DefaultTimeout();

        // Assert
        Assert.True(onRejectedInvoked);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
    }

    [Fact]
    public async Task RequestRejected_WinsOverDefaultStatusCode()
    {
        // Arrange
        var onRejectedInvoked = false;
        var options = CreateOptionsAccessor();
        options.Value.GlobalLimiter = new TestPartitionedRateLimiter<HttpContext>(new TestRateLimiter(false));
        options.Value.OnRejected = (context, token) =>
        {
            onRejectedInvoked = true;
            context.HttpContext.Response.StatusCode = 429;
            return ValueTask.CompletedTask;
        };

        var middleware = CreateTestRateLimitingMiddleware(options);
        var context = new DefaultHttpContext();

        // Act
        await middleware.Invoke(context).DefaultTimeout();

        // Assert
        Assert.True(onRejectedInvoked);
        Assert.Equal(StatusCodes.Status429TooManyRequests, context.Response.StatusCode);
    }

    [Fact]
    public async Task RequestAborted_DoesNotThrowTaskCanceledException()
    {
        // Arrange
        var sink = new TestSink(
            TestSink.EnableWithTypeName<RateLimitingMiddleware>,
            TestSink.EnableWithTypeName<RateLimitingMiddleware>);
        var loggerFactory = new TestLoggerFactory(sink, enabled: true);

        var options = CreateOptionsAccessor();
        options.Value.GlobalLimiter = new TestPartitionedRateLimiter<HttpContext>(new TestRateLimiter(false));

        var middleware = CreateTestRateLimitingMiddleware(options, logger: loggerFactory.CreateLogger<RateLimitingMiddleware>());

        var context = new DefaultHttpContext();
        context.RequestAborted = new CancellationToken(true); 

        // Act
        await middleware.Invoke(context);

        // Assert
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);

        var logMessages = sink.Writes.ToList();

        Assert.Single(logMessages);
        var message = logMessages.First();
        Assert.Equal(LogLevel.Debug, message.LogLevel);
        Assert.Equal("The request was canceled.", message.State.ToString());
    }

    [Fact]
    public async Task EndpointLimiterRequested_NoPolicy_Throws()
    {
        // Arrange
        var options = CreateOptionsAccessor();
        var name = "myEndpoint";

        var middleware = CreateTestRateLimitingMiddleware(options);
        var context = new DefaultHttpContext();
        var endpoint = CreateEndpointWithRateLimitPolicy(name);
        context.SetEndpoint(endpoint);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => middleware.Invoke(context)).DefaultTimeout();
    }

    [Fact]
    public async Task EndpointLimiter_Rejects()
    {
        // Arrange
        var onRejectedInvoked = false;
        var options = CreateOptionsAccessor();
        var name = "myEndpoint";
        options.Value.AddPolicy<string>(name, (context =>
        {
            return RateLimitPartition.Get<string>("myLimiter", (key =>
            {
                return new TestRateLimiter(false);
            }));
        }));
        options.Value.OnRejected = (context, token) =>
        {
            onRejectedInvoked = true;
            context.HttpContext.Response.StatusCode = 429;
            return ValueTask.CompletedTask;
        };

        var middleware = CreateTestRateLimitingMiddleware(options);

        var context = new DefaultHttpContext();
        var endpoint = CreateEndpointWithRateLimitPolicy(name);
        context.SetEndpoint(endpoint);

        // Act
        await middleware.Invoke(context).DefaultTimeout();

        // Assert
        Assert.True(onRejectedInvoked);
        Assert.Equal(StatusCodes.Status429TooManyRequests, context.Response.StatusCode);
    }

    [Fact]
    public async Task EndpointLimiterConvenienceMethod_Rejects()
    {
        // Arrange
        var onRejectedInvoked = false;
        var options = CreateOptionsAccessor();
        var name = "myEndpoint";
        options.Value.AddFixedWindowLimiter(name, options =>
        {
            options.PermitLimit = 1;
            options.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
            options.QueueLimit = 0;
            options.Window = TimeSpan.FromSeconds(10);
            options.AutoReplenishment = false;
        });
        options.Value.OnRejected = (context, token) =>
        {
            onRejectedInvoked = true;
            context.HttpContext.Response.StatusCode = 429;
            return ValueTask.CompletedTask;
        };

        var middleware = CreateTestRateLimitingMiddleware(options);

        var context = new DefaultHttpContext();
        var endpoint = CreateEndpointWithRateLimitPolicy(name);
        context.SetEndpoint(endpoint);

        // Act & Assert
        await middleware.Invoke(context).DefaultTimeout();
        Assert.False(onRejectedInvoked);
        await middleware.Invoke(context).DefaultTimeout();
        Assert.True(onRejectedInvoked);
        Assert.Equal(StatusCodes.Status429TooManyRequests, context.Response.StatusCode);
    }

    [Fact]
    public async Task EndpointLimiterRejects_EndpointOnRejectedFires()
    {
        // Arrange
        var globalOnRejectedInvoked = false;
        var options = CreateOptionsAccessor();
        var name = "myEndpoint";
        // This is the policy that should get used
        options.Value.AddPolicy<string>(name, new TestRateLimiterPolicy("myKey", 404, false));
        // This OnRejected should be ignored in favor of the one on the policy
        options.Value.OnRejected = (context, token) =>
        {
            globalOnRejectedInvoked = true;
            context.HttpContext.Response.StatusCode = 429;
            return ValueTask.CompletedTask;
        };

        var middleware = CreateTestRateLimitingMiddleware(options);

        var context = new DefaultHttpContext();
        var endpoint = CreateEndpointWithRateLimitPolicy(name);
        context.SetEndpoint(endpoint);

        // Act
        await middleware.Invoke(context).DefaultTimeout();

        // Assert
        Assert.False(globalOnRejectedInvoked);
        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
    }

    [Fact]
    public async Task GlobalAndEndpoint_GlobalRejects_GlobalWins()
    {
        // Arrange
        var globalOnRejectedInvoked = false;
        var options = CreateOptionsAccessor();
        var name = "myEndpoint";
        // Endpoint always allows - it should not fire
        options.Value.AddPolicy<string>(name, new TestRateLimiterPolicy("myKey", 404, true));
        // Global never allows - it should fire
        options.Value.GlobalLimiter = new TestPartitionedRateLimiter<HttpContext>(new TestRateLimiter(false));
        options.Value.OnRejected = (context, token) =>
        {
            globalOnRejectedInvoked = true;
            context.HttpContext.Response.StatusCode = 429;
            return ValueTask.CompletedTask;
        };

        var middleware = CreateTestRateLimitingMiddleware(options);

        var context = new DefaultHttpContext();
        var endpoint = CreateEndpointWithRateLimitPolicy(name);
        context.SetEndpoint(endpoint);

        // Act
        await middleware.Invoke(context).DefaultTimeout();

        // Assert
        Assert.True(globalOnRejectedInvoked);
        Assert.Equal(StatusCodes.Status429TooManyRequests, context.Response.StatusCode);
    }

    [Fact]
    public async Task GlobalAndEndpoint_EndpointRejects_EndpointWins()
    {
        // Arrange
        var globalOnRejectedInvoked = false;
        var options = CreateOptionsAccessor();
        var name = "myEndpoint";
        // Endpoint never allows - it should fire
        options.Value.AddPolicy<string>(name, new TestRateLimiterPolicy("myKey", 404, false));
        // Global always allows - it should not fire
        options.Value.GlobalLimiter = new TestPartitionedRateLimiter<HttpContext>(new TestRateLimiter(true));
        options.Value.OnRejected = (context, token) =>
        {
            globalOnRejectedInvoked = true;
            context.HttpContext.Response.StatusCode = 429;
            return ValueTask.CompletedTask;
        };

        var middleware = CreateTestRateLimitingMiddleware(options);

        var context = new DefaultHttpContext();
        var endpoint = CreateEndpointWithRateLimitPolicy(name);
        context.SetEndpoint(endpoint);

        // Act
        await middleware.Invoke(context).DefaultTimeout();

        // Assert
        Assert.False(globalOnRejectedInvoked);
        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
    }

    [Fact]
    public async Task GlobalAndEndpoint_BothReject_GlobalWins()
    {
        // Arrange
        var globalOnRejectedInvoked = false;
        var options = CreateOptionsAccessor();
        var name = "myEndpoint";
        // Endpoint never allows - it should not fire
        options.Value.AddPolicy<string>(name, new TestRateLimiterPolicy("myKey", 404, false));
        // Global never allows - it should fire
        options.Value.GlobalLimiter = new TestPartitionedRateLimiter<HttpContext>(new TestRateLimiter(false));
        options.Value.OnRejected = (context, token) =>
        {
            globalOnRejectedInvoked = true;
            context.HttpContext.Response.StatusCode = 429;
            return ValueTask.CompletedTask;
        };

        var middleware = CreateTestRateLimitingMiddleware(options);

        var context = new DefaultHttpContext();
        var endpoint = CreateEndpointWithRateLimitPolicy(name);
        context.SetEndpoint(endpoint);

        // Act
        await middleware.Invoke(context).DefaultTimeout();

        // Assert
        Assert.True(globalOnRejectedInvoked);
        Assert.Equal(StatusCodes.Status429TooManyRequests, context.Response.StatusCode);
    }

    [Fact]
    public async Task EndpointLimiterRejects_EndpointOnRejectedFires_WithIRateLimiterPolicy()
    {
        // Arrange
        var globalOnRejectedInvoked = false;
        var options = CreateOptionsAccessor();
        var name = "myEndpoint";
        // This is the policy that should get used
        options.Value.AddPolicy<string, TestRateLimiterPolicy>(name);
        // This OnRejected should be ignored in favor of the one on the policy
        options.Value.OnRejected = (context, token) =>
        {
            globalOnRejectedInvoked = true;
            context.HttpContext.Response.StatusCode = 429;
            return ValueTask.CompletedTask;
        };

        // Configure the service provider with the args to the TestRateLimiterPolicy ctor
        var mockServiceProvider = new Mock<IServiceProvider>();
        mockServiceProvider
            .Setup(sp => sp.GetService(typeof(string)))
            .Returns("myKey");
        mockServiceProvider
            .Setup(sp => sp.GetService(typeof(int)))
            .Returns(404);
        mockServiceProvider
            .Setup(sp => sp.GetService(typeof(bool)))
            .Returns(false);

        var middleware = CreateTestRateLimitingMiddleware(options, serviceProvider: mockServiceProvider.Object);

        var context = new DefaultHttpContext();
        var endpoint = CreateEndpointWithRateLimitPolicy(name);
        context.SetEndpoint(endpoint);

        // Act
        await middleware.Invoke(context).DefaultTimeout();

        // Assert
        Assert.False(globalOnRejectedInvoked);
        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
    }

    [Fact]
    public async Task EndpointLimiter_DuplicatePartitionKey_NoCollision()
    {
        // Arrange
        var globalOnRejectedInvoked = false;
        var options = CreateOptionsAccessor();
        var endpointName1 = "myEndpoint1";
        var endpointName2 = "myEndpoint2";
        var duplicateKey = "myKey";
        // Two policies with the same partition key should not collide, because DefaultKeyType has reference equality
        options.Value.AddPolicy<string>(endpointName1, new TestRateLimiterPolicy(duplicateKey, 404, false));
        options.Value.AddPolicy<string>(endpointName2, new TestRateLimiterPolicy(duplicateKey, 400, false));
        // This OnRejected should be ignored in favor of the ones on the policy
        options.Value.OnRejected = (context, token) =>
        {
            globalOnRejectedInvoked = true;
            context.HttpContext.Response.StatusCode = 429;
            return ValueTask.CompletedTask;
        };

        var middleware = CreateTestRateLimitingMiddleware(options);

        var context = new DefaultHttpContext();
        var endpoint1 = CreateEndpointWithRateLimitPolicy(endpointName1);
        var endpoint2 = CreateEndpointWithRateLimitPolicy(endpointName2);

        context.SetEndpoint(endpoint1);

        // Act & Assert
        await middleware.Invoke(context).DefaultTimeout();
        Assert.False(globalOnRejectedInvoked);
        // This should hit endpointName1
        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);

        context.SetEndpoint(endpoint2);
        await middleware.Invoke(context).DefaultTimeout();
        Assert.False(globalOnRejectedInvoked);
        // This should hit endpointName2
        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
    }

    [Fact]
    public async Task EndpointLimiter_DuplicatePartitionKey_Lambda_NoCollision()
    {
        // Arrange
        var globalOnRejectedInvoked = false;
        var options = CreateOptionsAccessor();
        var endpointName1 = "myEndpoint1";
        var endpointName2 = "myEndpoint2";
        var duplicateKey = "myKey";
        // Two policies with the same partition key should not collide, because DefaultKeyType has reference equality
        options.Value.AddPolicy<string>(endpointName1, key =>
        {
            return new RateLimitPartition<string>(duplicateKey, partitionKey =>
            {
                return new TestRateLimiter(false);
            });
        });
        options.Value.AddPolicy<string>(endpointName2, key =>
        {
            return new RateLimitPartition<string>(duplicateKey, partitionKey =>
            {
                return new TestRateLimiter(true);
            });
        });
        options.Value.OnRejected = (context, token) =>
        {
            globalOnRejectedInvoked = true;
            context.HttpContext.Response.StatusCode = 429;
            return ValueTask.CompletedTask;
        };

        var middleware = CreateTestRateLimitingMiddleware(options);

        var context = new DefaultHttpContext();
        var endpoint1 = new Endpoint(c => Task.CompletedTask, new EndpointMetadataCollection(new EnableRateLimitingAttribute(endpointName1)), "Test endpoint 1");
        var endpoint2 = new Endpoint(c => Task.CompletedTask, new EndpointMetadataCollection(new EnableRateLimitingAttribute(endpointName2)), "Test endpoint 2");

        // Act & Assert
        context.SetEndpoint(endpoint1);
        await middleware.Invoke(context).DefaultTimeout();
        Assert.True(globalOnRejectedInvoked);
        // This should hit endpointName1
        Assert.Equal(StatusCodes.Status429TooManyRequests, context.Response.StatusCode);

        globalOnRejectedInvoked = false;

        context.SetEndpoint(endpoint2);
        await middleware.Invoke(context).DefaultTimeout();
        Assert.False(globalOnRejectedInvoked);
    }

    [Fact]
    public async Task DisableRateLimitingAttribute_SkipsGlobalAndEndpoint()
    {
        // Arrange
        var globalOnRejectedInvoked = false;
        var options = CreateOptionsAccessor();
        var name = "myEndpoint";
        // Endpoint never allows
        options.Value.AddPolicy<string>(name, new TestRateLimiterPolicy("myKey", 404, false));
        // Global never allows
        options.Value.GlobalLimiter = new TestPartitionedRateLimiter<HttpContext>(new TestRateLimiter(false));
        options.Value.OnRejected = (context, token) =>
        {
            globalOnRejectedInvoked = true;
            context.HttpContext.Response.StatusCode = 429;
            return ValueTask.CompletedTask;
        };

        var middleware = CreateTestRateLimitingMiddleware(options);

        // Act & Assert
        var context = new DefaultHttpContext();
        // DisableRateLimitingAttribute last
        context.SetEndpoint(new Endpoint(c => Task.CompletedTask, new EndpointMetadataCollection(new EnableRateLimitingAttribute(name), new DisableRateLimitingAttribute()), "Test endpoint"));
        await middleware.Invoke(context).DefaultTimeout();
        Assert.False(globalOnRejectedInvoked);

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);

        // DisableRateLimitingAttribute first
        context = new DefaultHttpContext();
        context.SetEndpoint(new Endpoint(c => Task.CompletedTask, new EndpointMetadataCollection(new DisableRateLimitingAttribute(), new EnableRateLimitingAttribute(name)), "Test endpoint"));

        await middleware.Invoke(context).DefaultTimeout();
        Assert.False(globalOnRejectedInvoked);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    [Fact]
    public async Task PolicyDirectlyOnEndpoint_GetsUsed()
    {
        // Arrange
        var globalOnRejectedInvoked = false;
        var options = CreateOptionsAccessor();
        // Policy will disallow
        var policy = new TestRateLimiterPolicy("myKey", 404, false);
        var defaultRateLimiterPolicy = new DefaultRateLimiterPolicy(RateLimiterOptions.ConvertPartitioner<string>(null, policy.GetPartition), policy.OnRejected);
        options.Value.OnRejected = (context, token) =>
        {
            globalOnRejectedInvoked = true;
            context.HttpContext.Response.StatusCode = 429;
            return ValueTask.CompletedTask;
        };

        var middleware = CreateTestRateLimitingMiddleware(options);

        var context = new DefaultHttpContext();
        var endpoint = CreateEndpointWithRateLimitPolicy(policy);
        context.SetEndpoint(endpoint);

        // Act
        await middleware.Invoke(context).DefaultTimeout();

        // Assert
        Assert.False(globalOnRejectedInvoked);
        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
    }

    [Fact]
    public async Task EndpointLimiter_InlinePolicy_DuplicatePartitionKey_NoCollision()
    {
        // Two distinct inline policy instances that return the same partition key must not share a
        // limiter. Before the fix both inline policies used a null partition-key namespace, so whichever
        // endpoint ran first created the shared limiter and the other silently reused it.
        var options = CreateOptionsAccessor();
        var duplicateKey = "myKey";
        var policy1 = new CountingRateLimiterPolicy(duplicateKey, permitLimit: 1);
        var policy2 = new CountingRateLimiterPolicy(duplicateKey, permitLimit: 1);

        var middleware = CreateTestRateLimitingMiddleware(options);

        var endpoint1 = CreateEndpointWithRateLimitPolicy(policy1);
        var endpoint2 = CreateEndpointWithRateLimitPolicy(policy2);

        // Exhaust policy1's single permit on endpoint1.
        var context = new DefaultHttpContext();
        context.SetEndpoint(endpoint1);
        await middleware.Invoke(context).DefaultTimeout();
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);

        // endpoint2 uses a different policy instance, so it has its own limiter and its own permit.
        context = new DefaultHttpContext();
        context.SetEndpoint(endpoint2);
        await middleware.Invoke(context).DefaultTimeout();
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    [Fact]
    public async Task EndpointLimiter_InlinePolicy_SameInstance_SharesLimiter()
    {
        // The same inline policy instance reused across endpoints should keep sharing a single limiter,
        // so per-instance identity (not per-registration) is used for the partition-key namespace.
        var options = CreateOptionsAccessor();
        var policy = new CountingRateLimiterPolicy("myKey", permitLimit: 1);

        var middleware = CreateTestRateLimitingMiddleware(options);

        var endpoint1 = CreateEndpointWithRateLimitPolicy(policy);
        var endpoint2 = CreateEndpointWithRateLimitPolicy(policy);

        // First endpoint consumes the single shared permit.
        var context = new DefaultHttpContext();
        context.SetEndpoint(endpoint1);
        await middleware.Invoke(context).DefaultTimeout();
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);

        // Second endpoint shares the same limiter, so no permit remains and it is rejected.
        context = new DefaultHttpContext();
        context.SetEndpoint(endpoint2);
        await middleware.Invoke(context).DefaultTimeout();
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
    }

    [Fact]
    public async Task MultipleEndpointPolicies_LastOneWins()
    {
        // Arrange
        var globalOnRejectedInvoked = false;
        var options = CreateOptionsAccessor();
        // Policy will disallow
        var policy = new TestRateLimiterPolicy("myKey1", 404, false);
        var defaultRateLimiterPolicy = new DefaultRateLimiterPolicy(RateLimiterOptions.ConvertPartitioner<string>(null, policy.GetPartition), policy.OnRejected);

        var name = "myEndpoint";
        options.Value.AddPolicy<string>(name, new TestRateLimiterPolicy("myKey2", 403, false));

        options.Value.OnRejected = (context, token) =>
        {
            globalOnRejectedInvoked = true;
            context.HttpContext.Response.StatusCode = 429;
            return ValueTask.CompletedTask;
        };

        var endpoint = new TestEndpointBuilder();

        var testConventionBuilder = new TestEndpointConventionBuilder()
            .RequireRateLimiting(defaultRateLimiterPolicy)
            .RequireRateLimiting(name)
            .ApplyToEndpoint(endpoint);

        var middleware = CreateTestRateLimitingMiddleware(options);

        var context = new DefaultHttpContext();
        context.SetEndpoint(endpoint.Build());

        // Act
        await middleware.Invoke(context).DefaultTimeout();

        // Assert
        Assert.False(globalOnRejectedInvoked);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    private Endpoint CreateEndpointWithRateLimitPolicy<TPartitionKey>(IRateLimiterPolicy<TPartitionKey> policy)
    {
        var endpointBuilder = new TestEndpointBuilder();

        var testConventionBuilder = new TestEndpointConventionBuilder()
            .RequireRateLimiting(policy)
            .ApplyToEndpoint(endpointBuilder);

        return endpointBuilder.Build();
    }

    [Fact]
    public async Task GlobalOnly_NoEndpointPolicy_HoldsAndReleasesGlobalLease()
    {
        var options = CreateOptionsAccessor();
        var globalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(_ =>
            RateLimitPartition.GetConcurrencyLimiter("global", _ => new ConcurrencyLimiterOptions { PermitLimit = 1, QueueLimit = 0 }));
        options.Value.GlobalLimiter = globalLimiter;
        options.Value.AddPolicy<string>("unused", new TestRateLimiterPolicy("key", 404, false));

        var calls = 0;
        var middleware = new RateLimitingMiddleware(c =>
            {
                calls++;
                // The global permit is held while the request runs.
                using var lease = globalLimiter.AttemptAcquire(c);
                Assert.False(lease.IsAcquired);
                return Task.CompletedTask;
            },
            new NullLoggerFactory().CreateLogger<RateLimitingMiddleware>(),
            options,
            Mock.Of<IServiceProvider>(),
            new RateLimitingMetrics(new TestMeterFactory()));

        for (var i = 0; i < 3; i++)
        {
            var context = new DefaultHttpContext();
            context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(), "no policy"));
            await middleware.Invoke(context).DefaultTimeout();
            Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        }

        Assert.Equal(3, calls);
        using var finalLease = globalLimiter.AttemptAcquire(new DefaultHttpContext());
        Assert.True(finalLease.IsAcquired);
    }

    [Fact]
    public async Task GlobalOnly_NoEndpointPolicy_QueuedRequestRunsAfterRelease()
    {
        var options = CreateOptionsAccessor();
        var globalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(_ =>
            RateLimitPartition.GetConcurrencyLimiter("global", _ => new ConcurrencyLimiterOptions { PermitLimit = 1, QueueLimit = 1 }));
        options.Value.GlobalLimiter = globalLimiter;

        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var middleware = new RateLimitingMiddleware(async c =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    firstStarted.SetResult();
                    await releaseFirst.Task;
                }
            },
            new NullLoggerFactory().CreateLogger<RateLimitingMiddleware>(),
            options,
            Mock.Of<IServiceProvider>(),
            new RateLimitingMetrics(new TestMeterFactory()));

        var first = middleware.Invoke(new DefaultHttpContext());
        await firstStarted.Task.DefaultTimeout();

        var secondContext = new DefaultHttpContext();
        var second = middleware.Invoke(secondContext);
        Assert.False(second.IsCompleted);

        releaseFirst.SetResult();
        await first.DefaultTimeout();
        await second.DefaultTimeout();

        Assert.Equal(2, calls);
        Assert.Equal(StatusCodes.Status200OK, secondContext.Response.StatusCode);
        using var finalLease = globalLimiter.AttemptAcquire(new DefaultHttpContext());
        Assert.True(finalLease.IsAcquired);
    }

    [Fact]
    public async Task GlobalOnly_NoEndpointPolicy_RequestAbortedWhileQueued_ReleasesGlobalLeaseAndSkipsNext()
    {
        var sink = new TestSink(
            TestSink.EnableWithTypeName<RateLimitingMiddleware>,
            TestSink.EnableWithTypeName<RateLimitingMiddleware>);
        var loggerFactory = new TestLoggerFactory(sink, enabled: true);

        using var requestAborted = new CancellationTokenSource();
        var globalLimiter = new CancelOnAcquireLimiter(requestAborted);
        var options = CreateOptionsAccessor();
        options.Value.GlobalLimiter = globalLimiter;

        var nextInvoked = false;
        var middleware = new RateLimitingMiddleware(c =>
            {
                nextInvoked = true;
                return Task.CompletedTask;
            },
            loggerFactory.CreateLogger<RateLimitingMiddleware>(),
            options,
            Mock.Of<IServiceProvider>(),
            new RateLimitingMetrics(new TestMeterFactory()));

        var context = new DefaultHttpContext { RequestAborted = requestAborted.Token };
        await middleware.Invoke(context);

        Assert.False(nextInvoked);
        Assert.True(globalLimiter.LeaseDisposed);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        var message = Assert.Single(sink.Writes);
        Assert.Equal("The request was canceled.", message.State.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RequestTimeoutWhileQueued_ReturnsTimeoutResponse(bool useGlobalLimiter)
    {
        using var limiter = new ConcurrencyLimiter(new ConcurrencyLimiterOptions { PermitLimit = 1, QueueLimit = 1 });
        using var heldLease = limiter.AttemptAcquire();
        Assert.True(heldLease.IsAcquired);

        var onRejectedInvoked = false;
        var nextInvoked = false;
        var timeoutPolicy = new RequestTimeoutPolicy
        {
            Timeout = TimeSpan.FromMilliseconds(50),
            TimeoutStatusCode = StatusCodes.Status408RequestTimeout,
            WriteTimeoutResponse = context =>
            {
                context.Response.Headers["X-Timeout"] = "true";
                return Task.CompletedTask;
            }
        };
        using var serviceProvider = CreateServicesWithRequestTimeouts(limiter, useGlobalLimiter, timeoutPolicy, NullLoggerFactory.Instance, () => onRejectedInvoked = true);
        var pipeline = CreatePipelineWithRequestTimeouts(serviceProvider, () => nextInvoked = true);

        var context = new DefaultHttpContext { RequestServices = serviceProvider };
        context.SetEndpoint(useGlobalLimiter ? null : CreateEndpointWithRateLimitPolicy("policy"));
        await pipeline(context).DefaultTimeout();

        Assert.Equal(StatusCodes.Status408RequestTimeout, context.Response.StatusCode);
        Assert.Equal("true", context.Response.Headers["X-Timeout"]);
        Assert.False(onRejectedInvoked);
        Assert.False(nextInvoked);
        Assert.Equal(0, limiter.GetStatistics().CurrentQueuedCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RequestAbortedWhileQueued_WithUnexpiredRequestTimeout_DoesNotReturnTimeoutResponse(bool useGlobalLimiter)
    {
        var sink = new TestSink(
            TestSink.EnableWithTypeName<RateLimitingMiddleware>,
            TestSink.EnableWithTypeName<RateLimitingMiddleware>);
        var loggerFactory = new TestLoggerFactory(sink, enabled: true);

        using var limiter = new ConcurrencyLimiter(new ConcurrencyLimiterOptions { PermitLimit = 1, QueueLimit = 1 });
        using var heldLease = limiter.AttemptAcquire();
        Assert.True(heldLease.IsAcquired);

        var onRejectedInvoked = false;
        var nextInvoked = false;
        var timeoutPolicy = new RequestTimeoutPolicy { Timeout = TimeSpan.FromMinutes(10) };
        using var serviceProvider = CreateServicesWithRequestTimeouts(limiter, useGlobalLimiter, timeoutPolicy, loggerFactory, () => onRejectedInvoked = true);
        var pipeline = CreatePipelineWithRequestTimeouts(serviceProvider, () => nextInvoked = true);

        using var requestAborted = new CancellationTokenSource();
        var context = new DefaultHttpContext { RequestServices = serviceProvider, RequestAborted = requestAborted.Token };
        context.SetEndpoint(useGlobalLimiter ? null : CreateEndpointWithRateLimitPolicy("policy"));
        var requestTask = pipeline(context);
        Assert.False(requestTask.IsCompleted);

        requestAborted.Cancel();
        await requestTask.DefaultTimeout();

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.False(onRejectedInvoked);
        Assert.False(nextInvoked);
        var message = Assert.Single(sink.Writes);
        Assert.Equal(LogLevel.Debug, message.LogLevel);
        Assert.Equal("The request was canceled.", message.State.ToString());
    }

    private static ServiceProvider CreateServicesWithRequestTimeouts(RateLimiter limiter, bool useGlobalLimiter, RequestTimeoutPolicy timeoutPolicy, ILoggerFactory loggerFactory, Action onRejected)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(loggerFactory);
        services.AddSingleton<IMeterFactory>(new TestMeterFactory());
        services.AddRequestTimeouts(options => options.DefaultPolicy = timeoutPolicy);
        services.AddRateLimiter(options =>
        {
            options.OnRejected = (_, _) =>
            {
                onRejected();
                return ValueTask.CompletedTask;
            };
            if (useGlobalLimiter)
            {
                options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(_ => RateLimitPartition.Get("key", _ => limiter));
            }
            else
            {
                options.AddPolicy("policy", _ => RateLimitPartition.Get("key", _ => limiter));
            }
        });
        return services.BuildServiceProvider();
    }

    private static RequestDelegate CreatePipelineWithRequestTimeouts(IServiceProvider serviceProvider, Action next)
    {
        var app = new ApplicationBuilder(serviceProvider);
        app.UseRequestTimeouts();
        app.UseRateLimiter();
        app.Run(_ =>
        {
            next();
            return Task.CompletedTask;
        });
        return app.Build();
    }

    // Fails the synchronous attempt, then grants the queued request while the request is being aborted.
    private sealed class CancelOnAcquireLimiter(CancellationTokenSource requestAborted) : PartitionedRateLimiter<HttpContext>
    {
        public bool LeaseDisposed { get; private set; }

        public override RateLimiterStatistics GetStatistics(HttpContext resource) => null;

        protected override RateLimitLease AttemptAcquireCore(HttpContext resource, int permitCount) => new TestRateLimitLease(false, null);

        protected override ValueTask<RateLimitLease> AcquireAsyncCore(HttpContext resource, int permitCount, CancellationToken cancellationToken)
        {
            requestAborted.Cancel();
            return new ValueTask<RateLimitLease>(new CallbackLease(() => LeaseDisposed = true));
        }
    }

    private sealed class CallbackLease(Action onDispose) : RateLimitLease
    {
        public override bool IsAcquired => true;
        public override IEnumerable<string> MetadataNames => [];
        public override bool TryGetMetadata(string metadataName, out object metadata)
        {
            metadata = null;
            return false;
        }
        protected override void Dispose(bool disposing) => onDispose();
    }

    private Endpoint CreateEndpointWithRateLimitPolicy(string policy)
    {
        var testConventionBuilder = new TestEndpointConventionBuilder();
        testConventionBuilder.RequireRateLimiting(policy);

        var addEnableRateLimitingAttribute = Assert.Single(testConventionBuilder.Conventions);

        var endpointModel = new TestEndpointBuilder();
        addEnableRateLimitingAttribute(endpointModel);

        return endpointModel.Build();
    }

    private RateLimitingMiddleware CreateTestRateLimitingMiddleware(IOptions<RateLimiterOptions> options, ILogger<RateLimitingMiddleware> logger = null, IServiceProvider serviceProvider = null) =>
        new RateLimitingMiddleware(c =>
        {
            return Task.CompletedTask;
        },
            logger ?? new NullLoggerFactory().CreateLogger<RateLimitingMiddleware>(),
            options,
            serviceProvider ?? Mock.Of<IServiceProvider>(),
            new RateLimitingMetrics(new TestMeterFactory()));

    private IOptions<RateLimiterOptions> CreateOptionsAccessor() => Options.Create(new RateLimiterOptions());

    // An inline policy backed by a stateful limiter that permits a fixed number of acquisitions and then
    // rejects. Used to observe whether two endpoints share or isolate their limiter buckets.
    private sealed class CountingRateLimiterPolicy : IRateLimiterPolicy<string>
    {
        private readonly string _key;
        private readonly int _permitLimit;

        public CountingRateLimiterPolicy(string key, int permitLimit)
        {
            _key = key;
            _permitLimit = permitLimit;
        }

        public Func<OnRejectedContext, CancellationToken, ValueTask> OnRejected => null;

        public RateLimitPartition<string> GetPartition(HttpContext httpContext)
            => RateLimitPartition.Get(_key, _ => new CountingRateLimiter(_permitLimit));
    }

    private sealed class CountingRateLimiter : RateLimiter
    {
        private int _remaining;

        public CountingRateLimiter(int permitLimit) => _remaining = permitLimit;

        public override TimeSpan? IdleDuration => null;

        public override RateLimiterStatistics GetStatistics() => null;

        protected override RateLimitLease AttemptAcquireCore(int permitCount)
        {
            if (_remaining >= permitCount)
            {
                _remaining -= permitCount;
                return new TestRateLimitLease(isAcquired: true, null);
            }

            return new TestRateLimitLease(isAcquired: false, null);
        }

        protected override ValueTask<RateLimitLease> AcquireAsyncCore(int permitCount, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new ValueTask<RateLimitLease>(AttemptAcquireCore(permitCount));
        }
    }
}
