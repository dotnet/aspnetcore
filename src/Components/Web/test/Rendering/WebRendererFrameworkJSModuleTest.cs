// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System.Text.Json;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web.Infrastructure;
using Microsoft.AspNetCore.Components.Web.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Microsoft.JSInterop.Infrastructure;
using Moq;

namespace Microsoft.AspNetCore.Components.Web;

public class WebRendererFrameworkJSModuleTest
{
    [Fact]
    public async Task HeadOutletRootsShareAModuleOnlyWithinTheirRenderer()
    {
        var runtime = new Mock<IJSRuntime>();
        runtime.As<IInternalWebJSInProcessRuntime>();
        var inProcessRuntime = runtime.As<IJSInProcessRuntime>();
        var firstModule = new Mock<IJSInProcessObjectReference>();
        var secondModule = new Mock<IJSInProcessObjectReference>();
        inProcessRuntime.SetupSequence(runtime => runtime.GetValue<IJSInProcessObjectReference>("Blazor._internal.PageTitle"))
            .Returns(firstModule.Object)
            .Returns(secondModule.Object);
        using var serializerRuntime = new SerializerRuntime();
        using var services = new ServiceCollection().AddSingleton(runtime.Object).BuildServiceProvider();
        await using var firstRenderer = new TestWebRenderer(services, serializerRuntime.Options);
        await using var secondRenderer = new TestWebRenderer(services, serializerRuntime.Options);

        await firstRenderer.Dispatcher.InvokeAsync(async () =>
        {
            var firstRoot = firstRenderer.AddRootComponent(typeof(HeadOutlet), "head");
            inProcessRuntime.Verify(runtime => runtime.GetValue<IJSInProcessObjectReference>("Blazor._internal.PageTitle"), Times.Never);
            await firstRenderer.RenderRootAsync(firstRoot);
            firstRenderer.RemoveRoot(firstRoot);

            var replacementRoot = firstRenderer.AddRootComponent(typeof(HeadOutlet), "head");
            await firstRenderer.RenderRootAsync(replacementRoot);
        });

        inProcessRuntime.Verify(runtime => runtime.GetValue<IJSInProcessObjectReference>("Blazor._internal.PageTitle"), Times.Once);
        firstModule.Verify(module => module.InvokeAsync<string>("getAndRemoveExistingTitle", It.IsAny<object?[]?>()), Times.Exactly(2));
        firstModule.Verify(module => module.Dispose(), Times.Never);

        await secondRenderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = secondRenderer.AddRootComponent(typeof(HeadOutlet), "head");
            await secondRenderer.RenderRootAsync(root);
        });

        inProcessRuntime.Verify(runtime => runtime.GetValue<IJSInProcessObjectReference>("Blazor._internal.PageTitle"), Times.Exactly(2));
        secondModule.Verify(module => module.InvokeAsync<string>("getAndRemoveExistingTitle", It.IsAny<object?[]?>()), Times.Once);

        // Synchronous disposal also has to release on the renderer's dispatcher.
        firstModule.Setup(module => module.Dispose()).Callback(() => Assert.True(firstRenderer.Dispatcher.CheckAccess()));
        firstRenderer.Dispose();
        firstModule.Verify(module => module.Dispose(), Times.Once);
        secondModule.Verify(module => module.Dispose(), Times.Never);

        await secondRenderer.DisposeAsync();
        secondModule.Verify(module => module.Dispose(), Times.Once);
    }

    [Fact]
    public async Task HeadOutletUsesClassicInteropWithoutTheFrameworkInProcessRuntime()
    {
        var runtime = new Mock<IJSRuntime>();
        var inProcessRuntime = runtime.As<IJSInProcessRuntime>();
        using var services = new ServiceCollection().AddSingleton(runtime.Object).BuildServiceProvider();
        await using var renderer = new TestWebRenderer(services, new JsonSerializerOptions());

        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = renderer.AddRootComponent(typeof(HeadOutlet), "head");
            await renderer.RenderRootAsync(root);
        });

        runtime.Verify(runtime => runtime.InvokeAsync<string>("Blazor._internal.PageTitle.getAndRemoveExistingTitle", It.IsAny<object?[]?>()), Times.Once);
        inProcessRuntime.Verify(runtime => runtime.GetValue<IJSInProcessObjectReference>(It.IsAny<string>()), Times.Never);
    }

    private sealed class SerializerRuntime : JSRuntime
    {
        public JsonSerializerOptions Options => JsonSerializerOptions;

        protected override void BeginInvokeJS(long taskId, string identifier, string? argsJson, JSCallResultType resultType, long targetInstanceId)
            => throw new NotSupportedException();

        protected override void EndInvokeDotNet(DotNetInvocationInfo invocationInfo, in DotNetInvocationResult invocationResult)
            => throw new NotSupportedException();
    }

    private sealed class TestWebRenderer(IServiceProvider services, JsonSerializerOptions options)
        : WebRenderer(services, NullLoggerFactory.Instance, options, new JSComponentInterop(new JSComponentConfigurationStore()))
    {
        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

        public Task RenderRootAsync(int componentId) => RenderRootComponentAsync(componentId);

        public void RemoveRoot(int componentId) => RemoveRootComponent(componentId);

        protected override void AttachRootComponentToBrowser(int componentId, string domElementSelector)
        {
        }

        protected override void HandleException(Exception exception) => throw exception;

        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch) => Task.CompletedTask;
    }
}
