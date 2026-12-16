// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Test.Helpers;

namespace Microsoft.AspNetCore.Components.Forms;

public class InputSelectTest
{
    private readonly TestRenderer _testRenderer = new TestRenderer();

    [Fact]
    public async Task ParsesCurrentValueWhenUsingNotNullableEnumWithNotEmptyValue()
    {
        // Arrange
        var model = new TestModel();
        var rootComponent = new TestInputHostComponent<TestEnum, TestInputSelect<TestEnum>>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.NotNullableEnum
        };
        var inputSelectComponent = await InputRenderer.RenderAndGetComponent(rootComponent);

        // Act
        inputSelectComponent.CurrentValueAsString = "Two";

        // Assert
        Assert.Equal(TestEnum.Two, inputSelectComponent.CurrentValue);
    }

    [Fact]
    public async Task ParsesCurrentValueWhenUsingNotNullableEnumWithEmptyValue()
    {
        // Arrange
        var model = new TestModel();
        var rootComponent = new TestInputHostComponent<TestEnum, TestInputSelect<TestEnum>>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.NotNullableEnum
        };
        var inputSelectComponent = await InputRenderer.RenderAndGetComponent(rootComponent);

        // Act
        inputSelectComponent.CurrentValueAsString = "";

        // Assert
        Assert.Equal(default, inputSelectComponent.CurrentValue);
    }

    [Fact]
    public async Task ParsesCurrentValueWhenUsingNullableEnumWithNotEmptyValue()
    {
        // Arrange
        var model = new TestModel();
        var rootComponent = new TestInputHostComponent<TestEnum?, TestInputSelect<TestEnum?>>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.NullableEnum
        };
        var inputSelectComponent = await InputRenderer.RenderAndGetComponent(rootComponent);

        // Act
        inputSelectComponent.CurrentValueAsString = "Two";

        // Assert
        Assert.Equal(TestEnum.Two, inputSelectComponent.Value);
    }

    [Fact]
    public async Task ParsesCurrentValueWhenUsingNullableEnumWithEmptyValue()
    {
        // Arrange
        var model = new TestModel();
        var rootComponent = new TestInputHostComponent<TestEnum?, TestInputSelect<TestEnum?>>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.NullableEnum
        };
        var inputSelectComponent = await InputRenderer.RenderAndGetComponent(rootComponent);

        // Act
        inputSelectComponent.CurrentValueAsString = "";

        // Assert
        Assert.Null(inputSelectComponent.CurrentValue);
    }

    // See: https://github.com/dotnet/aspnetcore/issues/9939
    [Fact]
    public async Task ParsesCurrentValueWhenUsingNotNullableGuid()
    {
        // Arrange
        var model = new TestModel();
        var rootComponent = new TestInputHostComponent<Guid, TestInputSelect<Guid>>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.NotNullableGuid
        };
        var inputSelectComponent = await InputRenderer.RenderAndGetComponent(rootComponent);

        // Act
        var guid = Guid.NewGuid();
        inputSelectComponent.CurrentValueAsString = guid.ToString();

        // Assert
        Assert.Equal(guid, inputSelectComponent.CurrentValue);
    }

    // See: https://github.com/dotnet/aspnetcore/issues/9939
    [Fact]
    public async Task ParsesCurrentValueWhenUsingNullableGuid()
    {
        // Arrange
        var model = new TestModel();
        var rootComponent = new TestInputHostComponent<Guid?, TestInputSelect<Guid?>>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.NullableGuid
        };
        var inputSelectComponent = await InputRenderer.RenderAndGetComponent(rootComponent);

        // Act
        var guid = Guid.NewGuid();
        inputSelectComponent.CurrentValueAsString = guid.ToString();

        // Assert
        Assert.Equal(guid, inputSelectComponent.CurrentValue);
    }

    // See: https://github.com/dotnet/aspnetcore/pull/19562
    [Fact]
    public async Task ParsesCurrentValueWhenUsingNotNullableInt()
    {
        // Arrange
        var model = new TestModel();
        var rootComponent = new TestInputHostComponent<int, TestInputSelect<int>>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.NotNullableInt
        };
        var inputSelectComponent = await InputRenderer.RenderAndGetComponent(rootComponent);

        // Act
        inputSelectComponent.CurrentValueAsString = "42";

        // Assert
        Assert.Equal(42, inputSelectComponent.CurrentValue);
    }

    // See: https://github.com/dotnet/aspnetcore/pull/19562
    [Fact]
    public async Task ParsesCurrentValueWhenUsingNullableInt()
    {
        // Arrange
        var model = new TestModel();
        var rootComponent = new TestInputHostComponent<int?, TestInputSelect<int?>>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.NullableInt
        };
        var inputSelectComponent = await InputRenderer.RenderAndGetComponent(rootComponent);

        // Act
        inputSelectComponent.CurrentValueAsString = "42";

        // Assert
        Assert.Equal(42, inputSelectComponent.CurrentValue);
    }

    [Fact]
    public async Task ValidationErrorUsesExplicitDisplayName()
    {
        // Arrange
        var model = new TestModel();
        var rootComponent = new TestInputHostComponent<int, TestInputSelect<int>>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.NotNullableInt,
            AdditionalAttributes = new Dictionary<string, object>
                {
                    { "DisplayName", "Some number" }
                }
        };
        var fieldIdentifier = FieldIdentifier.Create(() => model.NotNullableInt);
        var inputSelectComponent = await InputRenderer.RenderAndGetComponent(rootComponent);

        // Act
        await inputSelectComponent.SetCurrentValueAsStringAsync("invalidNumber");

        // Assert
        var validationMessages = rootComponent.EditContext.GetValidationMessages(fieldIdentifier);
        Assert.NotEmpty(validationMessages);
        Assert.Contains("The Some number field is not valid.", validationMessages);
    }

    [Fact]
    public async Task ValidationErrorUsesDisplayAttributeOnModel()
    {
        var model = new TestModel();
        var rootComponent = new TestInputHostComponent<int, TestInputSelect<int>>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.NotNullableInt,
        };
        var fieldIdentifier = FieldIdentifier.Create(() => model.NotNullableInt);
        var inputSelectComponent = await InputRenderer.RenderAndGetComponent(rootComponent);

        await inputSelectComponent.SetCurrentValueAsStringAsync("invalidNumber");

        var validationMessages = rootComponent.EditContext.GetValidationMessages(fieldIdentifier);
        Assert.Contains("The Number from attribute field is not valid.", validationMessages);
    }
    [Fact]
    public async Task RendersMultipleSelectWhenBoundArrayValueIsNull()
    {
        var model = new TestModel();
        var rootComponent = new TestInputHostComponent<string[], TestInputSelect<string[]>>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.NullableStringArray,
        };

        var componentId = await RenderAndGetInputSelectComponentIdAsync(rootComponent);
        var frames = _testRenderer.GetCurrentRenderTreeFrames(componentId);
        Assert.Contains(frames.Array, frame => frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == "multiple" && Equals(frame.AttributeValue, true));
        Assert.DoesNotContain(frames.Array.Take(frames.Array[0].ElementSubtreeLength), frame => frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == "value");
    }

    [Fact]
    public async Task RendersMultipleSelectPresenceMarkerWithFormAttributes()
    {
        var model = new TestModel();
        var rootComponent = new TestInputHostComponent<string[], TestInputSelect<string[]>>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.StringArray,
            AdditionalAttributes = new Dictionary<string, object>
            {
                { "name", "cities" },
                { "disabled", true },
                { "form", "other-form" }
            }
        };

        var componentId = await RenderAndGetInputSelectComponentIdAsync(rootComponent);
        var frames = _testRenderer.GetCurrentRenderTreeFrames(componentId);
        var markerIndex = Array.FindIndex(frames.Array, frame => frame.FrameType == RenderTreeFrameType.Element && frame.ElementName == "input");
        Assert.True(markerIndex >= 0);
        var attributes = frames.Array.Skip(markerIndex + 1)
            .TakeWhile(frame => frame.FrameType == RenderTreeFrameType.Attribute)
            .ToDictionary(frame => frame.AttributeName, frame => frame.AttributeValue);

        Assert.Equal("hidden", attributes["type"]);
        Assert.Equal("cities.__InputSelect", attributes["name"]);
        Assert.Equal("true", attributes["value"]);
        Assert.Equal(true, attributes["disabled"]);
        Assert.Equal("other-form", attributes["form"]);
    }
    [Fact]
    public async Task InputElementIsAssignedSuccessfully()
    {
        // Arrange
        var model = new TestModel();
        var rootComponent = new TestInputHostComponent<int, TestInputSelect<int>>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.NotNullableInt,
        };

        // Act
        var inputSelectComponent = await InputRenderer.RenderAndGetComponent(rootComponent);
        var exception = Record.Exception(() => inputSelectComponent.Element);

        // Assert
        Assert.NotNull(inputSelectComponent.Element);
    }

    [Fact]
    public async Task RendersIdAttribute()
    {
        var model = new TestModel();
        var rootComponent = new TestInputHostComponent<TestEnum, TestInputSelect<TestEnum>>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.NotNullableEnum,
        };

        var componentId = await RenderAndGetInputSelectComponentIdAsync(rootComponent);
        var frames = _testRenderer.GetCurrentRenderTreeFrames(componentId);

        var idAttribute = frames.Array.Single(f => f.FrameType == RenderTreeFrameType.Attribute && f.AttributeName == "id");
        Assert.Equal("model_NotNullableEnum", idAttribute.AttributeValue);
    }

    // InputSelect<string[]> with null value should not throw during render
    [Fact]
    public async Task InputSelectMultipleWithNullValue_RendersSuccessfully()
    {
        var model = new TestModel { StringArray = null };
        var rootComponent = new TestInputHostComponent<string[], TestInputSelect<string[]>>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.StringArray,
            Value = null
        };

        var exception = await Record.ExceptionAsync(() => InputRenderer.RenderAndGetComponent(rootComponent));
        Assert.Null(exception);
    }

    [Fact]
    public async Task InputSelectMultiple_EditForm_DeselectingAll_DoesNotThrow()
    {
        var model = new TestModel { StringArray = new[] { "alpha", "beta" } };
        var rootComponent = new TestInputHostComponent<string[], TestInputSelect<string[]>>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.StringArray,
            Value = model.StringArray
        };

        var component = await InputRenderer.RenderAndGetComponent(rootComponent);

        var exception = Record.Exception(() => component.SetCurrentValueAsStringArray(Array.Empty<string>()));

        Assert.Null(exception);
        Assert.NotNull(component.CurrentValue);
        Assert.Empty(component.CurrentValue);
    }

    [Fact]
    public async Task InputSelectMultiple_EditForm_NullValue_DeselectingAll_DoesNotThrow()
    {
        var model = new TestModel { StringArray = null };
        var rootComponent = new TestInputHostComponent<string[], TestInputSelect<string[]>>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.StringArray,
            Value = null
        };

        var component = await InputRenderer.RenderAndGetComponent(rootComponent);

        var exception = Record.Exception(() => component.SetCurrentValueAsStringArray(Array.Empty<string>()));

        Assert.Null(exception);
        Assert.NotNull(component.CurrentValue);
        Assert.Empty(component.CurrentValue);
    }

    [Fact]
    public async Task ExplicitIdOverridesGenerated()
    {
        var model = new TestModel();
        var rootComponent = new TestInputHostComponent<TestEnum, TestInputSelect<TestEnum>>
        {
            EditContext = new EditContext(model),
            ValueExpression = () => model.NotNullableEnum,
            AdditionalAttributes = new Dictionary<string, object> { { "id", "custom-select-id" } }
        };

        var componentId = await RenderAndGetInputSelectComponentIdAsync(rootComponent);
        var frames = _testRenderer.GetCurrentRenderTreeFrames(componentId);

        var idAttribute = frames.Array.First(f => f.FrameType == RenderTreeFrameType.Attribute && f.AttributeName == "id");
        Assert.Equal("custom-select-id", idAttribute.AttributeValue);
    }

    private async Task<int> RenderAndGetInputSelectComponentIdAsync<TValue>(TestInputHostComponent<TValue, TestInputSelect<TValue>> hostComponent)
    {
        var hostComponentId = _testRenderer.AssignRootComponentId(hostComponent);
        await _testRenderer.RenderRootComponentAsync(hostComponentId);
        var batch = _testRenderer.Batches.Single();
        return batch.GetComponentFrames<TestInputSelect<TValue>>().Single().ComponentId;
    }

    enum TestEnum
    {
        One,
        Two,
        Tree
    }

    class TestModel
    {
        public TestEnum NotNullableEnum { get; set; }

        public TestEnum? NullableEnum { get; set; }

        public Guid NotNullableGuid { get; set; }

        public Guid? NullableGuid { get; set; }

        [Display(Name = "Number from attribute")]
        public int NotNullableInt { get; set; }

        public int? NullableInt { get; set; }

        public string[] NullableStringArray { get; set; }

        public string[] StringArray { get; set; }
    }

    class TestInputSelect<TValue> : InputSelect<TValue>
    {
        public new TValue CurrentValue => base.CurrentValue;

        public new string CurrentValueAsString
        {
            get => base.CurrentValueAsString;
            set => base.CurrentValueAsString = value;
        }
        public async Task SetCurrentValueAsStringAsync(string value)
        {
            // This is equivalent to the subclass writing to CurrentValueAsString
            // (e.g., from @bind), except to simplify the test code there's an InvokeAsync
            // here. In production code it wouldn't normally be required because @bind
            // calls run on the sync context anyway.
            await InvokeAsync(() => { base.CurrentValueAsString = value; });
        }
    }
}
