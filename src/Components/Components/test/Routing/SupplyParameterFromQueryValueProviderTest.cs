// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Test.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Microsoft.AspNetCore.Components.Routing;

public class SupplyParameterFromQueryValueProviderTest
{
    [Fact]
    public void NavigationWithNestedComponentsDoesNotThrowCollectionModifiedException()
    {
        // This test reproduces the bug where navigating causes a child component with
        // [SupplyParameterFromQuery] to be rendered, which modifies the subscribers collection
        // while it's being enumerated during OnLocationChanged

        // Arrange
        var serviceCollection = new ServiceCollection();
        var navigationManager = new FakeNavigationManager();
        serviceCollection.AddSingleton<NavigationManager>(navigationManager);
        serviceCollection.AddSupplyValueFromQueryProvider();
        var services = serviceCollection.BuildServiceProvider();

        var renderer = new TestRenderer(services);

        // Create a parent component that conditionally renders a child based on query parameter
        var parentComponent = new ConditionalParentComponent();
        var parentComponentId = renderer.AssignRootComponentId(parentComponent);

        // Initial render - parent without child
        navigationManager.NotifyLocationChanged("http://localhost/test", false);
        parentComponent.TriggerRender();

        // Assert initial state
        Assert.Single(renderer.Batches);

        // Act - Navigate to URL that causes child to be rendered
        // This should trigger OnLocationChanged which enumerates subscribers,
        // and the child component subscribes during that enumeration
        var exception = Record.Exception(() =>
        {
            navigationManager.NotifyLocationChanged("http://localhost/test?parentParam=showChild", false);
        });

        // Assert - No exception should be thrown
        Assert.Null(exception);

        // Verify the components rendered correctly
        Assert.True(renderer.Batches.Count >= 2, "Should have rendered at least twice");
    }

    [Fact]
    public async Task OutgoingChildAndLoadingContentReceiveTheirOwnQueriesDuringNavigation()
    {
        await using var scenario = new GatedNavigationScenario { PendingQueryValue = "42" };
        await scenario.StartAsync();

        await scenario.Renderer.Dispatcher.InvokeAsync(() => scenario.Page.UpdateChild());

        Assert.Equal((1, 1), scenario.Page.ChildParameters);

        TypedQueryChild loadingContent = null;
        await scenario.Renderer.RenderRootComponentAsync(scenario.RouterId, ParameterView.FromDictionary(new Dictionary<string, object>
        {
            [nameof(Router.Navigating)] = (RenderFragment)(builder =>
            {
                builder.OpenComponent<TypedQueryChild>(0);
                builder.AddComponentReferenceCapture(1, component => loadingContent = (TypedQueryChild)component);
                builder.CloseComponent();
            }),
        }));

        Assert.NotNull(loadingContent);
        Assert.Equal(42, loadingContent.Value);
        Assert.Equal("1", scenario.Root.Value);
    }

    [Fact]
    public async Task PendingSubscriberIsUpdatedWhenFinalQueryMatchesItsInitialQuery()
    {
        await using var scenario = new GatedNavigationScenario { BlockSecondNavigation = true };
        await scenario.StartAsync();
        var child = new QuerySubscriber();
        var childId = await scenario.Renderer.Dispatcher.InvokeAsync(() => scenario.Renderer.AssignRootComponentId(child));
        await scenario.Renderer.RenderRootComponentAsync(childId);
        Assert.Equal("A", child.Value);

        await scenario.Renderer.Dispatcher.InvokeAsync(() => scenario.Navigation.NotifyLocationChanged("http://localhost/test?value=B", false));
        await scenario.SecondNavigationStarted.WaitAsync(TimeSpan.FromSeconds(10));
        await scenario.Renderer.RenderRootComponentAsync(childId, ParameterView.FromDictionary(new Dictionary<string, object>
        {
            [nameof(QuerySubscriber.Trigger)] = 1,
        }));
        Assert.Equal("B", child.Value);

        var destinationRendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await scenario.Renderer.Dispatcher.InvokeAsync(() =>
        {
            scenario.Router.Found = _ => _ => destinationRendered.TrySetResult();
            scenario.Navigation.NotifyLocationChanged("http://localhost/test?value=A#final", false);
        });
        await destinationRendered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await scenario.Renderer.Dispatcher.InvokeAsync(() => Assert.Equal("A", child.Value));
    }

    [Fact]
    public async Task RemovingBlockingRouterPublishesQueryAfterDisposingItsDescendants()
    {
        await using var scenario = new GatedNavigationScenario();
        await scenario.StartAsync();

        await scenario.Renderer.Dispatcher.InvokeAsync(() => scenario.Renderer.RemoveRootComponent(scenario.RouterId));

        Assert.Equal("A", scenario.Root.Value);
    }

    private sealed class GatedNavigationScenario : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        public readonly FakeNavigationManager Navigation = new();
        public readonly QuerySubscriber Root = new();
        public TestRenderer Renderer { get; }
        public Router Router { get; private set; }
        public int RouterId { get; private set; }
        public QueryPublicationPage Page { get; private set; }
        public Task SecondNavigationStarted => _secondNavigationStarted.Task;
        public bool BlockSecondNavigation { get; init; }
        public string PendingQueryValue { get; init; } = "A";
        private readonly TaskCompletionSource _navigationStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _secondNavigationStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _navigationRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public GatedNavigationScenario()
        {
            var services = new ServiceCollection();
            services.AddSingleton<NavigationManager>(Navigation);
            services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
            services.AddSingleton<INavigationInterception, RouterTest.TestNavigationInterception>();
            services.AddSingleton<IScrollToLocationHash, RouterTest.TestScrollToLocationHash>();
            services.AddSupplyValueFromQueryProvider();
            _services = services.BuildServiceProvider();
            Renderer = new TestRenderer(_services);
        }

        public async Task StartAsync()
        {
            var rootId = await Renderer.Dispatcher.InvokeAsync(() =>
            {
                Navigation.NotifyLocationChanged("http://localhost/test?value=1", false);
                return Renderer.AssignRootComponentId(Root);
            });
            await Renderer.RenderRootComponentAsync(rootId);
            await Renderer.Dispatcher.InvokeAsync(() =>
            {
                Router = (Router)Renderer.InstantiateComponent<Router>();
                RouterId = Renderer.AssignRootComponentId(Router);
            });
            await Renderer.RenderRootComponentAsync(RouterId, ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(Router.AppAssembly)] = typeof(QueryPublicationPage).Assembly,
                [nameof(Router.Found)] = (RenderFragment<RouteData>)(_ => builder =>
                {
                    builder.OpenComponent<QueryPublicationPage>(0);
                    builder.AddComponentReferenceCapture(1, component => Page = (QueryPublicationPage)component);
                    builder.CloseComponent();
                }),
                [nameof(Router.OnNavigateAsync)] = new EventCallback<NavigationContext>(null, (Func<NavigationContext, Task>)(async context =>
                {
                    if (context.Path.EndsWith($"?value={PendingQueryValue}", StringComparison.Ordinal))
                    {
                        _navigationStarted.SetResult();
                        await _navigationRelease.Task;
                    }
                    else if (BlockSecondNavigation && context.Path.EndsWith("?value=B", StringComparison.Ordinal))
                    {
                        _secondNavigationStarted.SetResult();
                        await _navigationRelease.Task;
                    }
                })),
            }));
            await Renderer.Dispatcher.InvokeAsync(() => Navigation.NotifyLocationChanged($"http://localhost/test?value={PendingQueryValue}", false));
            await _navigationStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("1", Root.Value);
        }

        public async ValueTask DisposeAsync()
        {
            await Renderer.DisposeAsync();
            _navigationRelease.TrySetResult();
            await _services.DisposeAsync();
        }
    }

    private sealed class QuerySubscriber : ComponentBase
    {
        [Parameter]
        public int Trigger { get; set; }

        [SupplyParameterFromQuery]
        public string Value { get; set; }
    }

    [Route("/test")]
    public sealed class QueryPublicationPage : ComponentBase
    {
        private int _trigger;
        private TypedQueryChild _child;
        public (int Trigger, int Value) ChildParameters => (_child.Trigger, _child.Value);

        public void UpdateChild()
        {
            _trigger++;
            StateHasChanged();
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<TypedQueryChild>(0);
            builder.AddComponentParameter(1, nameof(TypedQueryChild.Trigger), _trigger);
            builder.AddComponentReferenceCapture(2, component => _child = (TypedQueryChild)component);
            builder.CloseComponent();
        }
    }

    private sealed class TypedQueryChild : ComponentBase
    {
        [Parameter]
        public int Trigger { get; set; }

        [SupplyParameterFromQuery]
        public int Value { get; set; }
    }

    private class FakeNavigationManager : NavigationManager
    {
        public FakeNavigationManager()
        {
            Initialize("http://localhost/", "http://localhost/test");
        }

        public void NotifyLocationChanged(string uri, bool isInterceptedLink)
        {
            Uri = uri;
            NotifyLocationChanged(isInterceptedLink);
        }

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
            throw new NotImplementedException();
        }
    }

    private class ConditionalParentComponent : AutoRenderComponent
    {
        [SupplyParameterFromQuery]
        public string ParentParam { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "div");
            builder.AddContent(1, $"Parent: {ParentParam}");

            if (ParentParam == "showChild")
            {
                builder.OpenComponent<ChildWithQueryParamComponent>(2);
                builder.CloseComponent();
            }

            builder.CloseElement();
        }
    }

    private class ChildWithQueryParamComponent : AutoRenderComponent
    {
        [SupplyParameterFromQuery]
        public string ChildParam { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "div");
            builder.AddContent(1, $"Child: {ChildParam}");
            builder.CloseElement();
        }
    }
}
