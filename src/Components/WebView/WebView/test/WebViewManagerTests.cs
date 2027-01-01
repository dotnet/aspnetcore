// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace Microsoft.AspNetCore.Components.WebView;

public class WebViewManagerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TryDispatchAsync_WithoutActivePage_ReturnsFalse(bool disposed)
    {
        await using var services = RegisterTestServices().AddTestBlazorWebView().BuildServiceProvider();
        await using var webViewManager = new TestWebViewManager(services, new TestFileProvider());
        if (disposed)
        {
            webViewManager.ReceiveAttachPageMessage();
            await webViewManager.DisposeAsync();
        }

        var invoked = false;
        var result = await webViewManager.TryDispatchAsync(_ => invoked = true);

        Assert.False(result);
        Assert.False(invoked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TryDispatchAsync_WithActivePage_UsesPageServiceProvider(bool actionThrows)
    {
        await using var services = RegisterTestServices().AddTestBlazorWebView().BuildServiceProvider();
        await using var webViewManager = new TestWebViewManager(services, new TestFileProvider());
        await webViewManager.AddRootComponentAsync(typeof(MyComponent), "#app", ParameterView.Empty);
        webViewManager.ReceiveAttachPageMessage();
        var context = webViewManager.CurrentPageContext;
        Assert.NotNull(context);
        var scopedService = Assert.Single(services.GetRequiredService<SingletonService>().Services);
        var expectedException = new InvalidOperationException("Work item failed.");
        var invocationCount = 0;

        var dispatch = webViewManager.TryDispatchAsync(provider =>
        {
            invocationCount++;
            Assert.True(webViewManager.Dispatcher.CheckAccess());
            Assert.Same(context.ServiceProvider, provider);
            Assert.Same(scopedService, provider.GetRequiredService<ScopedService>());
            if (actionThrows)
            {
                throw expectedException;
            }
        });

        if (actionThrows)
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => dispatch);
            Assert.Same(expectedException, exception);
        }
        else
        {
            Assert.True(await dispatch);
        }

        Assert.Equal(1, invocationCount);
    }

    [Fact]
    public async Task TryDispatchAsync_AfterCapturedPageIsReplaced_ReturnsFalse()
    {
        await using var services = RegisterTestServices().AddTestBlazorWebView().BuildServiceProvider();
        await using var webViewManager = new TestWebViewManager(services, new TestFileProvider());
        await webViewManager.AddRootComponentAsync(typeof(MyComponent), "#app", ParameterView.Empty);
        webViewManager.ReceiveAttachPageMessage();
        var originalContext = webViewManager.CurrentPageContext;
        Assert.NotNull(originalContext);
        var invoked = false;
        Task<bool> dispatch = Task.FromResult(false);

        await webViewManager.Dispatcher.InvokeAsync(() =>
        {
            var dispatchQueued = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    Assert.False(webViewManager.Dispatcher.CheckAccess());
                    dispatch = webViewManager.TryDispatchAsync(provider => invoked = true);
                    dispatchQueued.SetResult();
                }
                catch (Exception exception)
                {
                    dispatchQueued.SetException(exception);
                }
            });
            dispatchQueued.Task.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
            Assert.False(dispatch.IsCompleted);

            // Replace the page through IPC while the captured page's dispatch is still queued.
            webViewManager.ReceiveAttachPageMessage();
            Assert.NotSame(originalContext, webViewManager.CurrentPageContext);
            Assert.NotNull(webViewManager.CurrentPageContext);
        });

        Assert.False(await dispatch.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.False(invoked);
    }

    [Fact]
    public async Task DisposingWebViewManager_DoesNotDisconnectAnActiveDispatch()
    {
        await using var services = RegisterTestServices().AddTestBlazorWebView().BuildServiceProvider();
        await using var webViewManager = new TestWebViewManager(services, new TestFileProvider());
        var componentCaptured = new TaskCompletionSource<ComponentAwaitingJSInvocationOnDisposal>();
        await webViewManager.AddRootComponentAsync(typeof(ComponentAwaitingJSInvocationOnDisposal), "#app",
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(ComponentAwaitingJSInvocationOnDisposal.Capture)] =
                    (Action<ComponentAwaitingJSInvocationOnDisposal>)componentCaptured.SetResult,
            }));
        webViewManager.ReceiveAttachPageMessage();
        var component = await componentCaptured.Task.WaitAsync(TimeSpan.FromSeconds(30));
        // Keep cleanup valid if the accepted action cannot start its new invocation.
        component.PendingInvocation = Task.FromResult("initial");
        var context = webViewManager.CurrentPageContext;
        var scopedService = Assert.Single(services.GetRequiredService<SingletonService>().Services);
        var dispatchStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var continueDispatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposalRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task disposal = Task.CompletedTask;
        Task requestDisposal = Task.CompletedTask;
        var dispatch = Task.Run(() => webViewManager.TryDispatchAsync(provider =>
        {
            Assert.Same(context.ServiceProvider, provider);
            dispatchStarted.SetResult();
            continueDispatch.Task.GetAwaiter().GetResult();
            component.PendingInvocation = provider.GetRequiredService<IJSRuntime>()
                .InvokeAsync<string>("acceptedBeforeClosing").AsTask();
        }));

        try
        {
            await dispatchStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));
            requestDisposal = Task.Run(() =>
            {
                Assert.False(webViewManager.Dispatcher.CheckAccess());
                disposal = webViewManager.DisposeAsync().AsTask();
                disposalRequested.SetResult();
            });
            await disposalRequested.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.False(disposal.IsCompleted);
            continueDispatch.SetResult();
            Assert.True(await dispatch.WaitAsync(TimeSpan.FromSeconds(30)));
            await Task.Run(() => webViewManager.Dispatcher.InvokeAsync(() => { }))
                .WaitAsync(TimeSpan.FromSeconds(30));

            Assert.False(component.PendingInvocation.IsFaulted, component.PendingInvocation.Exception?.ToString());
            Assert.True(component.DisposalStarted);
            Assert.False(disposal.IsCompleted);
            Assert.False(scopedService.Disposed);
            Assert.Same(context, webViewManager.CurrentPageContext);
            Assert.True(IpcCommon.TryDeserializeOutgoing(
                webViewManager.SentIpcMessages.Last(), out var messageType, out var args));
            Assert.Equal(IpcCommon.OutgoingMessageType.BeginInvokeJS, messageType);
            Assert.Equal("acceptedBeforeClosing", args[1].GetString());
            var invocationId = args[0].GetInt64();
            webViewManager.ReceiveIpcMessage(IpcCommon.IncomingMessageType.EndInvokeJS,
                invocationId, true, $"[{invocationId},true,\"completed\"]");
            await disposal.WaitAsync(TimeSpan.FromSeconds(30));

            Assert.Equal("completed", component.Result);
            Assert.True(scopedService.Disposed);
            Assert.Null(webViewManager.CurrentPageContext);
        }
        finally
        {
            continueDispatch.TrySetResult();
            _ = await Record.ExceptionAsync(() => dispatch.WaitAsync(TimeSpan.FromSeconds(30)));
            _ = await Record.ExceptionAsync(() => requestDisposal.WaitAsync(TimeSpan.FromSeconds(30)));
            if (!component.PendingInvocation.IsCompleted)
            {
                Assert.True(IpcCommon.TryDeserializeOutgoing(
                    webViewManager.SentIpcMessages.Last(), out _, out var args));
                var invocationId = args[0].GetInt64();
                await webViewManager.Dispatcher.InvokeAsync(() =>
                    Microsoft.JSInterop.Infrastructure.DotNetDispatcher.EndInvokeJS(
                        context.JSRuntime, $"[{invocationId},true,\"cleanup\"]"));
            }

            _ = await Record.ExceptionAsync(() => disposal.WaitAsync(TimeSpan.FromSeconds(30)));
        }
    }

    [Fact]
    public async Task TryDispatchAsync_WhileScopeDisposalIsPending_ReturnsFalse()
    {
        var disposalEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDisposal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scopedService = new GatedAsyncDisposableService(disposalEntered, releaseDisposal.Task);
        await using var services = RegisterTestServices()
            .AddTestBlazorWebView()
            .AddScoped(_ => scopedService)
            .BuildServiceProvider();
        await using var webViewManager = new TestWebViewManager(services, new TestFileProvider());
        await webViewManager.AddRootComponentAsync(typeof(ComponentWithGatedAsyncDisposableService), "#app", ParameterView.Empty);
        webViewManager.ReceiveAttachPageMessage();
        var context = webViewManager.CurrentPageContext;
        Assert.NotNull(context);
        Task disposal = Task.CompletedTask;
        var invoked = false;

        try
        {
            disposal = webViewManager.DisposeAsync().AsTask();
            await disposalEntered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.False(disposal.IsCompleted);
            Assert.False(scopedService.Disposed);
            Assert.Same(context, webViewManager.CurrentPageContext);

            var result = await webViewManager.TryDispatchAsync(_ => invoked = true)
                .WaitAsync(TimeSpan.FromSeconds(30));

            Assert.False(invoked);
            Assert.False(result);
        }
        finally
        {
            releaseDisposal.TrySetResult();
            await disposal.WaitAsync(TimeSpan.FromSeconds(30));
        }

        Assert.True(scopedService.Disposed);
        Assert.Null(webViewManager.CurrentPageContext);
    }

    [Fact]
    public async Task CanRenderRootComponentAsync()
    {
        // Arrange
        var services = RegisterTestServices().AddTestBlazorWebView().BuildServiceProvider();
        var fileProvider = new TestFileProvider();
        var webViewManager = new TestWebViewManager(services, fileProvider);
        await webViewManager.AddRootComponentAsync(typeof(MyComponent), "#app", ParameterView.Empty);

        // Act
        Assert.Empty(webViewManager.SentIpcMessages);
        webViewManager.ReceiveAttachPageMessage();

        // Assert
        Assert.Collection(webViewManager.SentIpcMessages,
            m => AssertHelpers.IsAttachWebRendererInteropMessage(m),
            m => AssertHelpers.IsAttachToDocumentMessage(m, 0, "#app"),
            m => AssertHelpers.IsRenderBatch(m));
    }

    [Fact]
    public async Task CanRenderRootComponent_AfterThePageIsAttachedAsync()
    {
        // Arrange
        var services = RegisterTestServices().AddTestBlazorWebView().BuildServiceProvider();
        var fileProvider = new TestFileProvider();
        var webViewManager = new TestWebViewManager(services, fileProvider);

        Assert.Empty(webViewManager.SentIpcMessages);
        webViewManager.ReceiveAttachPageMessage();

        // Act
        Assert.Collection(webViewManager.SentIpcMessages,
            m => AssertHelpers.IsAttachWebRendererInteropMessage(m));
        await webViewManager.AddRootComponentAsync(typeof(MyComponent), "#app", ParameterView.Empty);

        // Assert
        Assert.Collection(webViewManager.SentIpcMessages.Skip(1),
            m => AssertHelpers.IsAttachToDocumentMessage(m, 0, "#app"),
            m => AssertHelpers.IsRenderBatch(m));
    }

    [Fact]
    public async Task AttachingToNewPage_DisposesExistingScopeAsync()
    {
        // Arrange
        var services = RegisterTestServices().AddTestBlazorWebView().BuildServiceProvider();
        var fileProvider = new TestFileProvider();
        var webViewManager = new TestWebViewManager(services, fileProvider);
        await webViewManager.AddRootComponentAsync(typeof(MyComponent), "#app", ParameterView.Empty);
        var singleton = services.GetRequiredService<SingletonService>();

        // Act
        Assert.Empty(webViewManager.SentIpcMessages);
        webViewManager.ReceiveAttachPageMessage();
        webViewManager.ReceiveAttachPageMessage();

        // Assert
        Assert.Collection(webViewManager.SentIpcMessages,
            m => AssertHelpers.IsAttachWebRendererInteropMessage(m),
            m => AssertHelpers.IsAttachToDocumentMessage(m, 0, "#app"),
            m => AssertHelpers.IsRenderBatch(m),
            m => AssertHelpers.IsAttachWebRendererInteropMessage(m),
            m => AssertHelpers.IsAttachToDocumentMessage(m, 0, "#app"),
            m => AssertHelpers.IsRenderBatch(m));

        Assert.Equal(2, singleton.Services.Count);
        Assert.NotSame(singleton.Services[0], singleton.Services[1]);
    }

    [Fact]
    public async Task CanDisposeWebViewManagerWithAsyncDisposableServices()
    {
        // Arrange
        var services = RegisterTestServices()
            .AddTestBlazorWebView()
            .AddScoped<AsyncDisposableService>()
            .BuildServiceProvider();
        var fileProvider = new TestFileProvider();
        var webViewManager = new TestWebViewManager(services, fileProvider);
        await webViewManager.AddRootComponentAsync(typeof(MyComponentUsingScopedAsyncDisposableService), "#app", ParameterView.Empty);
        webViewManager.ReceiveAttachPageMessage();

        // Act
        await webViewManager.DisposeAsync();
    }

    [Fact]
    public async Task DisposingWebViewManager_MarksJSRuntimeAsDisconnected()
    {
        // Arrange
        var services = RegisterTestServices().AddTestBlazorWebView().BuildServiceProvider();
        var fileProvider = new TestFileProvider();
        var webViewManager = new TestWebViewManager(services, fileProvider);
        await webViewManager.AddRootComponentAsync(typeof(MyComponent), "#app", ParameterView.Empty);
        webViewManager.ReceiveAttachPageMessage();

        var jsRuntime = webViewManager.CurrentPageContext.JSRuntime;

        // Act
        await webViewManager.DisposeAsync();

        // Assert - After disposal, JS interop calls should throw JSDisconnectedException
        await Assert.ThrowsAsync<JSDisconnectedException>(async () =>
            await jsRuntime.InvokeAsync<string>("someFunction", Array.Empty<object>()));
    }

    [Fact]
    public async Task NavigatingToNewPage_MarksOldJSRuntimeAsDisconnected()
    {
        // Arrange
        var services = RegisterTestServices().AddTestBlazorWebView().BuildServiceProvider();
        var fileProvider = new TestFileProvider();
        var webViewManager = new TestWebViewManager(services, fileProvider);
        await webViewManager.AddRootComponentAsync(typeof(MyComponent), "#app", ParameterView.Empty);

        // Attach to first page
        webViewManager.ReceiveAttachPageMessage();

        var firstPageJSRuntime = webViewManager.CurrentPageContext.JSRuntime;

        // Act - Simulate navigation to a new page by attaching again
        webViewManager.ReceiveAttachPageMessage();

        // Assert - The first page's JS runtime should now be disconnected
        await Assert.ThrowsAsync<JSDisconnectedException>(async () =>
            await firstPageJSRuntime.InvokeAsync<string>("someFunction", Array.Empty<object>()));
    }

    [Fact]
    public async Task AddRootComponentsWithExistingSelector_Throws()
    {
        // Arrange
        const string arbitraryComponentSelector = "some_selector";
        var services = RegisterTestServices().AddTestBlazorWebView().BuildServiceProvider();
        var fileProvider = new TestFileProvider();
        var webViewManager = new TestWebViewManager(services, fileProvider);
        await webViewManager.AddRootComponentAsync(typeof(MyComponent), arbitraryComponentSelector, ParameterView.Empty);

        // Act & assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () => await webViewManager.AddRootComponentAsync(typeof(MyComponent), arbitraryComponentSelector, ParameterView.Empty));

        Assert.Equal($"There is already a root component with selector '{arbitraryComponentSelector}'.", ex.Message);
    }

    [Fact]
    public async Task CanRenderComponentWithInteractiveServerRenderMode()
    {
        // Arrange
        var services = RegisterTestServices().AddTestBlazorWebView().BuildServiceProvider();
        var fileProvider = new TestFileProvider();
        var webViewManager = new TestWebViewManager(services, fileProvider);
        await webViewManager.AddRootComponentAsync(typeof(MyComponentWithInteractiveServerChild), "#app", ParameterView.Empty);

        // Act - should not throw NotSupportedException
        webViewManager.ReceiveAttachPageMessage();

        // Assert
        Assert.Collection(webViewManager.SentIpcMessages,
            m => AssertHelpers.IsAttachWebRendererInteropMessage(m),
            m => AssertHelpers.IsAttachToDocumentMessage(m, 0, "#app"),
            m => AssertHelpers.IsRenderBatch(m));
    }

    [Fact]
    public async Task CanRenderComponentWithInteractiveWebAssemblyRenderMode()
    {
        // Arrange
        var services = RegisterTestServices().AddTestBlazorWebView().BuildServiceProvider();
        var fileProvider = new TestFileProvider();
        var webViewManager = new TestWebViewManager(services, fileProvider);
        await webViewManager.AddRootComponentAsync(typeof(MyComponentWithInteractiveWebAssemblyChild), "#app", ParameterView.Empty);

        // Act - should not throw NotSupportedException
        webViewManager.ReceiveAttachPageMessage();

        // Assert
        Assert.Collection(webViewManager.SentIpcMessages,
            m => AssertHelpers.IsAttachWebRendererInteropMessage(m),
            m => AssertHelpers.IsAttachToDocumentMessage(m, 0, "#app"),
            m => AssertHelpers.IsRenderBatch(m));
    }

    [Fact]
    public async Task CanRenderComponentWithInteractiveAutoRenderMode()
    {
        // Arrange
        var services = RegisterTestServices().AddTestBlazorWebView().BuildServiceProvider();
        var fileProvider = new TestFileProvider();
        var webViewManager = new TestWebViewManager(services, fileProvider);
        await webViewManager.AddRootComponentAsync(typeof(MyComponentWithInteractiveAutoChild), "#app", ParameterView.Empty);

        // Act - should not throw NotSupportedException
        webViewManager.ReceiveAttachPageMessage();

        // Assert
        Assert.Collection(webViewManager.SentIpcMessages,
            m => AssertHelpers.IsAttachWebRendererInteropMessage(m),
            m => AssertHelpers.IsAttachToDocumentMessage(m, 0, "#app"),
            m => AssertHelpers.IsRenderBatch(m));
    }

    [Fact]
    public async Task CanRenderComponentWithCustomRenderMode()
    {
        // Arrange
        var services = RegisterTestServices().AddTestBlazorWebView().BuildServiceProvider();
        var fileProvider = new TestFileProvider();
        var webViewManager = new TestWebViewManager(services, fileProvider);
        await webViewManager.AddRootComponentAsync(typeof(MyComponentWithCustomRenderModeChild), "#app", ParameterView.Empty);

        // Act - should not throw NotSupportedException even for unknown/custom render modes
        webViewManager.ReceiveAttachPageMessage();

        // Assert
        Assert.Collection(webViewManager.SentIpcMessages,
            m => AssertHelpers.IsAttachWebRendererInteropMessage(m),
            m => AssertHelpers.IsAttachToDocumentMessage(m, 0, "#app"),
            m => AssertHelpers.IsRenderBatch(m));
    }

    [Fact]
    public async Task DisposingWebViewManager_ReleasesCurrentPageContext()
    {
        await using var services = RegisterTestServices()
            .AddTestBlazorWebView()
            .BuildServiceProvider();

        await using var webViewManager = new TestWebViewManager(
            services,
            new TestFileProvider());

        await webViewManager.AddRootComponentAsync(
            typeof(MyComponent),
            "#app",
            ParameterView.Empty);

        webViewManager.ReceiveAttachPageMessage();

        Assert.NotNull(webViewManager.CurrentPageContext);

        var scopedService = Assert.Single(
            services.GetRequiredService<SingletonService>().Services);

        Assert.False(scopedService.Disposed);

        await webViewManager.DisposeAsync();

        Assert.True(scopedService.Disposed);
        Assert.Null(webViewManager.CurrentPageContext);
    }

    [Fact]
    public async Task DisposingWebViewManager_ReleasesCurrentPageContextWhenScopeDisposalThrows()
    {
        var expectedException = new InvalidOperationException("Scope disposal failed.");
        var scopedService = new ThrowingAsyncDisposableService(expectedException);
        await using var services = RegisterTestServices()
            .AddTestBlazorWebView()
            .AddScoped(_ => scopedService)
            .BuildServiceProvider();
        await using var webViewManager = new TestWebViewManager(services, new TestFileProvider());
        await webViewManager.AddRootComponentAsync(
            typeof(ComponentWithThrowingAsyncDisposableService),
            "#app",
            ParameterView.Empty);
        webViewManager.ReceiveAttachPageMessage();
        Assert.NotNull(webViewManager.CurrentPageContext);
        Assert.False(scopedService.Disposed);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => webViewManager.DisposeAsync().AsTask());

        Assert.Same(expectedException, exception);
        Assert.True(scopedService.Disposed);
        Assert.Null(webViewManager.CurrentPageContext);
    }

    [Fact]
    public async Task AttachingToNewPage_WhenScopeDisposalIsPending_RejectsHostDispatch()
    {
        var rendererException = new InvalidOperationException("Component disposal failed.");
        var disposalEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDisposal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scopedService = new GatedAsyncDisposableService(disposalEntered, releaseDisposal.Task);
        await using var services = RegisterTestServices()
            .AddTestBlazorWebView()
            .AddScoped(_ => scopedService)
            .BuildServiceProvider();
        await using var webViewManager = new TestWebViewManager(services, new TestFileProvider());
        await webViewManager.AddRootComponentAsync(
            typeof(ComponentWithGatedAsyncDisposableService), "#scoped", ParameterView.Empty);
        await webViewManager.AddRootComponentAsync(
            typeof(ComponentWithSynchronousThrowingDisposal), "#throwing",
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(ComponentWithSynchronousThrowingDisposal.DisposalException)] = rendererException,
            }));
        webViewManager.ReceiveAttachPageMessage();
        var context = webViewManager.CurrentPageContext;
        var attachment = webViewManager.Dispatcher.InvokeAsync(() =>
            webViewManager.AttachToPageAsync("http://example/", "http://example/reloaded"));

        try
        {
            await disposalEntered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.False(attachment.IsCompleted);
            Assert.False(scopedService.Disposed);
            Assert.Same(context, webViewManager.CurrentPageContext);
            var invoked = false;

            var dispatched = await webViewManager.TryDispatchAsync(_ => invoked = true);

            Assert.False(dispatched);
            Assert.False(invoked);
        }
        finally
        {
            releaseDisposal.TrySetResult();
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => attachment);
            Assert.Same(rendererException, exception);
        }

        Assert.True(scopedService.Disposed);
        Assert.Null(webViewManager.CurrentPageContext);
    }

    [Fact]
    public async Task AttachingToNewPage_WhenDisposalFails_DetachesDisposedPage()
    {
        var rendererException = new InvalidOperationException("Component disposal failed.");
        var scopeException = new InvalidOperationException("Scope disposal failed.");
        var scopedService = new ThrowingAsyncDisposableService(scopeException);
        await using var services = RegisterTestServices()
            .AddTestBlazorWebView()
            .AddScoped(_ => scopedService)
            .BuildServiceProvider();
        await using var webViewManager = new TestWebViewManager(services, new TestFileProvider());
        await webViewManager.AddRootComponentAsync(
            typeof(ComponentWithThrowingDisposal),
            "#app",
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(ComponentWithThrowingDisposal.DisposalException)] = rendererException,
            }));
        webViewManager.ReceiveAttachPageMessage();
        Assert.NotNull(webViewManager.CurrentPageContext);
        Assert.False(scopedService.Disposed);

        var exception = await Assert.ThrowsAsync<AggregateException>(() =>
            webViewManager.Dispatcher.InvokeAsync(() =>
                webViewManager.AttachToPageAsync("http://example/", "http://example/reloaded")));

        Assert.Collection(exception.InnerExceptions,
            error => Assert.Same(rendererException, error),
            error => Assert.Same(scopeException, error));
        Assert.True(scopedService.Disposed);

        var invoked = false;
        var dispatched = await webViewManager.TryDispatchAsync(_ => invoked = true);

        Assert.False(dispatched);
        Assert.False(invoked);
        Assert.Null(webViewManager.CurrentPageContext);
    }

    [Fact]
    public async Task DisposingWebViewManager_AggregatesRendererAndScopeDisposalExceptions()
    {
        var rendererException = new InvalidOperationException("Component disposal failed.");
        var scopeException = new InvalidOperationException("Scope disposal failed.");
        var scopedService = new ThrowingAsyncDisposableService(scopeException);
        await using var services = RegisterTestServices()
            .AddTestBlazorWebView()
            .AddScoped(_ => scopedService)
            .BuildServiceProvider();
        await using var webViewManager = new TestWebViewManager(services, new TestFileProvider());
        await webViewManager.AddRootComponentAsync(
            typeof(ComponentWithThrowingDisposal),
            "#app",
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(ComponentWithThrowingDisposal.DisposalException)] = rendererException,
            }));
        webViewManager.ReceiveAttachPageMessage();
        var context = webViewManager.CurrentPageContext;
        Assert.NotNull(context);
        Assert.False(scopedService.Disposed);

        try
        {
            var exception = await Assert.ThrowsAsync<AggregateException>(
                () => webViewManager.DisposeAsync().AsTask());

            Assert.True(scopedService.Disposed);
            Assert.Collection(exception.InnerExceptions,
                error => Assert.Same(rendererException, error),
                error => Assert.Same(scopeException, error));
            Assert.Null(webViewManager.CurrentPageContext);
        }
        finally
        {
            if (!scopedService.Disposed)
            {
                // Release the scope when running against the unfixed implementation.
                await Assert.ThrowsAsync<InvalidOperationException>(() => context.DisposeAsync().AsTask());
            }
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DisposingWebViewManager_WaitsForAsyncCleanupWhenSynchronousComponentDisposalThrows(
        bool throwingComponentFirst, bool scopeDisposalThrows)
    {
        var expectedException = new InvalidOperationException("Synchronous component disposal failed.");
        var scopeException = scopeDisposalThrows ? new InvalidOperationException("Scope disposal failed.") : null;
        await using var services = RegisterTestServices()
            .AddTestBlazorWebView()
            .AddScoped(_ => new ScopedServiceUsedDuringCleanup(scopeException))
            .BuildServiceProvider();
        await using var webViewManager = new TestWebViewManager(services, new TestFileProvider());
        var componentCaptured = new TaskCompletionSource<ComponentUsingScopedServiceDuringAsyncCleanup>();
        var throwingParameters = ParameterView.FromDictionary(new Dictionary<string, object>
        {
            [nameof(ComponentWithSynchronousThrowingDisposal.DisposalException)] = expectedException,
        });
        var cleanupParameters = ParameterView.FromDictionary(new Dictionary<string, object>
        {
            [nameof(ComponentUsingScopedServiceDuringAsyncCleanup.Capture)] =
                (Action<ComponentUsingScopedServiceDuringAsyncCleanup>)componentCaptured.SetResult,
        });

        if (throwingComponentFirst)
        {
            await webViewManager.AddRootComponentAsync(typeof(ComponentWithSynchronousThrowingDisposal), "#sync", throwingParameters);
            await webViewManager.AddRootComponentAsync(typeof(ComponentUsingScopedServiceDuringAsyncCleanup), "#async", cleanupParameters);
        }
        else
        {
            await webViewManager.AddRootComponentAsync(typeof(ComponentUsingScopedServiceDuringAsyncCleanup), "#async", cleanupParameters);
            await webViewManager.AddRootComponentAsync(typeof(ComponentWithSynchronousThrowingDisposal), "#sync", throwingParameters);
        }

        webViewManager.ReceiveAttachPageMessage();
        var component = await componentCaptured.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var scopedService = component.Service;
        Assert.NotNull(webViewManager.CurrentPageContext);
        Assert.False(scopedService.Disposed);
        var disposal = webViewManager.DisposeAsync().AsTask();

        try
        {
            await component.CleanupStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var managerCompletedBeforeGate = disposal.IsCompleted;
            var scopeDisposedBeforeGate = scopedService.Disposed;
            component.ReleaseCleanup.TrySetResult();
            await component.CleanupFinished.Task.WaitAsync(TimeSpan.FromSeconds(30));
            if (scopeDisposalThrows)
            {
                var exception = await Assert.ThrowsAsync<AggregateException>(
                    () => disposal.WaitAsync(TimeSpan.FromSeconds(30)));
                Assert.Collection(exception.InnerExceptions,
                    error => Assert.Same(expectedException, error),
                    error => Assert.Same(scopeException, error));
            }
            else
            {
                var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => disposal.WaitAsync(TimeSpan.FromSeconds(30)));
                Assert.Same(expectedException, exception);
            }

            Assert.False(scopeDisposedBeforeGate);
            Assert.False(managerCompletedBeforeGate);
            Assert.Null(component.ServiceUseException);
            Assert.True(scopedService.Used);
            Assert.True(scopedService.CleanupCompletedBeforeDisposal);
            Assert.True(scopedService.Disposed);
            Assert.Null(webViewManager.CurrentPageContext);
        }
        finally
        {
            component.ReleaseCleanup.TrySetResult();
            // Observe cleanup and the faulted disposal task without replacing the primary assertion failure.
            _ = await Record.ExceptionAsync(() => component.CleanupFinished.Task.WaitAsync(TimeSpan.FromSeconds(30)));
            _ = await Record.ExceptionAsync(() => disposal.WaitAsync(TimeSpan.FromSeconds(30)));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisposingWebViewManager_IgnoresLateRenderAcknowledgement(bool queuedBeforeDisposal)
    {
        await using var services = RegisterTestServices()
            .AddTestBlazorWebView()
            .BuildServiceProvider();
        await using var webViewManager = new TestWebViewManager(services, new TestFileProvider());
        await webViewManager.AddRootComponentAsync(typeof(MyComponent), "#app", ParameterView.Empty);
        webViewManager.ReceiveAttachPageMessage();
        AssertHelpers.IsRenderBatch(webViewManager.SentIpcMessages.Last());
        var messageCount = webViewManager.SentIpcMessages.Count;

        if (queuedBeforeDisposal)
        {
            await webViewManager.Dispatcher.InvokeAsync(() =>
            {
                // Queue the message behind this work item, then dispose before it can run.
                var messageQueued = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        Assert.False(webViewManager.Dispatcher.CheckAccess());
                        webViewManager.ReceiveIpcMessage(IpcCommon.IncomingMessageType.OnRenderCompleted, 1, null);
                        messageQueued.SetResult();
                    }
                    catch (Exception exception)
                    {
                        messageQueued.SetException(exception);
                    }
                });
                messageQueued.Task.GetAwaiter().GetResult();
                var disposal = webViewManager.DisposeAsync();
                Assert.True(disposal.IsCompletedSuccessfully);
                disposal.GetAwaiter().GetResult();
            });
        }
        else
        {
            await webViewManager.DisposeAsync();
            webViewManager.ReceiveIpcMessage(IpcCommon.IncomingMessageType.OnRenderCompleted, 1, null);
        }

        await Task.Run(() => webViewManager.Dispatcher.InvokeAsync(() => { }));

        Assert.Null(webViewManager.CurrentPageContext);
        Assert.Equal(messageCount, webViewManager.SentIpcMessages.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisposingWebViewManager_CompletesPendingJSInvocationBeforeDisposingScope(bool queuedBeforeDisposal)
    {
        await using var services = RegisterTestServices().AddTestBlazorWebView().BuildServiceProvider();
        await using var webViewManager = new TestWebViewManager(services, new TestFileProvider());
        var componentCaptured = new TaskCompletionSource<ComponentAwaitingJSInvocationOnDisposal>();
        await webViewManager.AddRootComponentAsync(
            typeof(ComponentAwaitingJSInvocationOnDisposal),
            "#app",
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(ComponentAwaitingJSInvocationOnDisposal.Capture)] =
                    (Action<ComponentAwaitingJSInvocationOnDisposal>)componentCaptured.SetResult,
            }));
        webViewManager.ReceiveAttachPageMessage();
        var component = await componentCaptured.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var context = webViewManager.CurrentPageContext;
        Assert.NotNull(context);
        var scopedService = Assert.Single(services.GetRequiredService<SingletonService>().Services);
        await webViewManager.Dispatcher.InvokeAsync(() =>
        {
            component.PendingInvocation = context.JSRuntime.InvokeAsync<string>("pendingCall").AsTask();
        });
        var invocation = component.PendingInvocation;
        Assert.True(IpcCommon.TryDeserializeOutgoing(
            webViewManager.SentIpcMessages.Last(), out var messageType, out var args));
        Assert.Equal(IpcCommon.OutgoingMessageType.BeginInvokeJS, messageType);
        var invocationId = args[0].GetInt64();
        Task disposal = Task.CompletedTask;

        try
        {
            if (queuedBeforeDisposal)
            {
                await webViewManager.Dispatcher.InvokeAsync(() =>
                {
                    // Queue the reply behind this work item, then start disposal before it can run.
                    var messageQueued = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try
                        {
                            Assert.False(webViewManager.Dispatcher.CheckAccess());
                            webViewManager.ReceiveIpcMessage(
                                IpcCommon.IncomingMessageType.EndInvokeJS,
                                invocationId, true, $"[{invocationId},true,\"completed\"]");
                            messageQueued.SetResult();
                        }
                        catch (Exception exception)
                        {
                            messageQueued.SetException(exception);
                        }
                    });
                    messageQueued.Task.GetAwaiter().GetResult();
                    Assert.False(invocation.IsCompleted);
                    disposal = webViewManager.DisposeAsync().AsTask();
                    Assert.True(component.DisposalStarted);
                    Assert.False(disposal.IsCompleted);
                    Assert.False(scopedService.Disposed);
                });
            }
            else
            {
                disposal = webViewManager.DisposeAsync().AsTask();
                Assert.True(component.DisposalStarted);
                Assert.False(disposal.IsCompleted);
                Assert.False(scopedService.Disposed);
                webViewManager.ReceiveIpcMessage(
                    IpcCommon.IncomingMessageType.EndInvokeJS,
                    invocationId, true, $"[{invocationId},true,\"completed\"]");
            }

            await Task.Run(() => webViewManager.Dispatcher.InvokeAsync(() => { }));

            Assert.True(invocation.IsCompletedSuccessfully);
            await disposal.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal("completed", component.Result);
            Assert.True(scopedService.Disposed);
            Assert.Null(webViewManager.CurrentPageContext);
        }
        finally
        {
            if (!invocation.IsCompleted)
            {
                await webViewManager.Dispatcher.InvokeAsync(() =>
                    Microsoft.JSInterop.Infrastructure.DotNetDispatcher.EndInvokeJS(
                        context.JSRuntime, $"[{invocationId},true,\"cleanup\"]"));
            }

            await disposal.WaitAsync(TimeSpan.FromSeconds(30));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReceivingDotNetInvocation_RespectsDisposal(bool duringDisposal, bool expectsResponse)
    {
        var disposalEntered = new TaskCompletionSource();
        var releaseDisposal = new TaskCompletionSource();
        var scopedService = new GatedAsyncDisposableService(disposalEntered, releaseDisposal.Task);
        await using var services = RegisterTestServices()
            .AddTestBlazorWebView()
            .AddScoped(_ => scopedService)
            .BuildServiceProvider();
        await using var webViewManager = new TestWebViewManager(services, new TestFileProvider());
        await webViewManager.AddRootComponentAsync(typeof(ComponentWithGatedAsyncDisposableService), "#app", ParameterView.Empty);
        webViewManager.ReceiveAttachPageMessage();
        var context = webViewManager.CurrentPageContext;
        var target = new DotNetInvocationTarget();
        using var reference = DotNetObjectReference.Create(target);
        var serializedReference = JsonSerializer.SerializeToElement(reference, context.JSRuntime.ReadJsonSerializerOptions());
        var objectId = serializedReference.GetProperty("__dotNetObject").GetInt64();
        var disposal = duringDisposal ? webViewManager.DisposeAsync().AsTask() : Task.CompletedTask;

        try
        {
            if (duringDisposal)
            {
                Assert.True(disposalEntered.Task.IsCompletedSuccessfully);
                Assert.False(disposal.IsCompleted);
            }

            var messageCount = webViewManager.SentIpcMessages.Count;
            var callId = expectsResponse ? "callback-1" : null;
            webViewManager.ReceiveIpcMessage(IpcCommon.IncomingMessageType.BeginInvokeDotNet,
                callId, null, nameof(DotNetInvocationTarget.Invoke), objectId, "[]");
            await Task.Run(() => webViewManager.Dispatcher.InvokeAsync(() => { }));

            Assert.Equal(!duringDisposal, target.Invoked);
            var replies = webViewManager.SentIpcMessages.Skip(messageCount);
            if (expectsResponse)
            {
                Assert.True(IpcCommon.TryDeserializeOutgoing(Assert.Single(replies), out var messageType, out var args));
                Assert.Equal(IpcCommon.OutgoingMessageType.EndInvokeDotNet, messageType);
                Assert.Equal(callId, args[0].GetString());
                Assert.Equal(!duringDisposal, args[1].GetBoolean());
                Assert.Equal(duringDisposal
                    ? "Cannot invoke .NET methods while the WebView is being disposed."
                    : "\"callback result\"", args[2].GetString());
            }
            else
            {
                Assert.Empty(replies);
            }
        }
        finally
        {
            releaseDisposal.TrySetResult();
            if (!duringDisposal)
            {
                disposal = webViewManager.DisposeAsync().AsTask();
            }

            await disposal.WaitAsync(TimeSpan.FromSeconds(30));
        }

        Assert.True(scopedService.Disposed);
        Assert.Null(webViewManager.CurrentPageContext);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisposingWebViewManager_RejectedCallbackSettlesPendingJSInvocation(bool handlesRejection)
    {
        await using var services = RegisterTestServices().AddTestBlazorWebView().BuildServiceProvider();
        await using var webViewManager = new TestWebViewManager(services, new TestFileProvider());
        var componentCaptured = new TaskCompletionSource<ComponentAwaitingJSInvocationOnDisposal>();
        await webViewManager.AddRootComponentAsync(
            typeof(ComponentAwaitingJSInvocationOnDisposal), "#app",
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(ComponentAwaitingJSInvocationOnDisposal.Capture)] =
                    (Action<ComponentAwaitingJSInvocationOnDisposal>)componentCaptured.SetResult,
            }));
        webViewManager.ReceiveAttachPageMessage();
        var component = await componentCaptured.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var context = webViewManager.CurrentPageContext;
        var scopedService = Assert.Single(services.GetRequiredService<SingletonService>().Services);
        var target = new DotNetInvocationTarget();
        using var reference = DotNetObjectReference.Create(target);
        var serializedReference = JsonSerializer.SerializeToElement(reference, context.JSRuntime.ReadJsonSerializerOptions());
        var objectId = serializedReference.GetProperty("__dotNetObject").GetInt64();
        await webViewManager.Dispatcher.InvokeAsync(() =>
        {
            component.PendingInvocation = context.JSRuntime.InvokeAsync<string>("pendingCall").AsTask();
        });
        var invocation = component.PendingInvocation;
        Assert.True(IpcCommon.TryDeserializeOutgoing(webViewManager.SentIpcMessages.Last(), out var messageType, out var args));
        Assert.Equal(IpcCommon.OutgoingMessageType.BeginInvokeJS, messageType);
        var invocationId = args[0].GetInt64();
        var disposal = webViewManager.DisposeAsync().AsTask();

        try
        {
            Assert.True(component.DisposalStarted);
            Assert.False(disposal.IsCompleted);
            Assert.False(scopedService.Disposed);
            var messageCount = webViewManager.SentIpcMessages.Count;
            webViewManager.ReceiveIpcMessage(IpcCommon.IncomingMessageType.BeginInvokeDotNet,
                "callback-1", null, nameof(DotNetInvocationTarget.Invoke), objectId, "[]");
            await Task.Run(() => webViewManager.Dispatcher.InvokeAsync(() => { }));

            Assert.False(target.Invoked);
            Assert.True(IpcCommon.TryDeserializeOutgoing(
                Assert.Single(webViewManager.SentIpcMessages.Skip(messageCount)), out messageType, out args));
            Assert.Equal(IpcCommon.OutgoingMessageType.EndInvokeDotNet, messageType);
            Assert.Equal("callback-1", args[0].GetString());
            Assert.False(args[1].GetBoolean());
            var errorMessage = args[2].GetString();
            Assert.Equal("Cannot invoke .NET methods while the WebView is being disposed.", errorMessage);
            // The outer JS invocation can handle the rejected callback or propagate its failure.
            var result = handlesRejection ? "handled" : errorMessage;
            webViewManager.ReceiveIpcMessage(IpcCommon.IncomingMessageType.EndInvokeJS,
                invocationId, handlesRejection, JsonSerializer.Serialize(new object[] { invocationId, handlesRejection, result }));

            if (handlesRejection)
            {
                await disposal.WaitAsync(TimeSpan.FromSeconds(30));
                Assert.Equal("handled", component.Result);
                Assert.True(scopedService.Disposed);
            }
            else
            {
                var exception = await Assert.ThrowsAsync<JSException>(() => disposal.WaitAsync(TimeSpan.FromSeconds(30)));
                var invocationException = await Assert.ThrowsAsync<JSException>(() => invocation);
                Assert.Same(invocationException, exception);
                Assert.Equal(errorMessage, exception.Message);
                Assert.True(scopedService.Disposed);
                Assert.True(IpcCommon.TryDeserializeOutgoing(webViewManager.SentIpcMessages.Last(), out messageType, out args));
                Assert.Equal(IpcCommon.OutgoingMessageType.NotifyUnhandledException, messageType);
                Assert.Equal(errorMessage, args[0].GetString());
            }

            Assert.Null(webViewManager.CurrentPageContext);
        }
        finally
        {
            if (!invocation.IsCompleted)
            {
                await webViewManager.Dispatcher.InvokeAsync(() =>
                    Microsoft.JSInterop.Infrastructure.DotNetDispatcher.EndInvokeJS(
                        context.JSRuntime, $"[{invocationId},true,\"cleanup\"]"));
            }

            try
            {
                await disposal.WaitAsync(TimeSpan.FromSeconds(30));
            }
            catch (JSException) when (!handlesRejection)
            {
            }

            if (!scopedService.Disposed)
            {
                // Release the scope when running against the unfixed implementation.
                await context.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task DisposedWebViewManager_IgnoresDotNetInvocation()
    {
        await using var services = RegisterTestServices().AddTestBlazorWebView().BuildServiceProvider();
        await using var webViewManager = new TestWebViewManager(services, new TestFileProvider());
        webViewManager.ReceiveAttachPageMessage();
        await webViewManager.DisposeAsync();
        var messageCount = webViewManager.SentIpcMessages.Count;

        webViewManager.ReceiveIpcMessage(IpcCommon.IncomingMessageType.BeginInvokeDotNet,
            "callback-1", null, nameof(DotNetInvocationTarget.Invoke), 1L, "[]");
        await Task.Run(() => webViewManager.Dispatcher.InvokeAsync(() => { }));

        Assert.Null(webViewManager.CurrentPageContext);
        Assert.Equal(messageCount, webViewManager.SentIpcMessages.Count);
    }

    private sealed class DotNetInvocationTarget
    {
        public bool Invoked { get; private set; }

        [JSInvokable]
        public string Invoke()
        {
            Invoked = true;
            return "callback result";
        }
    }

    private sealed class ComponentAwaitingJSInvocationOnDisposal : ComponentBase, IAsyncDisposable
    {
        [Inject]
        public ScopedService Service { get; set; }

        [Parameter]
        public Action<ComponentAwaitingJSInvocationOnDisposal> Capture { get; set; }

        public Task<string> PendingInvocation { get; set; }
        public bool DisposalStarted { get; private set; }
        public string Result { get; private set; }

        protected override void OnInitialized() => Capture(this);

        public async ValueTask DisposeAsync()
        {
            DisposalStarted = true;
            Result = await PendingInvocation;
        }
    }

    [Fact]
    public async Task ActiveWebViewManager_ProcessesRenderAcknowledgement()
    {
        await using var services = RegisterTestServices()
            .AddTestBlazorWebView()
            .BuildServiceProvider();
        await using var webViewManager = new TestWebViewManager(services, new TestFileProvider());
        var afterRender = new TaskCompletionSource();
        await webViewManager.AddRootComponentAsync(
            typeof(ComponentWithAfterRenderCallback),
            "#app",
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(ComponentWithAfterRenderCallback.AfterRender)] = (Action)afterRender.SetResult,
            }));
        webViewManager.ReceiveAttachPageMessage();
        AssertHelpers.IsRenderBatch(webViewManager.SentIpcMessages.Last());
        Assert.False(afterRender.Task.IsCompleted);
        var messageCount = webViewManager.SentIpcMessages.Count;

        webViewManager.ReceiveIpcMessage(IpcCommon.IncomingMessageType.OnRenderCompleted, 1, null);
        await afterRender.Task.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.NotNull(webViewManager.CurrentPageContext);
        Assert.Equal(messageCount, webViewManager.SentIpcMessages.Count);
    }

    private sealed class ComponentWithAfterRenderCallback : ComponentBase
    {
        [Parameter]
        public Action AfterRender { get; set; }

        protected override void OnAfterRender(bool firstRender)
        {
            AfterRender();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisposingWebViewManager_DoesNotAttachAnotherPage(bool attachmentStartedFirst)
    {
        var disposalEntered = new TaskCompletionSource();
        var releaseDisposal = new TaskCompletionSource();
        var createdServices = new List<GatedAsyncDisposableService>();
        await using var services = RegisterTestServices()
            .AddTestBlazorWebView()
            .AddScoped(_ =>
            {
                var service = new GatedAsyncDisposableService(disposalEntered, releaseDisposal.Task);
                createdServices.Add(service);
                return service;
            })
            .BuildServiceProvider();
        await using var webViewManager = new TestWebViewManager(services, new TestFileProvider());
        await webViewManager.AddRootComponentAsync(
            typeof(ComponentWithGatedAsyncDisposableService),
            "#app",
            ParameterView.Empty);
        webViewManager.ReceiveAttachPageMessage();
        var originalContext = webViewManager.CurrentPageContext;
        Assert.NotNull(originalContext);
        Assert.Single(createdServices);

        Task attachmentTask = Task.CompletedTask;
        Task disposalTask = Task.CompletedTask;
        try
        {
            if (attachmentStartedFirst)
            {
                attachmentTask = originalContext.Renderer.Dispatcher.InvokeAsync(
                    () => webViewManager.AttachToPageAsync("http://example/", "http://example/reloaded"));
            }
            else
            {
                disposalTask = webViewManager.DisposeAsync().AsTask();
            }

            Assert.True(disposalEntered.Task.IsCompletedSuccessfully);

            if (attachmentStartedFirst)
            {
                disposalTask = webViewManager.DisposeAsync().AsTask();
            }
            else
            {
                // Use the same incoming IPC path as a browser reload.
                webViewManager.ReceiveAttachPageMessage();
            }
        }
        finally
        {
            releaseDisposal.TrySetResult();
            await attachmentTask;
            await disposalTask;
        }

        Assert.Single(createdServices);
        Assert.True(createdServices[0].Disposed);
        Assert.Null(webViewManager.CurrentPageContext);
    }

    private sealed class ComponentWithGatedAsyncDisposableService : ComponentBase
    {
        [Inject]
        public GatedAsyncDisposableService Service { get; set; }
    }

    private sealed class GatedAsyncDisposableService(
        TaskCompletionSource disposalEntered,
        Task releaseDisposal) : IAsyncDisposable
    {
        public bool Disposed { get; private set; }

        public async ValueTask DisposeAsync()
        {
            disposalEntered.TrySetResult();
            await releaseDisposal;
            Disposed = true;
        }
    }

    private sealed class ComponentWithSynchronousThrowingDisposal : ComponentBase, IDisposable
    {
        [Parameter]
        public Exception DisposalException { get; set; }

        public void Dispose() => throw DisposalException;
    }

    private sealed class ScopedServiceUsedDuringCleanup(Exception disposalException) : IDisposable
    {
        public bool Disposed { get; private set; }
        public bool Used { get; private set; }
        public bool CleanupCompleted { get; set; }
        public bool CleanupCompletedBeforeDisposal { get; private set; }

        public void Use()
        {
            ObjectDisposedException.ThrowIf(Disposed, this);
            Used = true;
        }

        public void Dispose()
        {
            CleanupCompletedBeforeDisposal = CleanupCompleted;
            Disposed = true;
            if (disposalException is not null)
            {
                throw disposalException;
            }
        }
    }

    private sealed class ComponentUsingScopedServiceDuringAsyncCleanup : ComponentBase, IAsyncDisposable
    {
        [Inject]
        public ScopedServiceUsedDuringCleanup Service { get; set; }

        [Parameter]
        public Action<ComponentUsingScopedServiceDuringAsyncCleanup> Capture { get; set; }

        public TaskCompletionSource CleanupStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseCleanup { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CleanupFinished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ObjectDisposedException ServiceUseException { get; private set; }

        protected override void OnInitialized() => Capture(this);

        public async ValueTask DisposeAsync()
        {
            CleanupStarted.TrySetResult();
            await ReleaseCleanup.Task;
            try
            {
                Service.Use();
            }
            catch (ObjectDisposedException exception)
            {
                ServiceUseException = exception;
            }
            finally
            {
                Service.CleanupCompleted = true;
                CleanupFinished.TrySetResult();
            }
        }
    }

    private sealed class ComponentWithThrowingDisposal : ComponentBase, IAsyncDisposable
    {
        [Inject]
        public ThrowingAsyncDisposableService Service { get; set; }

        [Parameter]
        public Exception DisposalException { get; set; }

        public ValueTask DisposeAsync() => ValueTask.FromException(DisposalException);
    }

    private sealed class ComponentWithThrowingAsyncDisposableService : ComponentBase
    {
        [Inject]
        public ThrowingAsyncDisposableService Service { get; set; }
    }

    private sealed class ThrowingAsyncDisposableService(InvalidOperationException exception) : IAsyncDisposable
    {
        public bool Disposed { get; private set; }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.FromException(exception);
        }
    }

    private static IServiceCollection RegisterTestServices()
    {
        return new ServiceCollection().AddSingleton<SingletonService>().AddScoped<ScopedService>();
    }

    private class MyComponent : IComponent
    {
        private RenderHandle _handle;

        public void Attach(RenderHandle renderHandle)
        {
            _handle = renderHandle;
        }

        [Inject] public ScopedService MyScopedService { get; set; }

        public Task SetParametersAsync(ParameterView parameters)
        {
            _handle.Render(builder =>
            {
                builder.OpenElement(0, "p");
                builder.AddContent(1, "Hello world!");
                builder.CloseElement();
            });

            return Task.CompletedTask;
        }
    }

    private class MyComponentUsingScopedAsyncDisposableService : IComponent
    {
        private RenderHandle _handle;

        public void Attach(RenderHandle renderHandle)
        {
            _handle = renderHandle;
        }

        [Inject] public AsyncDisposableService MyAsyncDisposableService { get; set; }

        public Task SetParametersAsync(ParameterView parameters)
        {
            _handle.Render(builder =>
            {
                builder.OpenElement(0, "p");
                builder.AddContent(1, "Hello world!");
                builder.CloseElement();
            });

            return Task.CompletedTask;
        }
    }

    private class SingletonService
    {
        public List<ScopedService> Services { get; } = new();

        public void Add(ScopedService service)
        {
            Services.Add(service);
        }
    }

    private class ScopedService : IDisposable
    {
        public ScopedService(SingletonService singleton)
        {
            singleton.Add(this);
        }

        public bool Disposed { get; private set; }

        public void Dispose()
        {
            Disposed = true;
        }
    }

    public class AsyncDisposableService : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    // Components with render modes for testing ResolveComponentForRenderMode

    private class ChildComponent : IComponent
    {
        private RenderHandle _handle;

        public void Attach(RenderHandle renderHandle) => _handle = renderHandle;

        public Task SetParametersAsync(ParameterView parameters)
        {
            _handle.Render(builder =>
            {
                builder.AddContent(0, "Child content");
            });

            return Task.CompletedTask;
        }
    }

    private class MyComponentWithInteractiveServerChild : IComponent
    {
        private RenderHandle _handle;

        public void Attach(RenderHandle renderHandle) => _handle = renderHandle;

        public Task SetParametersAsync(ParameterView parameters)
        {
            _handle.Render(builder =>
            {
                builder.OpenComponent<ChildComponent>(0);
                builder.AddComponentRenderMode(RenderMode.InteractiveServer);
                builder.CloseComponent();
            });

            return Task.CompletedTask;
        }
    }

    private class MyComponentWithInteractiveWebAssemblyChild : IComponent
    {
        private RenderHandle _handle;

        public void Attach(RenderHandle renderHandle) => _handle = renderHandle;

        public Task SetParametersAsync(ParameterView parameters)
        {
            _handle.Render(builder =>
            {
                builder.OpenComponent<ChildComponent>(0);
                builder.AddComponentRenderMode(RenderMode.InteractiveWebAssembly);
                builder.CloseComponent();
            });

            return Task.CompletedTask;
        }
    }

    private class MyComponentWithInteractiveAutoChild : IComponent
    {
        private RenderHandle _handle;

        public void Attach(RenderHandle renderHandle) => _handle = renderHandle;

        public Task SetParametersAsync(ParameterView parameters)
        {
            _handle.Render(builder =>
            {
                builder.OpenComponent<ChildComponent>(0);
                builder.AddComponentRenderMode(RenderMode.InteractiveAuto);
                builder.CloseComponent();
            });

            return Task.CompletedTask;
        }
    }

    private class MyComponentWithCustomRenderModeChild : IComponent
    {
        private RenderHandle _handle;

        public void Attach(RenderHandle renderHandle) => _handle = renderHandle;

        public Task SetParametersAsync(ParameterView parameters)
        {
            _handle.Render(builder =>
            {
                builder.OpenComponent<ChildComponent>(0);
                builder.AddComponentRenderMode(new CustomRenderMode());
                builder.CloseComponent();
            });

            return Task.CompletedTask;
        }
    }

    private class CustomRenderMode : IComponentRenderMode { }
}
