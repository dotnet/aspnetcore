// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[UITest]
[RequiresInteractivity]
public partial class KeyTest : ScenarioTest
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    [TestMethod]
    public Task CanInsert()
        => PerformTestAsync(
            before:
            [
                new Node("orig1", "A"),
                new Node("orig2", "B"),
            ],
            after:
            [
                new Node("new1", "Inserted before") { IsNew = true },
                new Node("orig1", "A"),
                new Node("new2", "Inserted between") { IsNew = true },
                new Node("orig2", "B edited"),
                new Node("new3", "Inserted after") { IsNew = true },
            ]);

    [TestMethod]
    public Task CanDelete()
        => PerformTestAsync(
            before:
            [
                new Node("orig1", "A"), // Will delete first
                new Node("orig2", "B"),
                new Node("orig3", "C"), // Will delete in middle
                new Node("orig4", "D"),
                new Node("orig5", "E"), // Will delete at end
            ],
            after:
            [
                new Node("orig2", "B"),
                new Node("orig4", "D edited"),
            ]);

    [TestMethod]
    public Task CanInsertUnkeyed()
        => PerformTestAsync(
            before:
            [
                new Node("orig1", "A"),
                new Node("orig2", "B"),
            ],
            after:
            [
                new Node(null, "Inserted before") { IsNew = true },
                new Node("orig1", "A edited"),
                new Node(null, "Inserted between") { IsNew = true },
                new Node("orig2", "B"),
                new Node(null, "Inserted after") { IsNew = true },
            ]);

    [TestMethod]
    public Task CanDeleteUnkeyed()
        => PerformTestAsync(
            before:
            [
                new Node(null, "A"), // Will delete first
                new Node("orig2", "B"),
                new Node(null, "C"), // Will delete in middle
                new Node("orig4", "D"),
                new Node(null, "E"), // Will delete at end
            ],
            after:
            [
                new Node("orig2", "B edited"),
                new Node("orig4", "D"),
            ]);

    [TestMethod]
    public Task CanReorder()
        => PerformTestAsync(
            before:
            [
                new Node("keyA", "A",
                    new Node("keyA1", "A1"),
                    new Node("keyA2", "A2"),
                    new Node("keyA3", "A3")),
                new Node("keyB", "B",
                    new Node("keyB1", "B1"),
                    new Node("keyB2", "B2"),
                    new Node("keyB3", "B3")),
                new Node("keyC", "C",
                    new Node("keyC1", "C1"),
                    new Node("keyC2", "C2"),
                    new Node("keyC3", "C3")),
            ],
            after:
            [
                // We're implicitly verifying that all the component instances were preserved,
                // because we're not marking any with "IsNew = true"
                new Node("keyC", "C", // Rotate all three (ABC->CAB)
                    // Swap first and last
                    new Node("keyC3", "C3"),
                    new Node("keyC2", "C2 edited"),
                    new Node("keyC1", "C1")),
                new Node("keyA", "A",
                    // Swap first two
                    new Node("keyA2", "A2 edited"),
                    new Node("keyA1", "A1"),
                    new Node("keyA3", "A3")),
                new Node("keyB", "B edited",
                    // Swap last two
                    new Node("keyB1", "B1"),
                    new Node("keyB3", "B3"),
                    new Node("keyB2", "B2 edited")),
            ]);

    [TestMethod]
    public Task CanReorderInsertDeleteAndEdit_WithAndWithoutKeys()
        // This test is a complex bundle of many types of changes happening simultaneously
        => PerformTestAsync(
            before:
            [
                new Node("keyA", "A",
                    new Node("keyA1", "A1"),
                    new Node(null, "A2 unkeyed"),
                    new Node("keyA3", "A3"),
                    new Node("keyA4", "A4")),
                new Node("keyB", "B",
                    new Node(null, "B1 unkeyed"),
                    new Node("keyB2", "B2"),
                    new Node("keyB3", "B3"),
                    new Node("keyB4", "B4")),
                new Node("keyC", "C",
                    new Node("keyC1", "C1"),
                    new Node("keyC2", "C2"),
                    new Node("keyC3", "C3"),
                    new Node(null, "C4 unkeyed")),
            ],
            after:
            [
                // Swapped A and C
                new Node("keyC", "C",
                    // C1-4 were reordered
                    // C5 was inserted
                    new Node("keyC5", "C5 inserted") { IsNew = true },
                    new Node("keyC2", "C2"),
                    // C6 was inserted with no key
                    new Node(null, "C6 unkeyed inserted") { IsNew = true },
                    // C1 was edited
                    new Node("keyC1", "C1 edited"),
                    new Node("keyC3", "C3")
                    // C4 unkeyed was deleted
                    ),
                // B was deleted
                // D was inserted
                new Node("keyD", "D inserted",
                    new Node("keyB1", "D1") { IsNew = true }, // Matches an old key, but treated as new because we don't move between parents
                    new Node("keyD2", "D2") { IsNew = true },
                    new Node(null, "D3 unkeyed") { IsNew = true })
                    { IsNew = true },
                new Node("keyA", "A",
                    new Node("keyA1", "A1"),
                    // A2 (unkeyed) was edited
                    new Node(null, "A2 unkeyed edited"),
                    new Node("keyA3", "A3"),
                    // A4 was deleted
                    // A5 was inserted
                    new Node("keyA5", "A5 inserted") { IsNew = true }),
            ]);

    [TestMethod]
    public async Task CanRetainFocusWhileMovingTextBox()
    {
        await NavigateToScenarioAsync("key/reordering-focus");
        var textbox = Page.Locator(".incomplete-items .item-1 input[type=text]");
        var shuffleCount = Page.Locator("#shuffle-count");
        var textToType = "Hello there!";
        var expectedTextTyped = "";

        // Clearing the text box raises its input event, which reorders the items once
        await textbox.ClearAsync();
        await Expect(shuffleCount).ToHaveTextAsync("1");

        // On each keystroke, the boxes will be shuffled. The text will only
        // be inserted correctly if focus is retained.
        await textbox.ClickAsync();
        for (var i = 0; i < textToType.Length; i++)
        {
            var nextChar = textToType[i].ToString();
            expectedTextTyped += nextChar;

            // Send keys to whatever has focus
            await Page.Keyboard.TypeAsync(nextChar);

            // Wait for the render that reorders the items before typing the next character, so that each keystroke
            // goes to the text box after it moved
            await Expect(shuffleCount).ToHaveTextAsync((i + 2).ToString(CultureInfo.InvariantCulture));
            await Expect(textbox).ToHaveValueAsync(expectedTextTyped);
        }

        // Verify that after all this, we can still move the edited item
        // This was broken originally because of unexpected event-handling behavior
        // in Chrome (it raised events recursively)
        await Page.Locator(".incomplete-items .item-1 input[type=checkbox]").ClickAsync();
        await Expect(Page.Locator(".complete-items .item-1 input[type=text]")).ToHaveValueAsync(expectedTextTyped);
    }

    [TestMethod]
    public async Task CanUpdateCheckboxStateWhileMovingIt()
    {
        await NavigateToScenarioAsync("key/reordering-focus");
        var checkbox = Page.Locator(".item-2 input[type=checkbox]");
        var incompleteItems = Page.Locator(".incomplete-items input[type=checkbox]");
        var checkedIncompleteItems = Page.Locator(".incomplete-items input[type=checkbox]:checked");
        var completeItems = Page.Locator(".complete-items input[type=checkbox]");
        var checkedCompleteItems = Page.Locator(".complete-items input[type=checkbox]:checked");

        // Verify initial state
        await Expect(incompleteItems).ToHaveCountAsync(5);
        await Expect(checkedIncompleteItems).ToHaveCountAsync(0);
        await Expect(completeItems).ToHaveCountAsync(0);

        // Check a box; see it moves and becomes the sole checked item
        await checkbox.ClickAsync();
        await Expect(completeItems).ToHaveCountAsync(1);
        await Expect(checkbox).ToBeCheckedAsync();
        await Expect(incompleteItems).ToHaveCountAsync(4);
        await Expect(checkedIncompleteItems).ToHaveCountAsync(0);
        await Expect(checkedCompleteItems).ToHaveCountAsync(1);

        // Also uncheck it; see it moves and becomes unchecked
        await checkbox.ClickAsync();
        await Expect(completeItems).ToHaveCountAsync(0);
        await Expect(checkbox).Not.ToBeCheckedAsync();
        await Expect(incompleteItems).ToHaveCountAsync(5);
        await Expect(checkedIncompleteItems).ToHaveCountAsync(0);
    }

    private async Task PerformTestAsync(Node[] before, Node[] after)
    {
        var rootBefore = new Node(null, "root", before);
        var rootAfter = new Node(null, "root", after);

        await NavigateToScenarioAsync("key/key-cases");
        var textbox = Page.Locator("textarea");
        var updateButton = Page.Locator("button", new() { HasTextString = "Update" });

        await textbox.FillAsync(JsonSerializer.Serialize(rootBefore, JsonOptions));
        await textbox.DispatchEventAsync("change");
        await updateButton.ClickAsync();
        await ValidateRenderedOutputAsync(rootBefore, validatePreservation: false);

        await textbox.FillAsync(JsonSerializer.Serialize(rootAfter, JsonOptions));
        await textbox.DispatchEventAsync("change");
        await updateButton.ClickAsync();
        await ValidateRenderedOutputAsync(rootAfter, validatePreservation: true);
    }

    private async Task ValidateRenderedOutputAsync(Node expectedRootNode, bool validatePreservation)
    {
        // The update renders in one batch. Wait until its labels show, then read the whole tree that it rendered.
        await Expect(Page.Locator(".render-output .label")).ToHaveTextAsync(PreOrderLabels(expectedRootNode));

        var actualRootNode = await Page.Locator(".render-output > .node").EvaluateAsync<JsonElement>("""
            root => {
                const read = node => ({
                    label: node.querySelector(':scope > .label').textContent,
                    isNew: node.querySelector(':scope > .is-new').textContent === 'true',
                    children: Array.from(node.querySelectorAll(':scope > .children > .node')).map(read),
                });
                return read(root);
            }
            """);

        AssertNodesEqual(expectedRootNode, actualRootNode, validatePreservation);
    }

    private static IEnumerable<string> PreOrderLabels(Node node)
        => node.Children.SelectMany(PreOrderLabels).Prepend(node.Label);

    private static void AssertNodesEqual(Node expectedNode, JsonElement actualNode, bool validatePreservation)
    {
        Assert.AreEqual(expectedNode.Label, actualNode.GetProperty("label").GetString());

        if (validatePreservation)
        {
            Assert.AreEqual(expectedNode.IsNew, actualNode.GetProperty("isNew").GetBoolean(), $"IsNew of '{expectedNode.Label}'");
        }

        var actualChildren = actualNode.GetProperty("children").EnumerateArray().ToArray();
        Assert.AreEqual(expectedNode.Children.Length, actualChildren.Length, $"Number of children of '{expectedNode.Label}'");
        for (var i = 0; i < actualChildren.Length; i++)
        {
            AssertNodesEqual(expectedNode.Children[i], actualChildren[i], validatePreservation);
        }
    }

    private sealed class Node(string? key, string label, params Node[] children)
    {
        public string? Key { get; } = key;

        public string Label { get; } = label;

        public Node[] Children { get; } = children;

        [JsonIgnore]
        public bool IsNew { get; init; }
    }
}
