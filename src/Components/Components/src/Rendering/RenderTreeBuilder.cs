// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Components.RenderTree;
using static Microsoft.AspNetCore.Internal.LinkerFlags;

namespace Microsoft.AspNetCore.Components.Rendering;

// IMPORTANT
//
// Many of these names are used in code generation. Keep these in sync with the code generation code
// See: dotnet/aspnetcore-tooling

/// <summary>
/// Provides methods for building a collection of <see cref="RenderTreeFrame"/> entries.
/// </summary>
public sealed class RenderTreeBuilder : IDisposable
{
    private static readonly object BoxedTrue = true;
    private static readonly object BoxedFalse = false;

    // On WebAssembly, bool element attributes must be stored as strings because the JS
    // shared memory render batch reader cannot distinguish boxed bools from strings.
    private static readonly object ElementBoolTrueValue = OperatingSystem.IsBrowser() ? string.Empty : BoxedTrue;
    private static readonly string ComponentReferenceCaptureInvalidParentMessage = $"Component reference captures may only be added as children of frames of type {RenderTreeFrameType.Component}";

    private readonly RenderTreeFrameArrayBuilder _entries = new RenderTreeFrameArrayBuilder();
    private readonly Stack<int> _openElementIndices = new Stack<int>();
    private RenderTreeFrameType? _lastNonAttributeFrameType;
    private bool _hasSeenAddMultipleAttributes;
    private Dictionary<string, int>? _seenAttributeNames;

    /// <summary>
    /// The reserved parameter name used for supplying child content.
    /// </summary>
    private const string ChildContent = nameof(ChildContent);

    /// <summary>
    /// Appends a frame representing an element, i.e., a container for other frames.
    /// In order for the <see cref="RenderTreeBuilder"/> state to be valid, you must
    /// also call <see cref="CloseElement"/> immediately after appending the
    /// new element's child frames.
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="elementName">A value representing the type of the element.</param>
    public void OpenElement(int sequence, string elementName)
    {
        // We are entering a new scope, since we track the "duplicate attributes" per
        // element/component we might need to clean them up now.
        if (_hasSeenAddMultipleAttributes)
        {
            var indexOfLastElementOrComponent = _openElementIndices.Peek();
            ProcessDuplicateAttributes(first: indexOfLastElementOrComponent + 1);
        }

        _openElementIndices.Push(_entries.Count);
        _entries.AppendElement(sequence, elementName);
        _lastNonAttributeFrameType = RenderTreeFrameType.Element;
    }

    /// <summary>
    /// Marks a previously appended element frame as closed. Calls to this method
    /// must be balanced with calls to <see cref="OpenElement(int, string)"/>.
    /// </summary>
    public void CloseElement()
    {
        var indexOfEntryBeingClosed = _openElementIndices.Pop();

        if (_hasSeenAddMultipleAttributes)
        {
            ProcessDuplicateAttributes(first: indexOfEntryBeingClosed + 1);
        }

        if (string.Equals(_entries.Buffer[indexOfEntryBeingClosed].ElementNameField, "input", StringComparison.OrdinalIgnoreCase))
        {
            ProcessInputValueAttribute(indexOfEntryBeingClosed);
        }

        _entries.Buffer[indexOfEntryBeingClosed].ElementSubtreeLengthField = _entries.Count - indexOfEntryBeingClosed;
    }

    /// <summary>
    /// Appends a frame representing markup content.
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="markupContent">Content for the new markup frame.</param>
    public void AddMarkupContent(int sequence, string? markupContent)
    {
        _entries.AppendMarkup(sequence, markupContent ?? string.Empty);
        _lastNonAttributeFrameType = RenderTreeFrameType.Markup;
    }

    /// <summary>
    /// Appends a frame representing text content.
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="textContent">Content for the new text frame.</param>
    public void AddContent(int sequence, string? textContent)
    {
        _entries.AppendText(sequence, textContent ?? string.Empty);
        _lastNonAttributeFrameType = RenderTreeFrameType.Text;
    }

    /// <summary>
    /// Appends frames representing an arbitrary fragment of content.
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="fragment">Content to append.</param>
    public void AddContent(int sequence, RenderFragment? fragment)
    {
        if (fragment != null)
        {
            // We surround the fragment with a region delimiter to indicate that the
            // sequence numbers inside the fragment are unrelated to the sequence numbers
            // outside it. If we didn't do this, the diffing logic might produce inefficient
            // diffs depending on how the sequence numbers compared.
            OpenRegion(sequence);
            fragment(this);
            CloseRegion();
        }
    }

    /// <summary>
    /// Appends frames representing an arbitrary fragment of content.
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="fragment">Content to append.</param>
    /// <param name="value">The value used by <paramref name="fragment"/>.</param>
    public void AddContent<TValue>(int sequence, RenderFragment<TValue>? fragment, TValue value)
    {
        if (fragment != null)
        {
            AddContent(sequence, fragment(value));
        }
    }

    /// <summary>
    /// Appends a frame representing markup content.
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="markupContent">Content for the new text frame, or null.</param>
    public void AddContent(int sequence, MarkupString? markupContent)
        => AddMarkupContent(sequence, markupContent?.Value);

    /// <summary>
    /// Appends a frame representing markup content.
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="markupContent">Content for the new markup frame.</param>
    public void AddContent(int sequence, MarkupString markupContent)
        => AddMarkupContent(sequence, markupContent.Value);

    /// <summary>
    /// Appends a frame representing text content.
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="textContent">Content for the new text frame.</param>
    public void AddContent(int sequence, object? textContent)
        => AddContent(sequence, textContent?.ToString());

    /// <summary>
    /// <para>
    /// Appends a frame representing a bool-valued attribute with value 'true'.
    /// </para>
    /// <para>
    /// The attribute is associated with the most recently added element.
    /// </para>
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="name">The name of the attribute.</param>
    public void AddAttribute(int sequence, string name)
    {
        if (_lastNonAttributeFrameType != RenderTreeFrameType.Element)
        {
            throw new InvalidOperationException($"Valueless attributes may only be added immediately after frames of type {RenderTreeFrameType.Element}");
        }

        _entries.AppendAttribute(sequence, name, ElementBoolTrueValue);
    }

    /// <summary>
    /// <para>
    /// Appends a frame representing a bool-valued attribute.
    /// </para>
    /// <para>
    /// The attribute is associated with the most recently added element. If the value is <c>false</c> and the
    /// current element is not a component, the frame will be omitted.
    /// </para>
    /// <para>
    /// A Boolean value binding on a checkbox input is represented by its checked attribute.
    /// </para>
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="name">The name of the attribute.</param>
    /// <param name="value">The value of the attribute.</param>
    public void AddAttribute(int sequence, string name, bool value)
    {
        AssertCanAddAttribute();
        if (_lastNonAttributeFrameType == RenderTreeFrameType.Component)
        {
            _entries.AppendAttribute(sequence, name, value ? BoxedTrue : BoxedFalse);
        }
        else if (value)
        {
            // Don't add 'false' attributes for elements. We want booleans to map to the presence
            // or absence of an attribute, and false => "False" which isn't falsy in js.
            _entries.AppendAttribute(sequence, name, ElementBoolTrueValue);
            MarkBooleanValueAttribute();
        }
        else
        {
            TrackAttributeName(name, isBooleanValue: true);
        }
    }

    /// <summary>
    /// <para>
    /// Appends a frame representing a string-valued attribute.
    /// </para>
    /// <para>
    /// The attribute is associated with the most recently added element. If the value is <c>null</c> and the
    /// current element is not a component, the frame will be omitted.
    /// </para>
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="name">The name of the attribute.</param>
    /// <param name="value">The value of the attribute.</param>
    public void AddAttribute(int sequence, string name, string? value)
    {
        AssertCanAddAttribute();
        if (value != null || _lastNonAttributeFrameType == RenderTreeFrameType.Component)
        {
            _entries.AppendAttribute(sequence, name, value);
        }
        else
        {
            TrackAttributeName(name);
        }
    }

    /// <summary>
    /// <para>
    /// Appends a frame representing a delegate-valued attribute.
    /// </para>
    /// <para>
    /// The attribute is associated with the most recently added element. If the value is <c>null</c> and the
    /// current element is not a component, the frame will be omitted.
    /// </para>
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="name">The name of the attribute.</param>
    /// <param name="value">The value of the attribute.</param>
    public void AddAttribute(int sequence, string name, MulticastDelegate? value)
    {
        AssertCanAddAttribute();
        if (value != null || _lastNonAttributeFrameType == RenderTreeFrameType.Component)
        {
            _entries.AppendAttribute(sequence, name, value);
        }
        else
        {
            TrackAttributeName(name);
        }
    }

    /// <summary>
    /// <para>
    /// Appends a frame representing an <see cref="EventCallback"/> attribute.
    /// </para>
    /// <para>
    /// The attribute is associated with the most recently added element. If the value is <c>null</c> and the
    /// current element is not a component, the frame will be omitted.
    /// </para>
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="name">The name of the attribute.</param>
    /// <param name="value">The value of the attribute.</param>
    /// <remarks>
    /// This method is provided for infrastructure purposes, and is used to support generated code
    /// that uses <see cref="EventCallbackFactory"/>.
    /// </remarks>
    public void AddAttribute(int sequence, string name, EventCallback value)
    {
        AssertCanAddAttribute();
        if (_lastNonAttributeFrameType == RenderTreeFrameType.Component)
        {
            // Since this is a component, we need to preserve the type of the EventCallback, so we have
            // to box.
            _entries.AppendAttribute(sequence, name, value);
        }
        else if (value.RequiresExplicitReceiver)
        {
            // If we need to preserve the receiver, we just box the EventCallback
            // so we can get it out on the other side.
            _entries.AppendAttribute(sequence, name, value);
        }
        else if (value.HasDelegate)
        {
            // In the common case the receiver is also the delegate's target, so we
            // just need to retain the delegate. This allows us to avoid an allocation.
            _entries.AppendAttribute(sequence, name, value.Delegate);
        }
        else
        {
            // Track the attribute name if needed since we elided the frame.
            TrackAttributeName(name);
        }
    }

    /// <summary>
    /// <para>
    /// Appends a frame representing an <see cref="EventCallback"/> attribute.
    /// </para>
    /// <para>
    /// The attribute is associated with the most recently added element. If the value is <c>null</c> and the
    /// current element is not a component, the frame will be omitted.
    /// </para>
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="name">The name of the attribute.</param>
    /// <param name="value">The value of the attribute.</param>
    /// <remarks>
    /// This method is provided for infrastructure purposes, and is used to support generated code
    /// that uses <see cref="EventCallbackFactory"/>.
    /// </remarks>
    public void AddAttribute<TArgument>(int sequence, string name, EventCallback<TArgument> value)
    {
        AssertCanAddAttribute();
        if (_lastNonAttributeFrameType == RenderTreeFrameType.Component)
        {
            // Since this is a component, we need to preserve the type of the EventCallback, so we have
            // to box.
            _entries.AppendAttribute(sequence, name, value);
        }
        else if (value.RequiresExplicitReceiver)
        {
            // If we need to preserve the receiver - we convert this to an untyped EventCallback. We don't
            // need to preserve the type of an EventCallback<T> when it's invoked from the DOM.
            _entries.AppendAttribute(sequence, name, value.AsUntyped());
        }
        else if (value.HasDelegate)
        {
            // In the common case the receiver is also the delegate's target, so we
            // just need to retain the delegate. This allows us to avoid an allocation.
            _entries.AppendAttribute(sequence, name, value.Delegate);
        }
        else
        {
            // Track the attribute name if needed since we elided the frame.
            TrackAttributeName(name);
        }
    }

    /// <summary>
    /// Appends a frame representing a string-valued attribute.
    /// The attribute is associated with the most recently added element. If the value is <c>null</c>, or
    /// the <see cref="System.Boolean" /> value <c>false</c> and the current element is not a component, the
    /// frame will be omitted.
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="name">The name of the attribute.</param>
    /// <param name="value">The value of the attribute.</param>
    public void AddAttribute(int sequence, string name, object? value)
    {
        // This looks a bit daunting because we need to handle the boxed/object version of all of the
        // types that AddAttribute special cases.
        if (_lastNonAttributeFrameType == RenderTreeFrameType.Element)
        {
            if (value == null)
            {
                // Treat 'null' attribute values for elements as a conditional attribute.
                TrackAttributeName(name);
            }
            else if (value is bool boolValue)
            {
                if (boolValue)
                {
                    _entries.AppendAttribute(sequence, name, ElementBoolTrueValue);
                    MarkBooleanValueAttribute();
                }
                else
                {
                    // Don't add anything for false bool value.
                    TrackAttributeName(name, isBooleanValue: true);
                }
            }
            else if (value is IEventCallback callbackValue)
            {
                if (callbackValue.HasDelegate)
                {
                    _entries.AppendAttribute(sequence, name, callbackValue.UnpackForRenderTree());
                }
                else
                {
                    TrackAttributeName(name);
                }
            }
            else if (value is MulticastDelegate)
            {
                _entries.AppendAttribute(sequence, name, value);
            }
            else
            {
                // The value is either a string, or should be treated as a string.
                _entries.AppendAttribute(sequence, name, value.ToString());
            }
        }
        else if (_lastNonAttributeFrameType == RenderTreeFrameType.Component)
        {
            // If this is a component, we always want to preserve the original type.
            _entries.AppendAttribute(sequence, name, value);
        }
        else
        {
            // This is going to throw. Calling it just to get a consistent exception message.
            AssertCanAddAttribute();
        }
    }

    /// <summary>
    /// <para>
    /// Appends a frame representing an attribute.
    /// </para>
    /// <para>
    /// The attribute is associated with the most recently added element.
    /// </para>
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="frame">A <see cref="RenderTreeFrame"/> holding the name and value of the attribute.</param>
    public void AddAttribute(int sequence, RenderTreeFrame frame)
    {
        if (frame.FrameTypeField != RenderTreeFrameType.Attribute)
        {
            throw new ArgumentException($"The {nameof(frame.FrameType)} must be {RenderTreeFrameType.Attribute}.");
        }

        AssertCanAddAttribute();
        frame.SequenceField = sequence;
        _entries.Append(frame);
        if (frame.AttributeEventUpdatesAttributeNameField is { } updatesAttributeName)
        {
            SetUpdatesAttributeName(updatesAttributeName);
        }
        if (frame.AttributeValueIsBooleanField)
        {
            MarkBooleanValueAttribute();
        }
    }

    /// <summary>
    /// Adds frames representing multiple attributes with the same sequence number.
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="attributes">A collection of key-value pairs representing attributes.</param>
    public void AddMultipleAttributes(int sequence, IEnumerable<KeyValuePair<string, object>>? attributes)
    {
        // Calling this up-front just to make sure we validate before mutating anything.
        AssertCanAddAttribute();

        if (attributes != null)
        {
            _hasSeenAddMultipleAttributes = true;

            foreach (var attribute in attributes)
            {
                // This will call the AddAttribute(int, string, object) overload.
                //
                // This is fine because we try to make the object overload behave identically
                // to the others.
                AddAttribute(sequence, attribute.Key, attribute.Value);
            }
        }
    }

    /// <summary>
    /// <para>
    /// Indicates that the preceding attribute represents an event handler
    /// whose execution updates the attribute with name <paramref name="updatesAttributeName"/>.
    /// </para>
    /// <para>
    /// This information is used by the rendering system to determine whether
    /// to accept a value update for the other attribute when receiving a
    /// call to the event handler.
    /// </para>
    /// </summary>
    /// <param name="updatesAttributeName">The name of another attribute whose value can be updated when the event handler is executed.</param>
    public void SetUpdatesAttributeName(string updatesAttributeName)
    {
        if (_entries.Count == 0)
        {
            throw new InvalidOperationException("No preceding attribute frame exists.");
        }

        ref var prevFrame = ref _entries.Buffer[_entries.Count - 1];
        if (prevFrame.FrameTypeField != RenderTreeFrameType.Attribute)
        {
            throw new InvalidOperationException($"Incorrect frame type: '{prevFrame.FrameTypeField}'");
        }

        prevFrame.AttributeEventUpdatesAttributeNameField = updatesAttributeName;
        if (string.Equals(updatesAttributeName, "value", StringComparison.OrdinalIgnoreCase)
            && _lastNonAttributeFrameType == RenderTreeFrameType.Element
            && _openElementIndices.TryPeek(out var elementIndex)
            && _entries.Buffer[elementIndex].FrameTypeField == RenderTreeFrameType.Element
            && IsBooleanBinding(prevFrame.AttributeValueField))
        {
            _entries.Buffer[elementIndex].ElementInputAttributeFlagsField |= InputAttributeFlags.BooleanBinding;
        }
    }

    /// <summary>
    /// Appends a frame representing a child component.
    /// </summary>
    /// <typeparam name="TComponent">The type of the child component.</typeparam>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    public void OpenComponent<[DynamicallyAccessedMembers(Component)] TComponent>(int sequence) where TComponent : notnull, IComponent
        => OpenComponentUnchecked(sequence, typeof(TComponent));

    /// <summary>
    /// Appends a frame representing a child component.
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="componentType">The type of the child component.</param>
    public void OpenComponent(int sequence, [DynamicallyAccessedMembers(Component)] Type componentType)
    {
        if (!typeof(IComponent).IsAssignableFrom(componentType))
        {
            throw new ArgumentException($"The component type must implement {typeof(IComponent).FullName}.");
        }

        OpenComponentUnchecked(sequence, componentType);
    }

    /// <summary>
    /// Appends a frame representing a component parameter.
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="name">The name of the attribute.</param>
    /// <param name="value">The value of the attribute.</param>
    public void AddComponentParameter(int sequence, string name, object? value)
    {
        AssertCanAddComponentParameter();
        _entries.AppendAttribute(sequence, name, value);
    }

    /// <summary>
    /// Assigns the specified key value to the current element or component.
    /// </summary>
    /// <param name="value">The value for the key.</param>
    public void SetKey(object? value)
    {
        if (value == null)
        {
            // Null is equivalent to not having set a key, which is valuable because Razor syntax doesn't have an
            // easy way to have conditional directive attributes
            return;
        }

        var parentFrameIndex = GetCurrentParentFrameIndex();
        if (!parentFrameIndex.HasValue)
        {
            throw new InvalidOperationException("Cannot set a key outside the scope of a component or element.");
        }

        var parentFrameIndexValue = parentFrameIndex.Value;
        ref var parentFrame = ref _entries.Buffer[parentFrameIndexValue];
        switch (parentFrame.FrameTypeField)
        {
            case RenderTreeFrameType.Element:
                parentFrame.ElementKeyField = value; // It's a ref var, so this writes to the array
                break;
            case RenderTreeFrameType.Component:
                parentFrame.ComponentKeyField = value; // It's a ref var, so this writes to the array
                break;
            default:
                throw new InvalidOperationException($"Cannot set a key on a frame of type {parentFrame.FrameTypeField}.");
        }
    }

    private void OpenComponentUnchecked(int sequence, [DynamicallyAccessedMembers(Component)] Type componentType)
    {
        // We are entering a new scope, since we track the "duplicate attributes" per
        // element/component we might need to clean them up now.
        if (_hasSeenAddMultipleAttributes)
        {
            var indexOfLastElementOrComponent = _openElementIndices.Peek();
            ProcessDuplicateAttributes(first: indexOfLastElementOrComponent + 1);
        }

        _openElementIndices.Push(_entries.Count);
        _entries.AppendComponent(sequence, componentType);
        _lastNonAttributeFrameType = RenderTreeFrameType.Component;
    }

    /// <summary>
    /// Marks a previously appended component frame as closed. Calls to this method
    /// must be balanced with calls to <see cref="OpenComponent{TComponent}"/>.
    /// </summary>
    public void CloseComponent()
    {
        var indexOfEntryBeingClosed = _openElementIndices.Pop();

        // We might be closing a component with only attributes. Run the attribute cleanup pass
        // if necessary.
        if (_hasSeenAddMultipleAttributes)
        {
            ProcessDuplicateAttributes(first: indexOfEntryBeingClosed + 1);
        }

        _entries.Buffer[indexOfEntryBeingClosed].ComponentSubtreeLengthField = _entries.Count - indexOfEntryBeingClosed;
    }

    /// <summary>
    /// Appends a frame representing an instruction to capture a reference to the parent element.
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="elementReferenceCaptureAction">An action to be invoked whenever the reference value changes.</param>
    public void AddElementReferenceCapture(int sequence, Action<ElementReference> elementReferenceCaptureAction)
    {
        if (GetCurrentParentFrameType() != RenderTreeFrameType.Element)
        {
            throw new InvalidOperationException($"Element reference captures may only be added as children of frames of type {RenderTreeFrameType.Element}");
        }

        _entries.AppendElementReferenceCapture(sequence, elementReferenceCaptureAction);
        _lastNonAttributeFrameType = RenderTreeFrameType.ElementReferenceCapture;
    }

    /// <summary>
    /// Appends a frame representing an instruction to capture a reference to the parent component.
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    /// <param name="componentReferenceCaptureAction">An action to be invoked whenever the reference value changes.</param>
    public void AddComponentReferenceCapture(int sequence, Action<object> componentReferenceCaptureAction)
    {
        var parentFrameIndex = GetCurrentParentFrameIndex();
        if (!parentFrameIndex.HasValue)
        {
            throw new InvalidOperationException(ComponentReferenceCaptureInvalidParentMessage);
        }

        var parentFrameIndexValue = parentFrameIndex.Value;
        if (_entries.Buffer[parentFrameIndexValue].FrameTypeField != RenderTreeFrameType.Component)
        {
            throw new InvalidOperationException(ComponentReferenceCaptureInvalidParentMessage);
        }

        _entries.AppendComponentReferenceCapture(sequence, componentReferenceCaptureAction, parentFrameIndexValue);
        _lastNonAttributeFrameType = RenderTreeFrameType.ComponentReferenceCapture;
    }

    /// <summary>
    /// Adds a frame indicating the render mode on the enclosing component frame.
    /// </summary>
    /// <param name="renderMode">The <see cref="IComponentRenderMode"/>.</param>
    public void AddComponentRenderMode(IComponentRenderMode? renderMode)
    {
        if (renderMode is null)
        {
            return;
        }

        // Note that a ComponentRenderMode frame is technically a child of the Component frame to which it applies,
        // hence the terminology of "adding" it rather than "setting" it. For performance reasons, the diffing system
        // will only look for ComponentRenderMode frames:
        // [a] when the HasCallerSpecifiedRenderMode flag is set on the Component frame
        // [b] up until the first child that is *not* a ComponentRenderMode frame or any other header frame type
        //     that we may define in the future

        var parentFrameIndex = GetCurrentParentFrameIndex();
        if (!parentFrameIndex.HasValue)
        {
            throw new InvalidOperationException("There is no enclosing component frame.");
        }

        var parentFrameIndexValue = parentFrameIndex.Value;
        ref var parentFrame = ref _entries.Buffer[parentFrameIndexValue];
        if (parentFrame.FrameTypeField != RenderTreeFrameType.Component)
        {
            throw new InvalidOperationException($"The enclosing frame is not of the required type '{nameof(RenderTreeFrameType.Component)}'.");
        }

        parentFrame.ComponentFrameFlagsField |= ComponentFrameFlags.HasCallerSpecifiedRenderMode;

        _entries.AppendComponentRenderMode(renderMode);
        _lastNonAttributeFrameType = RenderTreeFrameType.ComponentRenderMode;
    }

    /// <summary>
    /// Assigns a name to an event in the enclosing element.
    /// </summary>
    /// <param name="eventType">The event type, e.g., 'onsubmit'.</param>
    /// <param name="assignedName">The application-assigned name.</param>
    public void AddNamedEvent(string eventType, string assignedName)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        ArgumentException.ThrowIfNullOrEmpty(assignedName);

        // Note that we could trivially extend this to a generic concept of "named values" that exist within the rendertree
        // and are tracked when added, removed, or updated. Currently we don't need that generality, but if we ever do, we
        // can replace RenderTreeFrameType.NamedEvent with RenderTreeFrameType.NamedValue and use it to implement named events.

        if (GetCurrentParentFrameType() != RenderTreeFrameType.Element)
        {
            throw new InvalidOperationException($"Named events may only be added as children of frames of type {RenderTreeFrameType.Element}");
        }

        _entries.AppendNamedEvent(eventType, assignedName);
        _lastNonAttributeFrameType = RenderTreeFrameType.NamedEvent;
    }

    /// <summary>
    /// Appends a frame representing a region of frames.
    /// </summary>
    /// <param name="sequence">An integer that represents the position of the instruction in the source code.</param>
    public void OpenRegion(int sequence)
    {
        // We are entering a new scope, since we track the "duplicate attributes" per
        // element/component we might need to clean them up now.
        if (_hasSeenAddMultipleAttributes)
        {
            var indexOfLastElementOrComponent = _openElementIndices.Peek();
            ProcessDuplicateAttributes(first: indexOfLastElementOrComponent + 1);
        }

        _openElementIndices.Push(_entries.Count);
        _entries.AppendRegion(sequence);
        _lastNonAttributeFrameType = RenderTreeFrameType.Region;
    }

    /// <summary>
    /// Marks a previously appended region frame as closed. Calls to this method
    /// must be balanced with calls to <see cref="OpenRegion(int)"/>.
    /// </summary>
    public void CloseRegion()
    {
        var indexOfEntryBeingClosed = _openElementIndices.Pop();
        _entries.Buffer[indexOfEntryBeingClosed].RegionSubtreeLengthField = _entries.Count - indexOfEntryBeingClosed;
    }

    private void AssertCanAddAttribute()
    {
        if (_lastNonAttributeFrameType != RenderTreeFrameType.Element
            && _lastNonAttributeFrameType != RenderTreeFrameType.Component)
        {
            throw new InvalidOperationException($"Attributes may only be added immediately after frames of type {RenderTreeFrameType.Element} or {RenderTreeFrameType.Component}");
        }
    }

    private void AssertCanAddComponentParameter()
    {
        if (_lastNonAttributeFrameType != RenderTreeFrameType.Component)
        {
            throw new InvalidOperationException($"Component parameters may only be added immediately after frames of type {RenderTreeFrameType.Component}");
        }
    }

    private int? GetCurrentParentFrameIndex()
        => _openElementIndices.Count == 0 ? (int?)null : _openElementIndices.Peek();

    private RenderTreeFrameType? GetCurrentParentFrameType()
    {
        var parentIndex = GetCurrentParentFrameIndex();
        return parentIndex.HasValue
            ? _entries.Buffer[parentIndex.Value].FrameTypeField
            : (RenderTreeFrameType?)null;
    }

    /// <summary>
    /// Clears the builder.
    /// </summary>
    public void Clear()
    {
        _entries.Clear();
        _openElementIndices.Clear();
        _lastNonAttributeFrameType = null;
        _hasSeenAddMultipleAttributes = false;
        _seenAttributeNames?.Clear();
    }

    // internal because this should only be used during the post-event tree patching logic
    // It's expensive because it involves copying all the subsequent memory in the array
    internal bool InsertAttributeExpensive(int insertAtIndex, int sequence, string attributeName, object? attributeValue)
    {
        // Replicate the same attribute omission logic as used elsewhere
        if ((attributeValue == null) || (attributeValue is bool boolValue && !boolValue))
        {
            return false;
        }

        _entries.InsertExpensive(insertAtIndex, RenderTreeFrame.Attribute(sequence, attributeName, attributeValue));
        return true;
    }

    /// <summary>
    /// Returns the <see cref="RenderTreeFrame"/> values that have been appended.
    /// </summary>
    /// <returns>An array range of <see cref="RenderTreeFrame"/> values.</returns>
    public ArrayRange<RenderTreeFrame> GetFrames() =>
        _entries.ToRange();

    /// <summary>
    /// Replaces the attribute value of an existing attribute frame at the specified index.
    /// This is used to update attribute values in-place after frames have been appended,
    /// for example when wrapping <see cref="RenderFragment"/> delegates during serialization.
    /// </summary>
    /// <param name="frameIndex">The zero-based index of the attribute frame whose value should be replaced.</param>
    /// <param name="value">The new attribute value.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="frameIndex"/> is outside the range of appended frames.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the frame at <paramref name="frameIndex"/> is not of type <see cref="RenderTreeFrameType.Attribute"/>.</exception>
    [Experimental("ASP0032", UrlFormat = "https://aka.ms/aspnet/analyzer/{0}")]
    public void SetAttributeValue(int frameIndex, object? value)
    {
        var frames = _entries.Buffer;
        var count = _entries.Count;

        if ((uint)frameIndex >= (uint)count)
        {
            throw new ArgumentOutOfRangeException(nameof(frameIndex));
        }

        ref var frame = ref frames[frameIndex];
        if (frame.FrameTypeField != RenderTreeFrameType.Attribute)
        {
            throw new InvalidOperationException(
                $"The frame at index {frameIndex} is of type '{frame.FrameTypeField}', not '{RenderTreeFrameType.Attribute}'.");
        }

        frame.AttributeValueField = value;
        frame.AttributeValueIsBooleanField = value is bool;
    }

    internal void AssertTreeIsValid(IComponent component)
    {
        if (_openElementIndices.Count > 0)
        {
            // It's never valid to leave an element/component/region unclosed. Doing so
            // could cause undefined behavior in diffing.
            ref var invalidFrame = ref _entries.Buffer[_openElementIndices.Peek()];
            throw new InvalidOperationException($"Render output is invalid for component of type '{component.GetType().FullName}'. A frame of type '{invalidFrame.FrameType}' was left unclosed. Do not use try/catch inside rendering logic, because partial output cannot be undone.");
        }
    }

    private void MarkBooleanValueAttribute()
    {
        ref var attribute = ref _entries.Buffer[_entries.Count - 1];
        if (!string.Equals(attribute.AttributeNameField, "value", StringComparison.OrdinalIgnoreCase) || _lastNonAttributeFrameType != RenderTreeFrameType.Element)
        {
            return;
        }

        ref var element = ref _entries.Buffer[_openElementIndices.Peek()];
        if (string.Equals(element.ElementNameField, "input", StringComparison.OrdinalIgnoreCase))
        {
            attribute.AttributeValueIsBooleanField = true;
            element.ElementInputAttributeFlagsField |= InputAttributeFlags.BooleanValue;
        }
    }

    private static bool IsBooleanBinding(object? value) => GetBooleanBinder(value) is not null;

    private static EventCallbackFactoryBinderExtensions.IBooleanBinder? GetBooleanBinder(object? value)
    {
        var callback = value switch
        {
            MulticastDelegate handler => handler,
            EventCallback eventCallback => eventCallback.Delegate,
            _ => null,
        };

        return callback?.Target as EventCallbackFactoryBinderExtensions.IBooleanBinder;
    }

    private void ProcessInputValueAttribute(int elementIndex)
    {
        var buffer = _entries.Buffer;
        var flags = buffer[elementIndex].ElementInputAttributeFlagsField;
        var hasBooleanBindingCandidate = (flags & InputAttributeFlags.BooleanBinding) != 0;
        if ((flags & InputAttributeFlags.BooleanValue) == 0 && !hasBooleanBindingCandidate)
        {
            return;
        }
        var valueIndex = -1;
        var checkedIndex = -1;
        var attributesEnd = elementIndex + 1;
        var isCheckbox = false;
        var hasValueBinding = false;
        var hasBooleanBinding = false;
        var boundValue = false;
        var bindingIndex = -1;
        var bindingSequence = 0;
        var hasCheckedAttribute = (flags & InputAttributeFlags.OmittedChecked) != 0;

        for (; attributesEnd < _entries.Count && buffer[attributesEnd].FrameTypeField == RenderTreeFrameType.Attribute; attributesEnd++)
        {
            ref var attribute = ref buffer[attributesEnd];
            switch (attribute.AttributeNameField)
            {
                case var typeName when string.Equals(typeName, "type", StringComparison.OrdinalIgnoreCase):
                    isCheckbox = attribute.AttributeValueField is string type
                        && string.Equals(type, "checkbox", StringComparison.OrdinalIgnoreCase);
                    break;
                case var valueName when string.Equals(valueName, "value", StringComparison.OrdinalIgnoreCase):
                    valueIndex = attributesEnd;
                    break;
                case var checkedName when string.Equals(checkedName, "checked", StringComparison.OrdinalIgnoreCase):
                    hasCheckedAttribute = true;
                    checkedIndex = attributesEnd;
                    break;
            }

            if (string.Equals(attribute.AttributeEventUpdatesAttributeNameField, "value", StringComparison.OrdinalIgnoreCase))
            {
                hasValueBinding = true;
                if (hasBooleanBindingCandidate && GetBooleanBinder(attribute.AttributeValueField) is { } binder)
                {
                    hasBooleanBinding = true;
                    boundValue = binder.ExistingValue;
                    bindingIndex = attributesEnd;
                    bindingSequence = attribute.SequenceField;
                }
            }
        }

        var isBooleanValue = valueIndex >= 0
            ? buffer[valueIndex].AttributeValueIsBooleanField
            : (flags & InputAttributeFlags.OmittedBooleanValue) != 0 || hasBooleanBinding;
        if (!hasBooleanBinding)
        {
            return;
        }

        if (isCheckbox && hasValueBinding && !hasCheckedAttribute)
        {
            // A later native form value, or a true value for a false binding, is not the bound value.
            if (valueIndex >= 0 && valueIndex < bindingIndex && isBooleanValue && boundValue)
            {
                checkedIndex = valueIndex;
                buffer[checkedIndex].AttributeNameField = "checked";
            }
            else if (boundValue)
            {
                // A splatted native form value must not replace the bound checked state.
                _entries.InsertExpensive(bindingIndex + 1, RenderTreeFrame.Attribute(bindingSequence, "checked", ElementBoolTrueValue));
                buffer = _entries.Buffer;
                checkedIndex = bindingIndex + 1;
                attributesEnd++;
            }

            for (var i = elementIndex + 1; i < attributesEnd; i++)
            {
                if (string.Equals(buffer[i].AttributeEventUpdatesAttributeNameField, "value", StringComparison.OrdinalIgnoreCase)
                    && IsBooleanBinding(buffer[i].AttributeValueField))
                {
                    buffer[i].AttributeEventUpdatesAttributeNameField = "checked";
                }
            }
        }

        if (hasValueBinding && checkedIndex >= 0)
        {
            // Authored and synthesized checked attributes must match across override and input-type changes.
            var checkedAttribute = buffer[checkedIndex];
            checkedAttribute.AttributeNameField = "checked";
            checkedAttribute.SequenceField = bindingSequence;
            if (checkedIndex < bindingIndex)
            {
                Array.Copy(buffer, checkedIndex + 1, buffer, checkedIndex, bindingIndex - checkedIndex);
                buffer[bindingIndex] = checkedAttribute;
            }
            else
            {
                Array.Copy(buffer, bindingIndex + 1, buffer, bindingIndex + 2, checkedIndex - bindingIndex - 1);
                buffer[bindingIndex + 1] = checkedAttribute;
            }
        }
    }

    // Internal for testing
    internal void ProcessDuplicateAttributes(int first)
    {
        Debug.Assert(_hasSeenAddMultipleAttributes);

        // When AddMultipleAttributes method has been called, we need to postprocess attributes while closing
        // the element/component. However, we also don't know the end index we should look at because it
        // will contain nested content.
        var buffer = _entries.Buffer;
        var last = _entries.Count - 1;
        ref var parent = ref buffer[first - 1];
        var omittedBooleanValueIndex = parent.FrameTypeField == RenderTreeFrameType.Element
            && (parent.ElementInputAttributeFlagsField & InputAttributeFlags.OmittedBooleanValue) != 0
            ? parent.ElementLastOmittedBooleanValueIndexField
            : int.MaxValue;

        for (var i = first; i <= last; i++)
        {
            if (buffer[i].FrameTypeField != RenderTreeFrameType.Attribute)
            {
                last = i - 1;
                break;
            }

            if (i >= omittedBooleanValueIndex && string.Equals(buffer[i].AttributeNameField, "value", StringComparison.OrdinalIgnoreCase))
            {
                // An emitted value supersedes an earlier omission even if duplicate cleanup removes it.
                parent.ElementInputAttributeFlagsField &= ~InputAttributeFlags.OmittedBooleanValue;
                omittedBooleanValueIndex = int.MaxValue;
            }
        }

        // Now that we've found the last attribute, we can iterate backwards and process duplicates.
        var seenAttributeNames = (_seenAttributeNames ??= new Dictionary<string, int>(SimplifiedStringHashComparer.Instance));
        for (var i = last; i >= first; i--)
        {
            ref var frame = ref buffer[i];
            Debug.Assert(frame.FrameTypeField == RenderTreeFrameType.Attribute, $"Frame type is {frame.FrameTypeField} at {i}");

            if (!seenAttributeNames.TryAdd(frame.AttributeNameField, i))
            {
                var index = seenAttributeNames[frame.AttributeNameField];
                if (index < i)
                {
                    // This attribute is overriding a "silent frame" where we didn't create a frame for an AddAttribute call.
                    // This is the case for a null event handler, or bool false value.
                    //
                    // We need to update our tracking, in case the attribute appeared 3 or more times.
                    seenAttributeNames[frame.AttributeNameField] = i;
                }
                else if (index > i)
                {
                    // This attribute has been overridden. For now, blank out its name to *mark* it. We'll do a pass
                    // later to wipe it out.
                    frame = default;
                }
                else
                {
                    // OK so index == i. How is that possible? Well it's possible for a "silent frame" immediately
                    // followed by setting the same attribute. Think of it this way, when we create a "silent frame"
                    // we have to track that attribute name with *some* index.
                    //
                    // The only index value we can safely use is _entries.Count (next available). This is fine because
                    // we never use these indexes to look stuff up, only for comparison.
                    //
                    // That gets you here, and there's no action to take.
                }
            }
        }

        // This is the pass where we cleanup attributes that have been wiped out.
        //
        // We copy the entries we're keeping into the earlier parts of the list (preserving order).
        //
        // Note that we iterate to the end of the list here, there might be additional frames after the attributes
        // (ref) or content) that need to move to the left.
        var offset = first;
        for (var i = first; i < _entries.Count; i++)
        {
            ref var frame = ref buffer[i];
            if (frame.FrameTypeField != RenderTreeFrameType.None)
            {
                buffer[offset++] = frame;
            }
        }

        // Clean up now unused space at the end of the list.
        var residue = _entries.Count - offset;
        for (var i = 0; i < residue; i++)
        {
            _entries.RemoveLast();
        }

        seenAttributeNames.Clear();
        _hasSeenAddMultipleAttributes = false;
    }

    // Internal for testing
    internal void TrackAttributeName(string name, bool isBooleanValue = false)
    {
        if (_lastNonAttributeFrameType == RenderTreeFrameType.Element
            && (string.Equals(name, "value", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "checked", StringComparison.OrdinalIgnoreCase)))
        {
            ref var element = ref _entries.Buffer[_openElementIndices.Peek()];
            if (string.Equals(element.ElementNameField, "input", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(name, "value", StringComparison.OrdinalIgnoreCase))
                {
                    element.ElementInputAttributeFlagsField &= ~InputAttributeFlags.OmittedBooleanValue;
                    if (isBooleanValue)
                    {
                        element.ElementInputAttributeFlagsField |= InputAttributeFlags.BooleanValue | InputAttributeFlags.OmittedBooleanValue;
                        element.ElementLastOmittedBooleanValueIndexField = _entries.Count;
                    }
                }
                else
                {
                    element.ElementInputAttributeFlagsField |= InputAttributeFlags.OmittedChecked;
                }
            }
        }

        if (!_hasSeenAddMultipleAttributes)
        {
            return;
        }

        var seenAttributeNames = (_seenAttributeNames ??= new Dictionary<string, int>(SimplifiedStringHashComparer.Instance));
        seenAttributeNames[name] = _entries.Count; // See comment in ProcessAttributes for why this is OK.
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _entries.Dispose();
    }
}
