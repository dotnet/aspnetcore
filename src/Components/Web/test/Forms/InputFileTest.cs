// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Test.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Moq;

namespace Microsoft.AspNetCore.Components.Forms;

public class InputFileTest
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task NotifyChange_DispatchesExceptionsToRenderer(bool asynchronous, bool cancellationException)
    {
        using var renderer = new TestRenderer { ShouldHandleExceptions = true };
        var exception = cancellationException ? new OperationCanceledException("Callback failed") : new Exception("Callback failed");
        var completion = new TaskCompletionSource();
        var inputFile = new InputFile
        {
            OnChange = EventCallback.Factory.Create<InputFileChangeEventArgs>(new object(), _ =>
            {
                if (!asynchronous)
                {
                    throw exception;
                }

                return completion.Task;
            }),
        };
        renderer.AssignRootComponentId(inputFile);

        var notification = renderer.Dispatcher.InvokeAsync(() => ((IInputFileJsCallbacks)inputFile).NotifyChange([]));
        if (asynchronous)
        {
            Assert.False(notification.IsCompleted);
            completion.SetException(exception);
        }

        await notification;

        Assert.Same(exception, Assert.Single(renderer.HandledExceptions));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NotifyChange_DispatchesFaultedCancellationFromComponentReceiver(bool asynchronous)
    {
        using var services = new ServiceCollection()
            .AddSingleton(Mock.Of<IJSRuntime>())
            .BuildServiceProvider();
        using var renderer = new TestRenderer(services) { ShouldHandleExceptions = true };
        var boundary = new RecordingErrorBoundary();
        var componentId = renderer.AssignRootComponentId(boundary);
        var exception = new OperationCanceledException("Upload failed");
        var completion = new TaskCompletionSource();
        var callbackTask = asynchronous ? completion.Task : Task.FromException(exception);
        var callback = EventCallback.Factory.Create<InputFileChangeEventArgs>(boundary, _ => callbackTask);
        RenderFragment childContent = builder =>
        {
            builder.OpenComponent<InputFile>(0);
            builder.AddComponentParameter(1, nameof(InputFile.OnChange), callback);
            builder.CloseComponent();
        };
        await renderer.RenderRootComponentAsync(componentId, ParameterView.FromDictionary(new Dictionary<string, object>
        {
            [nameof(ErrorBoundaryBase.ChildContent)] = childContent,
        }));
        var inputFile = (IInputFileJsCallbacks)Assert.Single(renderer.Batches.Single().GetComponentFrames<InputFile>()).Component;

        var notification = renderer.Dispatcher.InvokeAsync(() => inputFile.NotifyChange([]));
        if (asynchronous)
        {
            Assert.False(notification.IsCompleted);
            completion.SetException(exception);
        }
        await notification;

        Assert.Same(exception, boundary.ReceivedException);
        Assert.Empty(renderer.HandledExceptions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NotifyChange_IgnoresCanceledTasks(bool asynchronous)
    {
        using var renderer = new TestRenderer { ShouldHandleExceptions = true };
        var completion = new TaskCompletionSource();
        var inputFile = new InputFile
        {
            OnChange = EventCallback.Factory.Create<InputFileChangeEventArgs>(new object(), _ =>
                asynchronous ? completion.Task : Task.FromCanceled(new CancellationToken(canceled: true))),
        };
        var componentId = renderer.AssignRootComponentId(inputFile);

        var notification = renderer.Dispatcher.InvokeAsync(() => ((IInputFileJsCallbacks)inputFile).NotifyChange([]));
        if (asynchronous)
        {
            Assert.False(notification.IsCompleted);
            await renderer.Dispatcher.InvokeAsync(() => renderer.RemoveRootComponent(componentId));
            completion.SetCanceled();
        }

        await notification;

        Assert.Empty(renderer.HandledExceptions);
    }

    [Fact]
    public async Task NotifyChange_PreservesFilesAndAwaitsCallback()
    {
        using var renderer = new TestRenderer();
        var completion = new TaskCompletionSource();
        InputFileChangeEventArgs receivedArgs = null;
        var inputFile = new InputFile
        {
            OnChange = EventCallback.Factory.Create<InputFileChangeEventArgs>(new object(), args =>
            {
                receivedArgs = args;
                return completion.Task;
            }),
        };
        renderer.AssignRootComponentId(inputFile);
        BrowserFile[] files = [new() { Name = "first.txt" }, new() { Name = "second.txt" }];

        var notification = renderer.Dispatcher.InvokeAsync(() => ((IInputFileJsCallbacks)inputFile).NotifyChange(files));
        Assert.False(notification.IsCompleted);
        completion.SetResult();

        await notification;

        Assert.Equal(files, receivedArgs.GetMultipleFiles());
        Assert.All(files, file => Assert.Same(inputFile, file.Owner));
        Assert.Empty(renderer.HandledExceptions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NotifyChange_DispatchesOriginalExceptionAfterDisposal(bool asynchronous)
    {
        using var renderer = new TestRenderer { ShouldHandleExceptions = true };
        var exception = new InvalidOperationException("Callback failed after disposal");
        var completion = new TaskCompletionSource();
        var componentId = -1;
        var inputFile = new InputFile
        {
            OnChange = EventCallback.Factory.Create<InputFileChangeEventArgs>(new object(), _ =>
            {
                if (!asynchronous)
                {
                    renderer.RemoveRootComponent(componentId);
                    throw exception;
                }

                return completion.Task;
            }),
        };
        componentId = renderer.AssignRootComponentId(inputFile);

        var notification = renderer.Dispatcher.InvokeAsync(() => ((IInputFileJsCallbacks)inputFile).NotifyChange([]));
        if (asynchronous)
        {
            Assert.False(notification.IsCompleted);
            await renderer.Dispatcher.InvokeAsync(() => renderer.RemoveRootComponent(componentId));
            completion.SetException(exception);
        }
        await notification;

        Assert.Same(exception, Assert.Single(renderer.HandledExceptions));
    }

    [Fact]
    public async Task NotifyChange_DispatchesOriginalExceptionToClosestErrorBoundaryAfterHierarchyDisposal()
    {
        using var services = new ServiceCollection()
            .AddSingleton(Mock.Of<IJSRuntime>())
            .BuildServiceProvider();
        using var renderer = new TestRenderer(services) { ShouldHandleExceptions = true };
        var exception = new InvalidOperationException("Callback failed after boundary disposal");
        var completion = new TaskCompletionSource();
        var outerBoundary = new RecordingErrorBoundary();
        var rootComponentId = renderer.AssignRootComponentId(outerBoundary);
        RenderFragment inputContent = builder =>
        {
            builder.OpenComponent<InputFile>(0);
            builder.AddComponentParameter(1, nameof(InputFile.OnChange),
                EventCallback.Factory.Create<InputFileChangeEventArgs>(new object(), _ => completion.Task));
            builder.CloseComponent();
        };
        RenderFragment outerContent = builder =>
        {
            builder.OpenComponent<RecordingErrorBoundary>(0);
            builder.AddComponentParameter(1, nameof(ErrorBoundaryBase.ChildContent), inputContent);
            builder.CloseComponent();
        };
        await renderer.RenderRootComponentAsync(rootComponentId, ParameterView.FromDictionary(new Dictionary<string, object>
        {
            [nameof(ErrorBoundaryBase.ChildContent)] = outerContent,
        }));
        var initialBatch = Assert.Single(renderer.Batches);
        var innerBoundaryFrame = Assert.Single(initialBatch.GetComponentFrames<RecordingErrorBoundary>());
        var inputFileFrame = Assert.Single(initialBatch.GetComponentFrames<InputFile>());
        var innerBoundary = (RecordingErrorBoundary)innerBoundaryFrame.Component;
        var inputFile = (IInputFileJsCallbacks)inputFileFrame.Component;

        var notification = renderer.Dispatcher.InvokeAsync(() => inputFile.NotifyChange([]));
        Assert.False(notification.IsCompleted);
        await renderer.Dispatcher.InvokeAsync(() => renderer.RemoveRootComponent(rootComponentId));
        var disposedComponentIds = renderer.Batches.Last().DisposedComponentIDs;
        Assert.Contains(rootComponentId, disposedComponentIds);
        Assert.Contains(innerBoundaryFrame.ComponentId, disposedComponentIds);
        Assert.Contains(inputFileFrame.ComponentId, disposedComponentIds);
        completion.SetException(exception);
        await notification;

        Assert.Same(exception, innerBoundary.ReceivedException);
        Assert.Null(outerBoundary.ReceivedException);
        Assert.Empty(renderer.HandledExceptions);
    }

    [Fact]
    public void DerivedClass_CanOverrideDisposeMethod()
    {
        // Arrange
        var disposed = false;
        var derivedInputFile = new DerivedInputFile(() => disposed = true);

        // Act
        ((IDisposable)derivedInputFile).Dispose();

        // Assert
        Assert.True(disposed, "Derived class Dispose(bool) method should be called");
    }

    private sealed class RecordingErrorBoundary : ErrorBoundaryBase
    {
        public Exception ReceivedException { get; private set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
            => builder.AddContent(0, ChildContent);

        protected override Task OnErrorAsync(Exception exception)
        {
            ReceivedException = exception;
            return Task.CompletedTask;
        }
    }

    private class DerivedInputFile : InputFile
    {
        private readonly Action _onDispose;

        public DerivedInputFile(Action onDispose)
        {
            _onDispose = onDispose;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _onDispose();
            }
            base.Dispose(disposing);
        }
    }
}
