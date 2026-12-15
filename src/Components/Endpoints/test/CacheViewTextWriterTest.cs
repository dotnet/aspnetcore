// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System;
using System.IO;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.Extensions.Logging.Abstractions;

namespace Microsoft.AspNetCore.Components.Endpoints;

public class CacheViewTextWriterTest
{
    [Fact]
    public void CreateLiveCachedComponent_LiveCachedComponentWithRenderFragmentParameter_Throws()
    {
        var capture = new RenderFragmentCapture(CaptureFramesFor(builder =>
        {
            builder.OpenComponent<TestRenderFragmentLiveCachedComponent>(7);
            builder.AddAttribute(8, "ChildContent", (RenderFragment)(b => b.AddContent(0, "inner")));
            builder.CloseComponent();
        }));

        var writer = new CacheViewTextWriter(new StringWriter(), CacheVaryBy.None);
        writer.StartCapture();

        var ex = Assert.Throws<InvalidOperationException>(() =>
            writer.CreateLiveCachedComponent(typeof(TestRenderFragmentLiveCachedComponent), capture, NullLogger.Instance));
        Assert.Contains("RenderFragment parameter", ex.Message);
    }

    [Fact]
    public void CreateLiveCachedComponent_LiveCachedComponentWithGenericRenderFragment_Throws()
    {
        var capture = new RenderFragmentCapture(CaptureFramesFor(builder =>
        {
            builder.OpenComponent<TestRenderFragmentLiveCachedComponent>(7);
            builder.AddAttribute(8, "ItemTemplate", (RenderFragment<string>)(item => b => b.AddContent(0, item)));
            builder.CloseComponent();
        }));

        var writer = new CacheViewTextWriter(new StringWriter(), CacheVaryBy.None);
        writer.StartCapture();

        var ex = Assert.Throws<InvalidOperationException>(() => writer.CreateLiveCachedComponent(typeof(TestRenderFragmentLiveCachedComponent), capture, NullLogger.Instance));
        Assert.Contains("RenderFragment", ex.Message);
    }

    [Fact]
    public void CreateLiveCachedComponent_LiveCachedComponentWithoutRenderFragmentParameter_SerializesNode()
    {
        var capture = new RenderFragmentCapture(CaptureFramesFor(builder =>
        {
            builder.OpenComponent<TestRenderFragmentLiveCachedComponent>(7);
            builder.AddComponentParameter(8, "Title", "hello");
            builder.CloseComponent();
        }));

        var writer = new CacheViewTextWriter(new StringWriter(), CacheVaryBy.None);
        writer.StartCapture();
        writer.CreateLiveCachedComponent(typeof(TestRenderFragmentLiveCachedComponent), capture, NullLogger.Instance);
        writer.StopCapture();

        var fragment = writer.GetSerializedRenderFragment();
        var serializedNode = Assert.Single(fragment.Nodes).SerializedNode;
        Assert.NotNull(serializedNode);
        var json = System.Text.Encoding.UTF8.GetString(serializedNode);
        Assert.Contains(nameof(TestRenderFragmentLiveCachedComponent), json);
        Assert.Contains("hello", json);
    }

    [Fact]
    public void GetSerializedRenderFragment_InterleavesMarkupAndLiveCachedComponentsInRenderOrder()
    {
        var capture = new RenderFragmentCapture(CaptureFramesFor(builder =>
        {
            builder.OpenComponent<TestRenderFragmentLiveCachedComponent>(7);
            builder.AddComponentParameter(8, "Title", "live-cached-value");
            builder.CloseComponent();
        }));

        var writer = new CacheViewTextWriter(new StringWriter(), CacheVaryBy.None);
        writer.StartCapture();
        writer.Write("<p>before</p>");
        writer.PauseCapture();
        writer.CreateLiveCachedComponent(typeof(TestRenderFragmentLiveCachedComponent), capture, NullLogger.Instance);
        writer.StartCapture();
        writer.Write("<p>after</p>");
        writer.StopCapture();

        var fragment = writer.GetSerializedRenderFragment();
        Assert.Equal(3, fragment.Nodes.Count);
        Assert.Equal("<p>before</p>", fragment.Nodes[0].Content);
        Assert.Contains("live-cached-value", System.Text.Encoding.UTF8.GetString(fragment.Nodes[1].SerializedNode!));
        Assert.Equal("<p>after</p>", fragment.Nodes[2].Content);
        Assert.Equal(
            (long)("<p>before</p>".Length + "<p>after</p>".Length) * sizeof(char) + fragment.Nodes[1].SerializedNode!.Length,
            fragment.ContentSize);
    }

    [Fact]
    public void GetSerializedRenderFragment_LiveCachedComponentWithLargeStringParameter_IncludesParameterLengthInContentSize()
    {
        var largeTitle = new string('a', 10_000);
        var capture = new RenderFragmentCapture(CaptureFramesFor(builder =>
        {
            builder.OpenComponent<TestRenderFragmentLiveCachedComponent>(7);
            builder.AddComponentParameter(8, nameof(TestRenderFragmentLiveCachedComponent.Title), largeTitle);
            builder.CloseComponent();
        }));

        var writer = new CacheViewTextWriter(new StringWriter(), CacheVaryBy.None);
        writer.StartCapture();
        writer.CreateLiveCachedComponent(typeof(TestRenderFragmentLiveCachedComponent), capture, NullLogger.Instance);
        writer.StopCapture();

        var fragment = writer.GetSerializedRenderFragment();
        Assert.True(fragment.ContentSize >= largeTitle.Length);
        Assert.Equal(fragment.Nodes[0].SerializedNode!.Length, fragment.ContentSize);
    }

    [Fact]
    public void GetSerializedRenderFragment_LiveCachedComponentWithComplexObjectParameter_SerializesParameterAndIncludesSizeInContentSize()
    {
        var payload = new ComplexParameterPayload(new string('x', 8_192), [new string('y', 4_096), new string('z', 4_096)]);
        var capture = new RenderFragmentCapture(CaptureFramesFor(builder =>
        {
            builder.OpenComponent<TestRenderFragmentLiveCachedComponent>(7);
            builder.AddComponentParameter(8, nameof(TestRenderFragmentLiveCachedComponent.Payload), payload);
            builder.CloseComponent();
        }));

        var writer = new CacheViewTextWriter(new StringWriter(), CacheVaryBy.None);
        writer.StartCapture();
        writer.CreateLiveCachedComponent(typeof(TestRenderFragmentLiveCachedComponent), capture, NullLogger.Instance);
        writer.StopCapture();

        var fragment = writer.GetSerializedRenderFragment();
        Assert.True(fragment.ContentSize >= 8_192 + 4_096 + 4_096);
        Assert.Equal(fragment.Nodes[0].SerializedNode!.Length, fragment.ContentSize);

        var restored = RenderFragmentSerializer.Deserialize(
            fragment.Nodes, ServerComponentSerializationSettings.JsonSerializationOptions, new ComponentParametersTypeCache());
        using var restoredBuilder = new RenderTreeBuilder();
        restored(restoredBuilder);
        var frames = restoredBuilder.GetFrames();
        Assert.Equal(2, frames.Count);
        Assert.Equal(typeof(TestRenderFragmentLiveCachedComponent), frames.Array[0].ComponentType);
        Assert.Equal(nameof(TestRenderFragmentLiveCachedComponent.Payload), frames.Array[1].AttributeName);
        var restoredPayload = Assert.IsType<ComplexParameterPayload>(frames.Array[1].AttributeValue);
        Assert.Equal(payload.Description, restoredPayload.Description);
        Assert.Equal(payload.Items, restoredPayload.Items);
    }

    [Fact]
    public void ThrowIfNestedInsideCapturingCacheView_CapturingWriter_Throws()
    {
        var writer = new CacheViewTextWriter(new StringWriter(), CacheVaryBy.None);
        writer.StartCapture();

        var ex = Assert.Throws<InvalidOperationException>(() =>
            CacheViewService.ThrowIfNestedInsideCapturingCacheView(writer));
        Assert.Contains("cannot be nested inside another CacheView", ex.Message);
    }

    [Fact]
    public void ThrowIfNestedInsideCapturingCacheView_NonCapturingWriter_DoesNotThrow()
    {
        var writer = new CacheViewTextWriter(new StringWriter(), CacheVaryBy.None);
        writer.StartCapture();
        writer.StopCapture();

        CacheViewService.ThrowIfNestedInsideCapturingCacheView(writer);
    }

    [Fact]
    public void ThrowIfNestedInsideCapturingCacheView_PlainTextWriter_DoesNotThrow()
    {
        CacheViewService.ThrowIfNestedInsideCapturingCacheView(new StringWriter());
    }

    private static RenderTreeFrame[] CaptureFramesFor(RenderFragment fragment)
    {
        using var builder = new RenderTreeBuilder();
        fragment(builder);
        var frames = builder.GetFrames();
        var slice = new RenderTreeFrame[frames.Count];
        Array.Copy(frames.Array, 0, slice, 0, frames.Count);
        return slice;
    }

    [CacheBehavior(CacheBehavior.Rerender)]
    private sealed class TestRenderFragmentLiveCachedComponent : IComponent
    {
        [Parameter] public string? Title { get; set; }

        [Parameter] public ComplexParameterPayload? Payload { get; set; }

        [Parameter] public RenderFragment? ChildContent { get; set; }

        [Parameter] public RenderFragment<string>? ItemTemplate { get; set; }

        public void Attach(RenderHandle renderHandle)
        {
        }

        public Task SetParametersAsync(ParameterView parameters) => Task.CompletedTask;
    }

    private sealed record ComplexParameterPayload(string Description, string[] Items);
}
