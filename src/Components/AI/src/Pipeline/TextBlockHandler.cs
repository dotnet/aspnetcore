// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text;
using Microsoft.Extensions.AI;

namespace Microsoft.AspNetCore.Components.AI;

// Fallback handler: claims TextContent and accumulates it into a single block for the
// duration of a model message. It runs last so more specific handlers get first refusal.
internal sealed class TextBlockHandler : ContentBlockHandler<RichContentBlock>
{
    public override BlockMappingResult<RichContentBlock> Handle(
        BlockMappingContext context, RichContentBlock state)
    {
        TextContent? textContent = null;
        foreach (var content in context.UnhandledContents)
        {
            if (content is TextContent tc)
            {
                textContent = tc;
                break;
            }
        }

        if (textContent is null)
        {
            if (state.Id != string.Empty)
            {
                return BlockMappingResult<RichContentBlock>.Complete();
            }

            return BlockMappingResult<RichContentBlock>.Pass();
        }

        context.MarkHandled(textContent);
        var text = textContent.Text ?? string.Empty;
        state.AppendText(text);
        if (!state._hasIncrementalParagraphState && state.HasMultipleSegments)
        {
            RebuildParagraphs(state);
        }
        else
        {
            AppendParagraphText(state, text);
        }

        if (state.Id == string.Empty)
        {
            state.Id = context.Update.MessageId ?? Guid.NewGuid().ToString("N");
            return BlockMappingResult<RichContentBlock>.Emit(state, state);
        }

        return BlockMappingResult<RichContentBlock>.Update(state);
    }

    internal static void RebuildParagraphs(RichContentBlock state)
    {
        state.ResetIncrementalParagraphState();
        var rawText = state.RawText;
        if (rawText.Length == 0)
        {
            state.Content = Array.Empty<RichTextNode>();
            state._hasIncrementalParagraphState = true;
            return;
        }

        AppendParagraphText(state, rawText);
    }

    private static void AppendParagraphText(RichContentBlock state, string chunk)
    {
        state._hasIncrementalParagraphState = true;
        if (chunk.Length == 0)
        {
            return;
        }

        var start = 0;
        if (state._trailingParagraphBuffer is { Length: > 0 } buffer)
        {
            if (buffer[^1] == '\n' && chunk[0] == '\n')
            {
                FinalizeTrailingParagraph(state, buffer, buffer.Length - 1);
                start = 1;
            }
            else
            {
                var breakIndex = chunk.IndexOf("\n\n", StringComparison.Ordinal);
                if (breakIndex < 0)
                {
                    buffer.Append(chunk);
                    UpdateTrailingParagraph(state, buffer, buffer.Length);
                    return;
                }

                buffer.Append(chunk, 0, breakIndex);
                FinalizeTrailingParagraph(state, buffer, buffer.Length);
                start = breakIndex + 2;
            }
        }

        var remaining = chunk.AsSpan(start);
        while (remaining.Length > 0)
        {
            var breakIndex = remaining.IndexOf("\n\n".AsSpan(), StringComparison.Ordinal);
            if (breakIndex < 0)
            {
                var trailingBuffer = state._trailingParagraphBuffer ??= new StringBuilder();
                trailingBuffer.Append(remaining);
                UpdateTrailingParagraph(state, trailingBuffer, trailingBuffer.Length);
                break;
            }

            if (breakIndex > 0)
            {
                AddCompletedParagraph(state, remaining.Slice(0, breakIndex));
            }

            remaining = remaining.Slice(breakIndex + 2);
        }
    }

    private static void FinalizeTrailingParagraph(RichContentBlock state, StringBuilder buffer, int length)
    {
        UpdateTrailingParagraph(state, buffer, length);
        buffer.Clear();
        state._trailingTextNode = null;
    }

    private static void UpdateTrailingParagraph(RichContentBlock state, StringBuilder buffer, int length)
    {
        var trimmedLength = length;
        while (trimmedLength > 0 && buffer[trimmedLength - 1] is '\r' or '\n')
        {
            trimmedLength--;
        }

        if (trimmedLength == 0)
        {
            return;
        }

        if (state._trailingTextNode is { } existing)
        {
            if (existing.Text.Length != trimmedLength)
            {
                existing.Text = buffer.ToString(0, trimmedLength);
            }

            return;
        }

        var textNode = new TextNode(buffer.ToString(0, trimmedLength));
        state._trailingTextNode = textNode;
        AddParagraphNode(state, textNode);
    }

    private static void AddCompletedParagraph(RichContentBlock state, ReadOnlySpan<char> text)
    {
        var trimmed = text.TrimEnd("\r\n".AsSpan());
        if (trimmed.Length == 0)
        {
            return;
        }

        AddParagraphNode(state, new TextNode(trimmed.ToString()));
    }

    private static void AddParagraphNode(RichContentBlock state, TextNode textNode)
    {
        var paragraphs = state._paragraphs;
        if (paragraphs is null)
        {
            paragraphs = new List<RichTextNode>();
            state._paragraphs = paragraphs;
            state.Content = paragraphs;
        }

        var paragraph = new ParagraphNode();
        paragraph.AddChild(textNode);
        paragraphs.Add(paragraph);
    }
}
