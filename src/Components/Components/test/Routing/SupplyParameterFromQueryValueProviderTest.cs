// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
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
        await using var scenario = new GatedNavigationScenario();
        await scenario.StartAsync();
        var rootValueWhileNavigationIsBlocked = scenario.Root.Value;

        await scenario.Renderer.Dispatcher.InvokeAsync(() => scenario.Page.UpdateChild());

        Assert.Equal((1, 1), scenario.Page.ChildParameters);
        Assert.Equal("42", rootValueWhileNavigationIsBlocked);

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
    }

    [Fact]
    public async Task OutgoingQueuedRenderKeepsItsQueryUntilRouteContentIsReplaced()
    {
        await using var scenario = new GatedNavigationScenario();
        QueryPublicationPage outgoing = null;
        DestinationQueryPage destination = null;
        NavigationRenderTrigger retained = null;
        DestinationQueryPage outgoingNewChild = null;
        var layouts = new List<object>();
        await scenario.InitializeAsync(route => builder =>
        {
            builder.OpenComponent<LayoutView>(0);
            builder.AddComponentParameter(1, nameof(LayoutView.ChildContent), (RenderFragment)(content =>
            {
                content.OpenComponent(0, route.PageType);
                content.AddComponentReferenceCapture(1, component =>
                {
                    if (component is QueryPublicationPage page)
                    {
                        outgoing = page;
                    }
                    else
                    {
                        destination = (DestinationQueryPage)component;
                    }
                });
                content.CloseComponent();
            }));
            builder.AddComponentReferenceCapture(2, component => layouts.Add(component));
            builder.CloseComponent();

            builder.OpenComponent<NavigationRenderTrigger>(3);
            builder.AddComponentParameter(4, nameof(NavigationRenderTrigger.Content), (RenderFragment)(_ => { }));
            builder.AddComponentReferenceCapture(5, component => retained = (NavigationRenderTrigger)component);
            builder.CloseComponent();
        });

        var trigger = new NavigationRenderTrigger();
        await scenario.Renderer.Dispatcher.InvokeAsync(() =>
        {
            scenario.Renderer.AssignRootComponentId(trigger);
            trigger.Render(() =>
            {
                scenario.Navigation.NavigateTo("/queued-query-destination?value=42");
                outgoing.UpdateChild();
                retained.Render(builder =>
                {
                    builder.OpenComponent<DestinationQueryPage>(0);
                    builder.AddComponentReferenceCapture(1, component => outgoingNewChild = (DestinationQueryPage)component);
                    builder.CloseComponent();
                });
            });
        });

        Assert.Equal((1, 1), outgoing.ChildParameters);
        Assert.Equal(1, outgoingNewChild.FirstValue);
        Assert.Equal(42, destination.FirstValue);
        Assert.Single(layouts);
    }

    [Fact]
    public async Task CoalescedRouteHostReceivesDestinationQueryOnFirstDelivery()
    {
        await using var scenario = new GatedNavigationScenario();
        MutableRouteHost host = null;
        DestinationQueryPage destination = null;
        await scenario.InitializeAsync(route => builder =>
        {
            builder.OpenComponent<MutableRouteHost>(0);
            builder.AddComponentParameter(1, nameof(MutableRouteHost.RouteData), route);
            builder.AddComponentParameter(2, nameof(MutableRouteHost.Capture), (Action<object>)(component =>
            {
                if (component is DestinationQueryPage page)
                {
                    destination = page;
                }
            }));
            builder.AddComponentReferenceCapture(3, component => host = (MutableRouteHost)component);
            builder.CloseComponent();
        });

        await scenario.Renderer.Dispatcher.InvokeAsync(() =>
        {
            var trigger = new NavigationRenderTrigger();
            scenario.Renderer.AssignRootComponentId(trigger);
            trigger.Render(() =>
            {
                scenario.Navigation.NavigateTo("/queued-query-destination?value=42");
                host.Render();
            });
        });

        Assert.NotNull(destination);
        Assert.Equal(42, destination.FirstValue);
    }

    private sealed class MutableRouteHost : IComponent
    {
        private readonly RenderFragment _render;
        private RenderHandle _handle;
        private bool _pending;

        public MutableRouteHost() => _render = RenderRoute;

        [Parameter]
        public RouteData RouteData { get; set; }

        [Parameter]
        public Action<object> Capture { get; set; }

        public void Attach(RenderHandle renderHandle) => _handle = renderHandle;

        public Task SetParametersAsync(ParameterView parameters)
        {
            parameters.SetParameterProperties(this);
            Render();
            return Task.CompletedTask;
        }

        public void Render()
        {
            if (_pending)
            {
                return;
            }

            _pending = true;
            _handle.Render(_render);
        }

        private void RenderRoute(RenderTreeBuilder builder)
        {
            _pending = false;
            builder.OpenComponent(0, RouteData.PageType);
            builder.AddComponentReferenceCapture(1, Capture);
            builder.CloseComponent();
        }
    }

    [Fact]
    public async Task SupersededRouteDoesNotPublishItsQuery()
    {
        await using var scenario = new GatedNavigationScenario();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gateStarted = false;
        TrackingQuerySubscriber subscriber = null;
        await scenario.InitializeAsync(_ =>
        {
            var isSecondRoute = scenario.Navigation.Uri.EndsWith("?value=20", StringComparison.Ordinal);
            return builder =>
            {
                if (isSecondRoute)
                {
                    scenario.Router.OnNavigateAsync = new EventCallback<NavigationContext>(null, (Func<Task>)(() =>
                    {
                        gateStarted = true;
                        return gate.Task;
                    }));
                    scenario.Navigation.NavigateTo("/test?value=10");
                }

                builder.OpenComponent<TrackingQuerySubscriber>(0);
                builder.AddComponentReferenceCapture(1, component => subscriber = (TrackingQuerySubscriber)component);
                builder.CloseComponent();
            };
        });

        try
        {
            var trigger = new NavigationRenderTrigger();
            await scenario.Renderer.Dispatcher.InvokeAsync(() =>
            {
                scenario.Renderer.AssignRootComponentId(trigger);
                trigger.Render(() =>
                {
                    scenario.Navigation.NavigateTo("/test?value=10");
                    scenario.Navigation.NavigateTo("/test?value=20");
                });
            });

            Assert.True(gateStarted);
            Assert.Equal([1], subscriber.Values);
        }
        finally
        {
            gate.SetResult();
        }
    }

    [Fact]
    public async Task QuerySetterNavigationUpdatesAllQueryParameters()
    {
        var navigation = new FakeNavigationManager();
        var services = new ServiceCollection();
        services.AddSingleton<NavigationManager>(navigation);
        services.AddSupplyValueFromQueryProvider();
        await using var serviceProvider = services.BuildServiceProvider();
        await using var renderer = new TestRenderer(serviceProvider);
        var subscriber = new NavigatingQuerySubscriber(navigation);
        var componentId = await renderer.Dispatcher.InvokeAsync(() => renderer.AssignRootComponentId(subscriber));
        await renderer.RenderRootComponentAsync(componentId);

        await renderer.Dispatcher.InvokeAsync(() => navigation.NavigateTo("?value=A"));

        Assert.Equal(("B", "B"), (subscriber.First, subscriber.Second));
    }

    private sealed class NavigatingQuerySubscriber(NavigationManager navigation) : ComponentBase
    {
        private string _first;

        [SupplyParameterFromQuery(Name = "value")]
        public string First
        {
            get => _first;
            set
            {
                _first = value;
                if (value == "A")
                {
                    navigation.NavigateTo("?value=B");
                }
            }
        }

        [SupplyParameterFromQuery(Name = "value")]
        public string Second { get; set; }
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
        private readonly TaskCompletionSource _navigationStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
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
            await InitializeAsync(_ => builder =>
            {
                builder.OpenComponent<QueryPublicationPage>(0);
                builder.AddComponentReferenceCapture(1, component => Page = (QueryPublicationPage)component);
                builder.CloseComponent();
            }, blockNavigation: true);
            await Renderer.Dispatcher.InvokeAsync(() => Navigation.NotifyLocationChanged("http://localhost/test?value=42", false));
            await _navigationStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }

        public async Task InitializeAsync(RenderFragment<RouteData> found, bool blockNavigation = false)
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
                [nameof(Router.Found)] = found,
                [nameof(Router.OnNavigateAsync)] = new EventCallback<NavigationContext>(null, (Func<NavigationContext, Task>)(async context =>
                {
                    if (blockNavigation && context.Path.EndsWith("?value=42", StringComparison.Ordinal))
                    {
                        _navigationStarted.SetResult();
                        await _navigationRelease.Task;
                    }
                })),
            }));
        }

        public async ValueTask DisposeAsync()
        {
            await Renderer.DisposeAsync();
            _navigationRelease.TrySetResult();
            await _services.DisposeAsync();
        }
    }

    [Fact]
    public async Task QueryOnlyNavigationReplacesTypedChildBeforeNotifyingIt()
    {
        await using var scenario = new GatedNavigationScenario();
        await scenario.InitializeAsync(RenderRouteWithLayout);
        await scenario.Renderer.Dispatcher.InvokeAsync(() => scenario.Navigation.NavigateTo("/query-driven?value=1"));
        var page = GetRenderedComponent<QueryDrivenPage>(scenario.Renderer);

        Assert.Equal(1, page.IntegerValue);
        scenario.Renderer.ShouldHandleExceptions = true;
        await scenario.Renderer.Dispatcher.InvokeAsync(() => scenario.Navigation.NavigateTo("/query-driven?value=all"));

        Assert.Empty(scenario.Renderer.HandledExceptions);
        Assert.Equal("all", page.TextValue);
    }

    [Fact]
    public async Task QueuedLayoutRenderDoesNotMountDestinationWithOutgoingQuery()
    {
        await using var scenario = new GatedNavigationScenario();
        await scenario.InitializeAsync(RenderRouteWithLayout);
        var layout = GetRenderedComponent<RerenderingLayout>(scenario.Renderer);

        await scenario.Renderer.Dispatcher.InvokeAsync(() =>
        {
            var trigger = new NavigationRenderTrigger();
            scenario.Renderer.AssignRootComponentId(trigger);
            trigger.Render(() =>
            {
                scenario.Navigation.NavigateTo("/queued-query-destination?value=42");
                layout.Rerender();
            });
        });

        Assert.Equal(42, GetRenderedComponent<DestinationQueryPage>(scenario.Renderer).FirstValue);
    }

    private static RenderFragment RenderRouteWithLayout(RouteData route) => builder =>
    {
        builder.OpenComponent<RouteView>(0);
        builder.AddComponentParameter(1, nameof(RouteView.RouteData), route);
        builder.AddComponentParameter(2, nameof(RouteView.DefaultLayout), typeof(RerenderingLayout));
        builder.CloseComponent();
    };

    private static T GetRenderedComponent<T>(TestRenderer renderer) where T : IComponent
        => renderer.Batches.SelectMany(batch => batch.ReferenceFrames)
            .Where(frame => frame.FrameType == RenderTreeFrameType.Component)
            .Select(frame => frame.Component).OfType<T>().Distinct().Single();

    [Route("/query-driven")]
    public sealed class QueryDrivenPage : ComponentBase
    {
        [SupplyParameterFromQuery]
        public string Value { get; set; }

        private TypedQueryChild _integerChild;
        private QuerySubscriber _textChild;
        public int IntegerValue => _integerChild.Value;
        public string TextValue => _textChild?.Value;

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (Value == "all")
            {
                builder.OpenComponent<QuerySubscriber>(0);
                builder.AddComponentReferenceCapture(1, instance => _textChild = (QuerySubscriber)instance);
            }
            else
            {
                builder.OpenComponent<TypedQueryChild>(2);
                builder.AddComponentReferenceCapture(3, instance => _integerChild = (TypedQueryChild)instance);
            }

            builder.CloseComponent();
        }
    }

    private sealed class RerenderingLayout : LayoutComponentBase
    {
        public void Rerender() => StateHasChanged();

        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, Body);
    }

    private sealed class QuerySubscriber : ComponentBase
    {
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

    [Route("/queued-query-destination")]
    public sealed class DestinationQueryPage : ComponentBase
    {
        [SupplyParameterFromQuery]
        public int Value { get; set; }

        public int FirstValue { get; private set; }

        protected override void OnInitialized() => FirstValue = Value;
    }

    private sealed class NavigationRenderTrigger : IComponent
    {
        private RenderHandle _renderHandle;

        [Parameter]
        public RenderFragment Content { get; set; }

        public void Attach(RenderHandle renderHandle) => _renderHandle = renderHandle;

        public Task SetParametersAsync(ParameterView parameters)
        {
            parameters.SetParameterProperties(this);
            return Task.CompletedTask;
        }

        public void Render(Action action) => _renderHandle.Render(_ => action());

        public void Render(RenderFragment fragment) => _renderHandle.Render(fragment);
    }

    private sealed class TrackingQuerySubscriber : ComponentBase
    {
        [SupplyParameterFromQuery]
        public int Value { get; set; }

        public List<int> Values { get; } = [];

        protected override void OnParametersSet() => Values.Add(Value);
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
            NotifyLocationChanged(ToAbsoluteUri(uri).AbsoluteUri, false);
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
