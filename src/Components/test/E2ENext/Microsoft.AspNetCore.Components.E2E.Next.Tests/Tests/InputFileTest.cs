// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// InputFile reads files that the user selects. Playwright sets the selected files from memory, so the tests need no
// temporary files.
[UITest]
[RequiresInteractivity]
public partial class InputFileTest : ScenarioTest
{
    // The component shows the message twice, with the same ID; the Selenium test read the first.
    private ILocator ExceptionMessage => Page.Locator("#exception-message").First;

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await NavigateToScenarioAsync("input-file");
    }

    [TestMethod]
    public async Task CanUploadSingleSmallFile()
    {
        var file = TextFile("This file was uploaded to the browser and read from .NET.");
        await Page.Locator("#input-file").SetInputFilesAsync(file);
        await AssertFileAsync(file);
    }

    [TestMethod]
    public async Task CanUploadSingleLargeFile()
    {
        var content = new StringBuilder();
        for (var i = 0; i < 1024 * 1024; i++)
        {
            content.Append((i % 10).ToString(CultureInfo.InvariantCulture));
        }

        var file = TextFile(content.ToString());
        await Page.Locator("#input-file").SetInputFilesAsync(file);
        await AssertFileAsync(file);
    }

    [TestMethod]
    public async Task CanUploadMultipleFiles()
    {
        var files = Enumerable.Range(1, 3).Select(i => TextFile($"Contents of file {i}.")).ToArray();
        await Page.Locator("#input-file").SetInputFilesAsync(files);
        foreach (var file in files)
        {
            await AssertFileAsync(file);
        }
    }

    [TestMethod]
    public async Task CanUploadAndConvertImageFile()
    {
        await Expect(Page.Locator("#image-status")).ToHaveTextAsync("ready");
        var base64 = await Page.EvaluateAsync<string>("""
            () => {
              const canvas = document.createElement('canvas');
              const image = document.getElementById('image-source');
              canvas.width = image.naturalWidth;
              canvas.height = image.naturalHeight;
              canvas.getContext('2d').drawImage(image, 0, 0, image.naturalWidth, image.naturalHeight);
              return canvas.toDataURL().split(',').pop();
            }
            """);

        await Page.Locator("#input-image").SetInputFilesAsync(new FilePayload
        {
            Name = $"{Guid.NewGuid():N}.png",
            MimeType = "image/png",
            Buffer = Convert.FromBase64String(base64),
        });

        // The component converts the image to 480x480.
        var uploaded = Page.Locator("#image-uploaded");
        await Expect(uploaded).ToHaveAttributeAsync("src", new System.Text.RegularExpressions.Regex("^data:image"));
        await uploaded.EvaluateAsync("image => image.decode()");
        Assert.AreEqual(480, await uploaded.EvaluateAsync<int>("image => image.naturalWidth"));
        Assert.AreEqual(480, await uploaded.EvaluateAsync<int>("image => image.naturalHeight"));
    }

    [TestMethod]
    public async Task ThrowsWhenTooManyFilesAreSelected()
    {
        await Page.Locator("#max-allowed-files").ChangeValueAsync("1");
        await Page.Locator("#input-file").SetInputFilesAsync(new[] { TextFile("This is file 1."), TextFile("This is file 2.") });
        await Expect(ExceptionMessage).ToHaveTextAsync("The maximum number of files accepted is 1, but 2 were supplied.");
    }

    [TestMethod]
    public async Task ThrowsWhenOversizedFileIsSelected()
    {
        await Page.Locator("#max-file-size").ChangeValueAsync("10");
        await Page.Locator("#input-file").SetInputFilesAsync(TextFile("This file is over 10 bytes long."));
        await Expect(ExceptionMessage).ToHaveTextAsync("Supplied file with size 32 bytes exceeds the maximum of 10 bytes.");
    }

    [TestMethod]
    public async Task CanClearFilesByInvokingCancelEvent()
    {
        var file = TextFile("This is a test file.");
        await Page.Locator("#input-file").SetInputFilesAsync(file);
        await Expect(Page.Locator($"[id='file-{file.Name}']")).ToBeVisibleAsync();
        await Expect(Page.Locator("#file-count")).ToHaveTextAsync("1");

        await Page.Locator("#input-file").DispatchEventAsync("cancel");

        await Expect(Page.Locator("#file-count")).ToHaveTextAsync("0");
    }

    private static FilePayload TextFile(string text)
        => new() { Name = $"{Guid.NewGuid():N}.txt", MimeType = "text/plain", Buffer = Encoding.ASCII.GetBytes(text) };

    private async Task AssertFileAsync(FilePayload file)
    {
        var container = Page.Locator($"[id='file-{file.Name}']");
        await Expect(container.Locator("#file-name")).Not.ToBeEmptyAsync();
        await Expect(container.Locator("#file-last-modified")).Not.ToBeEmptyAsync();
        Assert.IsTrue(DateTimeOffset.TryParse(await container.Locator("#file-last-modified").TextContentAsync(), CultureInfo.InvariantCulture, out _));
        await Expect(container.Locator("#file-size")).ToHaveTextAsync(file.Buffer.Length.ToString(CultureInfo.InvariantCulture));
        await Expect(container.Locator("#file-content-type")).ToHaveTextAsync("text/plain");
        await Expect(container.Locator("#file-content")).ToHaveTextAsync(Encoding.ASCII.GetString(file.Buffer));
    }
}
