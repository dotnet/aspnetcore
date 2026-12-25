// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Extensions.AI;

namespace Microsoft.AspNetCore.Components.AI.Tests.Pipeline;

public class TextBlockHandlerParagraphTests
{
    [Fact]
    public void RebuildParagraphs_SingleText_OneParagraph()
    {
        var block = new RichContentBlock();
        block.AppendText("Hello world");

        TextBlockHandler.RebuildParagraphs(block);

        Assert.Equal("Hello world", GetParagraphText(Assert.Single(block.Content)));
    }

    [Fact]
    public void RebuildParagraphs_TwoParagraphs()
    {
        var block = new RichContentBlock();
        block.AppendText("First\n\nSecond");

        TextBlockHandler.RebuildParagraphs(block);

        Assert.Equal(["First", "Second"], block.Content.Select(GetParagraphText));
    }

    [Fact]
    public void RebuildParagraphs_TrailingDoubleNewline_NoEmptyParagraph()
    {
        var block = new RichContentBlock();
        block.AppendText("Hello\n\n");

        TextBlockHandler.RebuildParagraphs(block);

        Assert.Equal("Hello", GetParagraphText(Assert.Single(block.Content)));
    }

    [Fact]
    public void RebuildParagraphs_ConsecutiveBlankLines_NoEmptyParagraph()
    {
        var block = new RichContentBlock();
        block.AppendText("First\n\n\n\nSecond");

        TextBlockHandler.RebuildParagraphs(block);

        Assert.Equal(["First", "Second"], block.Content.Select(GetParagraphText));
    }

    [Fact]
    public void RebuildParagraphs_EmptyText_NoParagraphs()
    {
        var block = new RichContentBlock();

        TextBlockHandler.RebuildParagraphs(block);

        Assert.Empty(block.Content);
    }

    [Fact]
    public void RebuildParagraphs_SingleNewline_StaysInSameParagraph()
    {
        var block = new RichContentBlock();
        block.AppendText("First\nSecond");

        TextBlockHandler.RebuildParagraphs(block);

        Assert.Equal("First\nSecond", GetParagraphText(Assert.Single(block.Content)));
    }

    [Fact]
    public void Handle_StreamedUpdateToTrailingParagraph_PreservesPriorParagraphNodes()
    {
        var handler = new TextBlockHandler();
        var state = new RichContentBlock();

        handler.Handle(CreateTextContext("First paragraph\n\nSecond "), state);
        var firstParagraph = state.Content[0];

        handler.Handle(CreateTextContext("paragraph"), state);

        Assert.Same(firstParagraph, state.Content[0]);
        Assert.Equal(["First paragraph", "Second paragraph"], state.Content.Select(GetParagraphText));
    }

    [Fact]
    public void Handle_SplitDoubleNewlineAcrossUpdates_SplitsParagraphsAndPreservesFirst()
    {
        var handler = new TextBlockHandler();
        var state = new RichContentBlock();

        handler.Handle(CreateTextContext("First\n"), state);
        var firstParagraph = Assert.Single(state.Content);
        Assert.Equal("First", GetParagraphText(firstParagraph));

        handler.Handle(CreateTextContext("\nSecond"), state);

        Assert.Equal(2, state.Content.Count);
        Assert.Same(firstParagraph, state.Content[0]);
        Assert.Equal(["First", "Second"], state.Content.Select(GetParagraphText));
    }

    [Fact]
    public void Handle_SplitCarriageReturnAndDoubleNewline_TrimsAndSplitsCorrectly()
    {
        var handler = new TextBlockHandler();
        var state = new RichContentBlock();

        handler.Handle(CreateTextContext("First\r"), state);
        var firstParagraph = Assert.Single(state.Content);

        handler.Handle(CreateTextContext("\n"), state);
        handler.Handle(CreateTextContext("\nSecond"), state);

        Assert.Same(firstParagraph, state.Content[0]);
        Assert.Equal(["First", "Second"], state.Content.Select(GetParagraphText));
    }

    [Fact]
    public void Handle_SingleNewlineFollowedByText_StaysInSameParagraph()
    {
        var handler = new TextBlockHandler();
        var state = new RichContentBlock();

        handler.Handle(CreateTextContext("First\n"), state);
        var paragraph = Assert.Single(state.Content);
        Assert.Equal("First", GetParagraphText(paragraph));

        handler.Handle(CreateTextContext("Second"), state);

        Assert.Same(paragraph, Assert.Single(state.Content));
        Assert.Equal("First\nSecond", GetParagraphText(paragraph));
    }

    [Fact]
    public void Handle_ConsecutiveBlankLinesSplitAcrossUpdates_NoEmptyParagraph()
    {
        var handler = new TextBlockHandler();
        var state = new RichContentBlock();

        handler.Handle(CreateTextContext("First\n"), state);
        handler.Handle(CreateTextContext("\n\n"), state);
        handler.Handle(CreateTextContext("\nSecond"), state);

        Assert.Equal(["First", "Second"], state.Content.Select(GetParagraphText));
    }

    [Fact]
    public void Handle_LeadingBlankLinesSplitAcrossUpdates_NoEmptyParagraph()
    {
        var handler = new TextBlockHandler();
        var state = new RichContentBlock();

        handler.Handle(CreateTextContext("\n"), state);
        Assert.Empty(state.Content);

        handler.Handle(CreateTextContext("\nHello"), state);

        Assert.Equal("Hello", GetParagraphText(Assert.Single(state.Content)));
    }

    [Fact]
    public void Handle_CharByCharStreaming_MatchesRebuildParagraphs()
    {
        const string input = "\n\nFirst\r\nline\n\n\n\nSecond\r\n\r\ncontinued\n\nThird\n";
        var handler = new TextBlockHandler();
        var streamed = new RichContentBlock();

        foreach (var ch in input)
        {
            handler.Handle(CreateTextContext(ch.ToString()), streamed);
        }

        var rebuilt = new RichContentBlock();
        rebuilt.AppendText(input);
        TextBlockHandler.RebuildParagraphs(rebuilt);

        Assert.Equal(rebuilt.Content.Select(GetParagraphText), streamed.Content.Select(GetParagraphText));
    }

    [Fact]
    public void Handle_AllTwoAndThreeWaySplitsWithEmptyChunks_MatchesRebuildParagraphs()
    {
        const string input = "\r\n\nFirst\r\nline\n\n\n\nSecond\r\n\r\n\n\nThird\r\n";

        var expectedBlock = new RichContentBlock();
        expectedBlock.AppendText(input);
        TextBlockHandler.RebuildParagraphs(expectedBlock);
        var expected = expectedBlock.Content.Select(GetParagraphText).ToArray();

        for (var i = 0; i <= input.Length; i++)
        {
            for (var j = i; j <= input.Length; j++)
            {
                var handler = new TextBlockHandler();
                var streamed = new RichContentBlock();

                handler.Handle(CreateTextContext(input[..i]), streamed);
                handler.Handle(CreateTextContext(string.Empty), streamed);
                handler.Handle(CreateTextContext(input[i..j]), streamed);
                handler.Handle(CreateTextContext(input[j..]), streamed);

                Assert.Equal(expected, streamed.Content.Select(GetParagraphText));
                Assert.Equal(input, streamed.RawText);
            }
        }
    }

    private static BlockMappingContext CreateTextContext(string text)
        => new(new ChatResponseUpdate
        {
            MessageId = "msg-1",
            Role = ChatRole.Assistant,
            Contents = [new TextContent(text)],
        });

    private static string GetParagraphText(RichTextNode node)
    {
        var paragraph = Assert.IsType<ParagraphNode>(node);
        return Assert.IsType<TextNode>(Assert.Single(paragraph.Children)).Text;
    }
}
