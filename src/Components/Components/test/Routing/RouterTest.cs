// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable CS0618 // Type or member is obsolete

using System.Reflection;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Test.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Microsoft.AspNetCore.Components.Routing;

public class RouterTest
{
    private readonly Router _router;
    private readonly TestNavigationManager _navigationManager;
    private readonly TestRenderer _renderer;

    public RouterTest()
    {
        var services = new ServiceCollection();
        _navigationManager = new TestNavigationManager();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton<NavigationManager>(_navigationManager);
        services.AddSingleton<INavigationInterception, TestNavigationInterception>();
        services.AddSingleton<IScrollToLocationHash, TestScrollToLocationHash>();
        var serviceProvider = services.BuildServiceProvider();

        _renderer = new TestRenderer(serviceProvider);
        _renderer.ShouldHandleExceptions = true;
        _router = (Router)_renderer.InstantiateComponent<Router>();
        _router.AppAssembly = Assembly.GetExecutingAssembly();
        _router.Found = routeData => (builder) => builder.AddContent(0, $"Rendering route matching {routeData.PageType}");
        _renderer.AssignRootComponentId(_router);
    }

    [Fact]
    public async Task CanRunOnNavigateAsync()
    {
        // Arrange
        var called = false;
        Action<NavigationContext> OnNavigateAsync = async (NavigationContext args) =>
        {
            await Task.CompletedTask;
            called = true;
        };
        _router.OnNavigateAsync = new EventCallback<NavigationContext>(null, OnNavigateAsync);

        // Act
        await _renderer.Dispatcher.InvokeAsync(() => _router.RunOnNavigateAsync("http://example.com/jan", false));

        // Assert
        Assert.True(called);
    }

    [Fact]
    public async Task CanceledFailedOnNavigateAsyncDoesNothing()
    {
        // Arrange
        var onNavigateInvoked = 0;
        Action<NavigationContext> OnNavigateAsync = async (NavigationContext args) =>
        {
            onNavigateInvoked += 1;
            if (args.Path.EndsWith("jan", StringComparison.Ordinal))
            {
                await Task.Delay(Timeout.Infinite, args.CancellationToken);
                throw new Exception("This is an uncaught exception.");
            }
        };
        var refreshCalled = 0;
        _renderer.OnUpdateDisplay = (renderBatch) =>
        {
            refreshCalled += 1;
            return;
        };
        _router.OnNavigateAsync = new EventCallback<NavigationContext>(null, OnNavigateAsync);

        // Act
        var janTask = _renderer.Dispatcher.InvokeAsync(() => _router.RunOnNavigateAsync("http://example.com/jan", false));
        var febTask = _renderer.Dispatcher.InvokeAsync(() => _router.RunOnNavigateAsync("http://example.com/feb", false));

        await janTask;
        await febTask;

        // Assert that we render the second route component and don't throw an exception
        Assert.Empty(_renderer.HandledExceptions);
        Assert.Equal(2, onNavigateInvoked);
        Assert.Equal(2, refreshCalled);
    }

    [Fact]
    public async Task AlreadyCanceledOnNavigateAsyncDoesNothing()
    {
        // Arrange
        var triggerCancel = new TaskCompletionSource();
        Action<NavigationContext> OnNavigateAsync = async (NavigationContext args) =>
        {
            if (args.Path.EndsWith("jan", StringComparison.Ordinal))
            {
                var tcs = new TaskCompletionSource();
                await triggerCancel.Task;
                tcs.TrySetCanceled();
                await tcs.Task;
            }
        };
        var refreshCalled = false;
        _renderer.OnUpdateDisplay = (renderBatch) =>
        {
            if (!refreshCalled)
            {
                Assert.True(true);
                return;
            }
            Assert.Fail("OnUpdateDisplay called more than once.");
        };
        _router.OnNavigateAsync = new EventCallback<NavigationContext>(null, OnNavigateAsync);

        // Act (start the operations then await them)
        var jan = _renderer.Dispatcher.InvokeAsync(() => _router.RunOnNavigateAsync("http://example.com/jan", false));
        var feb = _renderer.Dispatcher.InvokeAsync(() => _router.RunOnNavigateAsync("http://example.com/feb", false));
        triggerCancel.TrySetResult();

        await jan;
        await feb;
    }

    [Fact]
    public void CanCancelPreviousOnNavigateAsync()
    {
        // Arrange
        var cancelled = "";
        Action<NavigationContext> OnNavigateAsync = async (NavigationContext args) =>
        {
            await Task.CompletedTask;
            args.CancellationToken.Register(() => cancelled = args.Path);
        };
        _router.OnNavigateAsync = new EventCallback<NavigationContext>(null, OnNavigateAsync);

        // Act
        _ = _router.RunOnNavigateAsync("jan", false);
        _ = _router.RunOnNavigateAsync("feb", false);

        // Assert
        var expected = "jan";
        Assert.Equal(expected, cancelled);
    }

    [Fact]
    public async Task RefreshesOnceOnCancelledOnNavigateAsync()
    {
        // Arrange
        Action<NavigationContext> OnNavigateAsync = async (NavigationContext args) =>
        {
            if (args.Path.EndsWith("jan", StringComparison.Ordinal))
            {
                await Task.Delay(Timeout.Infinite, args.CancellationToken);
            }
        };
        var refreshCalled = false;
        _renderer.OnUpdateDisplay = (renderBatch) =>
        {
            if (!refreshCalled)
            {
                Assert.True(true);
                return;
            }
            Assert.Fail("OnUpdateDisplay called more than once.");
        };
        _router.OnNavigateAsync = new EventCallback<NavigationContext>(null, OnNavigateAsync);

        // Act
        var jan = _renderer.Dispatcher.InvokeAsync(() => _router.RunOnNavigateAsync("http://example.com/jan", false));
        var feb = _renderer.Dispatcher.InvokeAsync(() => _router.RunOnNavigateAsync("http://example.com/feb", false));

        await jan;
        await feb;
    }

    [Fact]
    public async Task UsesCurrentRouteMatchingIfSpecified()
    {
        // Arrange
        // Current routing prefers exactly-matched patterns over {*someWildcard}, no matter
        // how many segments are in the exact match
        _navigationManager.NotifyLocationChanged("https://www.example.com/subdir/a/b/c", false);
        var parameters = new Dictionary<string, object>
            {
                { nameof(Router.AppAssembly), typeof(RouterTest).Assembly },
                { nameof(Router.NotFound), (RenderFragment)(builder => { }) },
            };

        // Act
        await _renderer.Dispatcher.InvokeAsync(() =>
            _router.SetParametersAsync(ParameterView.FromDictionary(parameters)));

        // Assert
        var renderedFrame = _renderer.Batches.First().ReferenceFrames.First();
        Assert.Equal(RenderTreeFrameType.Text, renderedFrame.FrameType);
        Assert.Equal($"Rendering route matching {typeof(MultiSegmentRouteComponent)}", renderedFrame.TextContent);
    }

    [Fact]
    public async Task SetParametersAsyncRefreshesOnce()
    {
        //Arrange
        var parameters = new Dictionary<string, object>
            {
                { nameof(Router.AppAssembly), typeof(RouterTest).Assembly },
                { nameof(Router.NotFound), (RenderFragment)(builder => { }) },
            };

        var refreshCalled = 0;
        _renderer.OnUpdateDisplay = (renderBatch) =>
        {
            refreshCalled += 1;
            return;
        };

        // Act
        await _renderer.Dispatcher.InvokeAsync(() =>
            _router.SetParametersAsync(ParameterView.FromDictionary(parameters)));

        //Assert
        Assert.Equal(1, refreshCalled);
    }

    [Fact]
    public async Task DoesNotRenderNavigatingContentWithoutOnNavigateAsync()
    {
        // Arrange
        var navigatingRenderCount = 0;
        RenderFragment navigating = builder =>
        {
            navigatingRenderCount++;
            builder.AddContent(0, "Navigating...");
        };
        var parameters = new Dictionary<string, object>
        {
            { nameof(Router.AppAssembly), typeof(RouterTest).Assembly },
            { nameof(Router.Navigating), navigating },
        };

        // Act
        await _renderer.Dispatcher.InvokeAsync(() =>
            _router.SetParametersAsync(ParameterView.FromDictionary(parameters)));
        await _renderer.Dispatcher.InvokeAsync(() =>
            _navigationManager.NotifyLocationChanged("https://www.example.com/subdir/feb", false));

        // Assert
        Assert.Equal(0, navigatingRenderCount);
        var renderedFrame = _renderer.Batches.Last().ReferenceFrames.First();
        Assert.Equal($"Rendering route matching {typeof(FebComponent)}", renderedFrame.TextContent);
    }

    [Fact]
    public async Task KeepsRoutedComponentWhenNavigatingToSameRouteWithoutOnNavigateAsync()
    {
        // Arrange
        _router.Found = routeData => builder =>
        {
            builder.OpenComponent(0, routeData.PageType);
            builder.CloseComponent();
        };
        var parameters = new Dictionary<string, object>
        {
            { nameof(Router.AppAssembly), typeof(RouterTest).Assembly },
            { nameof(Router.Navigating), (RenderFragment)(builder => builder.AddContent(0, "Navigating...")) },
        };
        await _renderer.Dispatcher.InvokeAsync(() =>
            _router.SetParametersAsync(ParameterView.FromDictionary(parameters)));
        Assert.Single(_renderer.Batches.Last().GetComponentFrames<JanComponent>());
        _renderer.Batches.Clear();

        // Act
        await _renderer.Dispatcher.InvokeAsync(() =>
            _navigationManager.NotifyLocationChanged("https://www.example.com/subdir/jan", false));
        await _renderer.Dispatcher.InvokeAsync(() =>
            _navigationManager.NotifyLocationChanged("https://www.example.com/subdir/jan", false));

        // Assert
        Assert.All(_renderer.Batches, batch => Assert.Empty(batch.DisposedComponentIDs));
        Assert.All(_renderer.Batches, batch => Assert.Empty(batch.GetComponentFrames<JanComponent>()));
        Assert.Equal(2, _renderer.Batches.Count);
    }

    [Fact]
    public async Task RendersRoutingExceptionWithoutOnNavigateAsync()
    {
        // Arrange
        var parameters = new Dictionary<string, object>
        {
            { nameof(Router.AppAssembly), typeof(RouterTest).Assembly },
        };
        await _renderer.Dispatcher.InvokeAsync(() =>
            _router.SetParametersAsync(ParameterView.FromDictionary(parameters)));
        var exception = new InvalidOperationException("Routing failed.");
        _router.Found = routeData => throw exception;

        // Act
        await _renderer.Dispatcher.InvokeAsync(() =>
            _navigationManager.NotifyLocationChanged("https://www.example.com/subdir/feb", false));

        // Assert
        Assert.Same(exception, Assert.Single(_renderer.HandledExceptions));
    }

    [Fact]
    public async Task DoesNotRenderNavigatingContentWhenOnNavigateAsyncCompletesSynchronously()
    {
        // Arrange
        var host = new RouterHostComponent { OnNavigate = _ => Task.CompletedTask };
        await RenderHostAsync(host);
        _renderer.Batches.Clear();

        // Act
        await _renderer.Dispatcher.InvokeAsync(() =>
            _navigationManager.NotifyLocationChanged("https://www.example.com/subdir/jan", false));

        // Assert
        Assert.Equal(0, host.NavigatingRenderCount);
        Assert.All(_renderer.Batches, batch => Assert.Empty(batch.DisposedComponentIDs));
    }

    [Fact]
    public async Task RendersNavigatingContentOnlyForNavigationsWithAsyncWork()
    {
        // Arrange
        var asyncWork = new TaskCompletionSource();
        var host = new RouterHostComponent
        {
            OnNavigate = context => context.Path.EndsWith("feb", StringComparison.Ordinal)
                ? asyncWork.Task
                : Task.CompletedTask,
        };
        await RenderHostAsync(host);

        // Act & Assert
        await _renderer.Dispatcher.InvokeAsync(() =>
            _navigationManager.NotifyLocationChanged("https://www.example.com/subdir/a/b/c", false));
        Assert.Equal(0, host.NavigatingRenderCount);
        Assert.Single(_renderer.Batches.Last().GetComponentFrames<MultiSegmentRouteComponent>());

        await _renderer.Dispatcher.InvokeAsync(() =>
            _navigationManager.NotifyLocationChanged("https://www.example.com/subdir/feb", false));
        Assert.Equal(1, host.NavigatingRenderCount);
        Assert.Empty(_renderer.Batches.Last().GetComponentFrames<FebComponent>());

        var febRendered = new TaskCompletionSource();
        _renderer.OnUpdateDisplayComplete = () =>
        {
            if (_renderer.Batches.Last().GetComponentFrames<FebComponent>().Any())
            {
                febRendered.TrySetResult();
            }
        };
        asyncWork.SetResult();
        await febRendered.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task RendersExceptionWithoutNavigatingContentWhenOnNavigateAsyncThrowsSynchronously()
    {
        // Arrange
        var exception = new InvalidOperationException("Handler failed.");
        var host = new RouterHostComponent { OnNavigate = _ => Task.CompletedTask };
        await RenderHostAsync(host);
        host.OnNavigate = _ => throw exception;

        // Act
        await _renderer.Dispatcher.InvokeAsync(() =>
            _navigationManager.NotifyLocationChanged("https://www.example.com/subdir/feb", false));

        // Assert
        Assert.Equal(0, host.NavigatingRenderCount);
        Assert.Same(exception, Assert.Single(_renderer.HandledExceptions));
    }

    [Fact]
    public async Task RendersRedirectTargetWhenOnNavigateAsyncNavigatesSynchronously()
    {
        // Arrange
        var host = new RouterHostComponent { OnNavigate = _ => Task.CompletedTask };
        await RenderHostAsync(host);
        var redirectHandled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.OnNavigate = context =>
        {
            if (context.Path.EndsWith("a/b/c", StringComparison.Ordinal))
            {
                _navigationManager.NotifyLocationChanged("https://www.example.com/subdir/feb", false);
            }
            else
            {
                redirectHandled.SetResult();
            }
            return Task.CompletedTask;
        };

        // Act
        await _renderer.Dispatcher.InvokeAsync(() =>
            _navigationManager.NotifyLocationChanged("https://www.example.com/subdir/a/b/c", false));
        await redirectHandled.Task.WaitAsync(TimeSpan.FromSeconds(10));
        // Runs after the dispatcher has finished the redirect's navigation.
        await _renderer.Dispatcher.InvokeAsync(() => { });

        // Assert
        Assert.Equal(0, host.NavigatingRenderCount);
        Assert.Contains(_renderer.Batches, batch => batch.GetComponentFrames<FebComponent>().Any());
        Assert.DoesNotContain(_renderer.Batches, batch => batch.GetComponentFrames<MultiSegmentRouteComponent>().Any());
    }

    [Fact]
    public async Task UsesNotFoundContentIfSpecified()
    {
        // Arrange
        _navigationManager.NotifyLocationChanged("https://www.example.com/subdir/nonexistent", false);
        var parameters = new Dictionary<string, object>
        {
            { nameof(Router.AppAssembly), typeof(RouterTest).Assembly },
            { nameof(Router.NotFound), (RenderFragment)(builder => builder.AddContent(0, "Custom content")) },
        };

        // Act
        await _renderer.Dispatcher.InvokeAsync(() =>
            _router.SetParametersAsync(ParameterView.FromDictionary(parameters)));

        // Assert
        var renderedFrame = _renderer.Batches.First().ReferenceFrames.First();
        Assert.Equal(RenderTreeFrameType.Text, renderedFrame.FrameType);
        Assert.Equal("Custom content", renderedFrame.TextContent);
    }

    [Fact]
    public async Task UsesDefaultNotFoundContentIfNotSpecified()
    {
        // Arrange
        _navigationManager.NotifyLocationChanged("https://www.example.com/subdir/nonexistent", false);
        var parameters = new Dictionary<string, object>
        {
            { nameof(Router.AppAssembly), typeof(RouterTest).Assembly }
        };

        // Act
        await _renderer.Dispatcher.InvokeAsync(() =>
            _router.SetParametersAsync(ParameterView.FromDictionary(parameters)));

        // Assert
        var renderedFrame = _renderer.Batches.First().ReferenceFrames.First();
        Assert.Equal(RenderTreeFrameType.Text, renderedFrame.FrameType);
        Assert.Equal("Not found", renderedFrame.TextContent);
    }

    [Fact]
    public async Task ThrowsExceptionWhenBothNotFoundAndNotFoundPageAreSet()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton<NavigationManager>(_navigationManager);
        services.AddSingleton<INavigationInterception, TestNavigationInterception>();
        services.AddSingleton<IScrollToLocationHash, TestScrollToLocationHash>();
        var serviceProvider = services.BuildServiceProvider();

        var renderer = new TestRenderer(serviceProvider);
        renderer.ShouldHandleExceptions = true;
        var router = (Router)renderer.InstantiateComponent<Router>();
        router.AppAssembly = Assembly.GetExecutingAssembly();
        router.Found = routeData => (builder) => builder.AddContent(0, $"Rendering route matching {routeData.PageType}");
        renderer.AssignRootComponentId(router);

        var parameters = new Dictionary<string, object>
        {
            { nameof(Router.AppAssembly), typeof(RouterTest).Assembly },
            { nameof(Router.NotFound), (RenderFragment)(builder => builder.AddContent(0, "Custom not found")) },
            { nameof(Router.NotFoundPage), typeof(NotFoundTestComponent) }
        };

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await renderer.Dispatcher.InvokeAsync(() =>
                router.SetParametersAsync(ParameterView.FromDictionary(parameters))));

        Assert.Contains("Setting NotFound and NotFoundPage properties simultaneously is not supported", exception.Message);
        Assert.Contains("Use either NotFound or NotFoundPage", exception.Message);
    }

    [Fact]
    public async Task OnNotFound_WithNotFoundPageSet_UsesNotFoundPage()
    {
        // Create a new router instance for this test to control Attach() timing
        var services = new ServiceCollection();
        var testNavManager = new TestNavigationManager();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton<NavigationManager>(testNavManager);
        services.AddSingleton<INavigationInterception, TestNavigationInterception>();
        services.AddSingleton<IScrollToLocationHash, TestScrollToLocationHash>();
        var serviceProvider = services.BuildServiceProvider();

        var testRenderer = new TestRenderer(serviceProvider);
        testRenderer.ShouldHandleExceptions = true;
        var testRouter = (Router)testRenderer.InstantiateComponent<Router>();
        testRouter.AppAssembly = Assembly.GetExecutingAssembly();
        testRouter.Found = routeData => (builder) => builder.AddContent(0, $"Rendering route matching {routeData.PageType}");

        var parameters = new Dictionary<string, object>
        {
            { nameof(Router.AppAssembly), typeof(RouterTest).Assembly },
            { nameof(Router.NotFoundPage), typeof(NotFoundTestComponent) }
        };

        // Assign the root component ID which will call Attach()
        testRenderer.AssignRootComponentId(testRouter);

        // Act
        await testRenderer.Dispatcher.InvokeAsync(() =>
            testRouter.SetParametersAsync(ParameterView.FromDictionary(parameters)));

        // Trigger the NavigationManager's OnNotFound event
        await testRenderer.Dispatcher.InvokeAsync(() => testNavManager.TriggerNotFound());

        // Assert
        var lastBatch = testRenderer.Batches.Last();
        var renderedFrame = lastBatch.ReferenceFrames.First();
        Assert.Equal($"Rendering route matching {typeof(NotFoundTestComponent)}", renderedFrame.TextContent);
    }

    [Fact]
    public async Task OnNotFound_WithArgsPathSet_RendersComponentByRoute()
    {
        // Create a new router instance for this test to control Attach() timing
        var services = new ServiceCollection();
        var testNavManager = new TestNavigationManager();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton<NavigationManager>(testNavManager);
        services.AddSingleton<INavigationInterception, TestNavigationInterception>();
        services.AddSingleton<IScrollToLocationHash, TestScrollToLocationHash>();
        var serviceProvider = services.BuildServiceProvider();

        var testRenderer = new TestRenderer(serviceProvider);
        testRenderer.ShouldHandleExceptions = true;
        var testRouter = (Router)testRenderer.InstantiateComponent<Router>();
        testRouter.AppAssembly = Assembly.GetExecutingAssembly();
        testRouter.Found = routeData => (builder) => builder.AddContent(0, $"Rendering route matching {routeData.PageType}");

        var parameters = new Dictionary<string, object>
        {
            { nameof(Router.AppAssembly), typeof(RouterTest).Assembly }
        };

        // Subscribe to OnNotFound event BEFORE router attaches and set args.Path
        testNavManager.OnNotFound += (sender, args) =>
        {
            args.Path = "/jan"; // Point to an existing route
        };

        // Assign the root component ID which will call Attach()
        testRenderer.AssignRootComponentId(testRouter);

        // Act
        await testRenderer.Dispatcher.InvokeAsync(() =>
            testRouter.SetParametersAsync(ParameterView.FromDictionary(parameters)));

        // Trigger the NavigationManager's OnNotFound event
        await testRenderer.Dispatcher.InvokeAsync(() => testNavManager.TriggerNotFound());

        // Assert
        var textFrame = testRenderer.Batches
            .SelectMany(b => b.ReferenceFrames)
            .FirstOrDefault(f => f.FrameType == RenderTreeFrameType.Text
                && f.TextContent == $"Rendering route matching {typeof(JanComponent)}");
        Assert.True(textFrame.FrameType == RenderTreeFrameType.Text,
            "Expected the Found fragment's rendered text for JanComponent to appear in a batch.");
    }

    [Fact]
    public async Task OnNotFound_WithBothNotFoundPageAndArgsPath_PreferArgs()
    {
        // Create a new router instance for this test to control Attach() timing
        var services = new ServiceCollection();
        var testNavManager = new TestNavigationManager();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton<NavigationManager>(testNavManager);
        services.AddSingleton<INavigationInterception, TestNavigationInterception>();
        services.AddSingleton<IScrollToLocationHash, TestScrollToLocationHash>();
        var serviceProvider = services.BuildServiceProvider();

        var testRenderer = new TestRenderer(serviceProvider);
        testRenderer.ShouldHandleExceptions = true;
        var testRouter = (Router)testRenderer.InstantiateComponent<Router>();
        testRouter.AppAssembly = Assembly.GetExecutingAssembly();
        testRouter.Found = routeData => (builder) => builder.AddContent(0, $"Rendering route matching {routeData.PageType}");

        var parameters = new Dictionary<string, object>
        {
            { nameof(Router.AppAssembly), typeof(RouterTest).Assembly },
            { nameof(Router.NotFoundPage), typeof(NotFoundTestComponent) }
        };

        // Subscribe to OnNotFound event BEFORE router attaches and sets up its own subscription
        testNavManager.OnNotFound += (sender, args) =>
        {
            args.Path = "/jan"; // This should take precedence over NotFoundPage
        };

        // Now assign the root component ID which will call Attach()
        testRenderer.AssignRootComponentId(testRouter);

        await testRenderer.Dispatcher.InvokeAsync(() =>
            testRouter.SetParametersAsync(ParameterView.FromDictionary(parameters)));

        // trigger the NavigationManager's OnNotFound event
        await testRenderer.Dispatcher.InvokeAsync(() => testNavManager.TriggerNotFound());

        // The Router should have rendered using RenderComponentByRoute (args.Path) instead of NotFoundPage,
        // routed through the user-supplied <Found> fragment.
        var textFrame = testRenderer.Batches
            .SelectMany(b => b.ReferenceFrames)
            .FirstOrDefault(f => f.FrameType == RenderTreeFrameType.Text
                && f.TextContent == $"Rendering route matching {typeof(JanComponent)}");
        Assert.True(textFrame.FrameType == RenderTreeFrameType.Text,
            "Expected the args.Path component (JanComponent) to be rendered through Found, not NotFoundTestComponent.");
        Assert.DoesNotContain(testRenderer.Batches
            .SelectMany(b => b.ReferenceFrames),
            f => f.FrameType == RenderTreeFrameType.Text
                && f.TextContent == $"Rendering route matching {typeof(NotFoundTestComponent)}");
    }

    [Fact]
    public async Task FindComponentTypeByRoute_WithValidRoute_ReturnsComponentType()
    {
        var parameters = new Dictionary<string, object>
        {
            { nameof(Router.AppAssembly), typeof(RouterTest).Assembly }
        };

        await _renderer.Dispatcher.InvokeAsync(() =>
            _router.SetParametersAsync(ParameterView.FromDictionary(parameters)));

        var result = _router.FindComponentTypeByRoute("/jan");
        Assert.Equal(typeof(JanComponent), result);
    }

    [Fact]
    public async Task RenderComponentByRoute_WithInvalidRoute_ThrowsException()
    {
        var parameters = new Dictionary<string, object>
        {
            { nameof(Router.AppAssembly), typeof(RouterTest).Assembly }
        };

        await _renderer.Dispatcher.InvokeAsync(() =>
            _router.SetParametersAsync(ParameterView.FromDictionary(parameters)));

        var builder = new RenderTreeBuilder();

        var exception = Assert.Throws<InvalidOperationException>(() =>
        {
            _router.RenderComponentByRoute(builder, "/nonexistent-route");
        });
        Assert.Contains("No component found for route '/nonexistent-route'", exception.Message);
    }

    private Task RenderHostAsync(RouterHostComponent host)
    {
        var hostId = _renderer.AssignRootComponentId(host);
        return _renderer.Dispatcher.InvokeAsync(() => _renderer.RenderRootComponentAsync(hostId));
    }

    // Declares the router the way an app does: the OnNavigateAsync callback belongs to the parent component,
    // which re-renders, and passes new parameters to the router, as soon as the handler returns.
    private sealed class RouterHostComponent : ComponentBase
    {
        public Func<NavigationContext, Task> OnNavigate { get; set; }

        public int NavigatingRenderCount { get; private set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<Router>(0);
            builder.AddComponentParameter(1, nameof(Router.AppAssembly), typeof(RouterTest).Assembly);
            builder.AddComponentParameter(2, nameof(Router.Found), (RenderFragment<RouteData>)(routeData => found =>
            {
                found.OpenComponent(0, routeData.PageType);
                found.CloseComponent();
            }));
            builder.AddComponentParameter(3, nameof(Router.Navigating), (RenderFragment)(navigating =>
            {
                NavigatingRenderCount++;
                navigating.AddContent(0, "Navigating...");
            }));
            builder.AddComponentParameter(4, nameof(Router.OnNavigateAsync),
                EventCallback.Factory.Create<NavigationContext>(this, context => OnNavigate(context)));
            builder.CloseComponent();
        }
    }

    internal class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() =>
            Initialize("https://www.example.com/subdir/", "https://www.example.com/subdir/jan");

        public void NotifyLocationChanged(string uri, bool intercepted, string state = null)
        {
            Uri = uri;
            NotifyLocationChanged(intercepted);
        }

        public void TriggerNotFound()
        {
            base.NotFound();
        }
    }

    internal sealed class TestNavigationInterception : INavigationInterception
    {
        public static readonly TestNavigationInterception Instance = new TestNavigationInterception();

        public Task EnableNavigationInterceptionAsync()
        {
            return Task.CompletedTask;
        }
    }

    internal sealed class TestScrollToLocationHash : IScrollToLocationHash
    {
        public Task RefreshScrollPositionForHash(string locationAbsolute)
        {
            return Task.CompletedTask;
        }
    }

    [Route("feb")]
    public class FebComponent : ComponentBase { }

    [Route("jan")]
    public class JanComponent : ComponentBase { }

    [Route("a/{*matchAnything}")]
    public class MatchAnythingComponent : ComponentBase { }

    [Route("a/b/c")]
    public class MultiSegmentRouteComponent : ComponentBase { }

    [Route("not-found")]
    public class NotFoundTestComponent : ComponentBase { }

}
