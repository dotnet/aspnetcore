// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq.Expressions;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Test.Helpers;

namespace Microsoft.AspNetCore.Components.Forms;

public class InputTextTest
{
    private readonly TestRenderer _testRenderer = new TestRenderer();

    [Fact]
    public async Task PreservesCapturedAttributesDuringLifecycleAndRemovesThemWhenParentOmitsThem()
    {
        var model = new TestModel();
        var component = new InputText();
        var componentId = _testRenderer.AssignRootComponentId(component);
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object>
        {
            [nameof(InputText.ValueExpression)] = (Expression<Func<string>>)(() => model.StringProperty),
            [nameof(InputText.Value)] = "Initial",
            ["class"] = "highlight",
            ["title"] = "Captured title",
        });

        await _testRenderer.RenderRootComponentAsync(componentId, parameters);

        Assert.NotNull(component.AdditionalAttributes);
        Assert.Equal("highlight", component.AdditionalAttributes["class"]);
        Assert.Equal("Captured title", component.AdditionalAttributes["title"]);
        var frames = _testRenderer.GetCurrentRenderTreeFrames(componentId);
        Assert.Contains(frames.Array.Take(frames.Count),
            frame => frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == "title" &&
                Equals(frame.AttributeValue, "Captured title"));

        await _testRenderer.RenderRootComponentAsync(componentId, ParameterView.Empty);

        Assert.Null(component.AdditionalAttributes);
        frames = _testRenderer.GetCurrentRenderTreeFrames(componentId);
        Assert.DoesNotContain(frames.Array.Take(frames.Count),
            frame => frame.FrameType == RenderTreeFrameType.Attribute &&
                (frame.AttributeName == "title" || frame.AttributeName == "class"));
        Assert.Contains(_testRenderer.Batches[1].DiffsByComponentId[componentId].Single().Edits,
            edit => edit.Type == RenderTreeEditType.RemoveAttribute && edit.RemovedAttributeName == "title");
    }

    [Fact]
    public async Task InputElementIsAssignedSuccessfully()
    {
        // Arrange
        var model = new TestModel();
        var rootComponent = new TestInputHostComponent<string, InputText>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.StringProperty,
        };

        // Act
        var inputSelectComponent = await InputRenderer.RenderAndGetComponent(rootComponent);

        // Assert
        Assert.NotNull(inputSelectComponent.Element);
    }

    [Fact]
    public async Task RendersIdAttribute()
    {
        var model = new TestModel();
        var rootComponent = new TestInputHostComponent<string, InputText>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.StringProperty,
        };

        var componentId = await RenderAndGetInputTextComponentIdAsync(rootComponent);
        var frames = _testRenderer.GetCurrentRenderTreeFrames(componentId);

        var idAttribute = frames.Array.Single(f => f.FrameType == RenderTreeFrameType.Attribute && f.AttributeName == "id");
        Assert.Equal("model_StringProperty", idAttribute.AttributeValue);
    }

    [Fact]
    public async Task ExplicitIdOverridesGenerated()
    {
        var model = new TestModel();
        var rootComponent = new TestInputHostComponent<string, InputText>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.StringProperty,
            AdditionalAttributes = new Dictionary<string, object> { { "id", "custom-id" } }
        };

        var componentId = await RenderAndGetInputTextComponentIdAsync(rootComponent);
        var frames = _testRenderer.GetCurrentRenderTreeFrames(componentId);

        var idAttribute = frames.Array.First(f => f.FrameType == RenderTreeFrameType.Attribute && f.AttributeName == "id");
        Assert.Equal("custom-id", idAttribute.AttributeValue);
    }

    [Fact]
    public async Task RendersIdAttribute_WhenShouldUseFieldIdentifiersIsFalse_InteractiveMode()
    {
        // simulate interactive mode where ShouldUseFieldIdentifiers is false
        var model = new TestModel();
        var editContext = new EditContext(model) { ShouldUseFieldIdentifiers = false };
        var rootComponent = new TestInputHostComponent<string, InputText>
        {
            EditContext = editContext,
            ValueExpression = () => model.StringProperty,
        };

        var componentId = await RenderAndGetInputTextComponentIdAsync(rootComponent);
        var frames = _testRenderer.GetCurrentRenderTreeFrames(componentId);

        // id should still be generated for Label/Input association to work in interactive mode
        var idAttribute = frames.Array.Single(f => f.FrameType == RenderTreeFrameType.Attribute && f.AttributeName == "id");
        Assert.Equal("model_StringProperty", idAttribute.AttributeValue);
    }

    [Fact]
    public async Task RendersIdAttribute_ForCapturedLongDictionaryKey()
    {
        var values = new Dictionary<long, string> { [1L] = "Test" };
        long key = 1;
        var rootComponent = new TestInputHostComponent<string, InputText>
        {
            EditContext = new EditContext(values),
            Value = values[key],
            ValueExpression = () => values[key],
        };

        var componentId = await RenderAndGetInputTextComponentIdAsync(rootComponent);
        var frames = _testRenderer.GetCurrentRenderTreeFrames(componentId);

        var idAttribute = frames.Array.Single(f => f.FrameType == RenderTreeFrameType.Attribute && f.AttributeName == "id");
        Assert.Equal("values[1]", idAttribute.AttributeValue);
    }

    [Fact]
    public async Task RendersIdAttribute_ForCapturedGuidDictionaryKey()
    {
        var key = new Guid("00112233-4455-6677-8899-aabbccddeeff");
        var values = new Dictionary<Guid, string> { [key] = "Test" };
        var rootComponent = new TestInputHostComponent<string, InputText>
        {
            EditContext = new EditContext(values),
            Value = values[key],
            ValueExpression = () => values[key],
        };

        var componentId = await RenderAndGetInputTextComponentIdAsync(rootComponent);
        var frames = _testRenderer.GetCurrentRenderTreeFrames(componentId);

        var idAttribute = frames.Array.Single(f => f.FrameType == RenderTreeFrameType.Attribute && f.AttributeName == "id");
        Assert.Equal("values[00112233-4455-6677-8899-aabbccddeeff]", idAttribute.AttributeValue);
    }

    private async Task<int> RenderAndGetInputTextComponentIdAsync(TestInputHostComponent<string, InputText> hostComponent)
    {
        var hostComponentId = _testRenderer.AssignRootComponentId(hostComponent);
        await _testRenderer.RenderRootComponentAsync(hostComponentId);
        var batch = _testRenderer.Batches.Single();
        return batch.GetComponentFrames<InputText>().Single().ComponentId;
    }

    private class TestModel
    {
        public string StringProperty { get; set; }
    }
}
