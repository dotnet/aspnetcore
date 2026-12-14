// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// Auto-pause (Microsoft.AspNetCore.Components.Server.AutoPause) waits to pause the circuit of a hidden page while a pause
/// would interrupt the user: while work goes through the circuit, while the user edits a focused element, while a video
/// plays with sound or in Picture-in-Picture, and while the page holds a Web Lock. The tests hide the page and run its
/// clock past the hidden delay (200 ms) with fake timers, then check that auto-pause waits
/// (<see cref="AssertPauseWaitsAsync"/>), or wait until the circuit pauses.
/// </summary>
[TestClass]
[RequiresCircuit]
[RepresentativeConfigurations]
[AppConfiguration("CircuitOptions:DisconnectedCircuitMaxRetained", "0")]
// The steps wait for the end of a pause in the page through the console, and on the server through the server log (see
// CircuitResumeExtensions).
[BlazorStartOption("circuit.logLevel", 2)]
[ServerLogLevel(CircuitResumeExtensions.CircuitHostCategory, LogLevel.Debug)]
public partial class AutoPauseDeferralTests : ScenarioTest
{
    private const string AutoPauseQuery = "?auto-pause-delay-ms=200";

    // The work waits for the test's server locks. A call with a large argument is a larger message than the hub accepts by
    // default.
    protected override Task ConfigureAppAsync(TestOptions options)
    {
        options.App.ConfigureTestServices(LockedAutoPauseWorkControl.Register);
        options.App.ConfigureTestServices(AllowLargeMessages);
        return Task.CompletedTask;
    }

    private static void AllowLargeMessages(IServiceCollection services)
        => services.Configure<HubOptions>(options => options.MaximumReceiveMessageSize = 10 * 1024 * 1024);

    // Work that goes through the circuit makes the circuit busy, and auto-pause waits until it's idle.
    [TestMethod]
    [DataRow("streamref-download")]
    [DataRow("inputfile-upload")]
    [DataRow("jsstream-upload")]
    [DataRow("dotnet-to-js")]
    [DataRow("large-to-js")]
    [DataRow("js-to-dotnet")]
    [DataRow("large-from-js")]
    public async Task WorkThroughCircuit_DefersPause_UntilItFinishes(string work)
    {
        await NavigateAsync("auto-pause/work", "#js-to-dotnet");
        var workLock = GetServerLock(work);
        await StartWorkAsync(work);
        await workLock.WaitUntilReachedAsync();
        await Page.WaitForFunctionAsync("() => window.autoPauseLog.at(-1) === 'busy'");

        await HideAndRunPastDelayAsync();
        await AssertPauseWaitsAsync();

        await PauseAsync(() => workLock.ReleaseAsync());
        var log = await Page.EvaluateAsync<string[]>("window.autoPauseLog");
        Assert.AreEqual("idle", log[Array.IndexOf(log, "pausing") - 1], string.Join(", ", log));
        await ShowAndResumeAsync();
    }

    // Work that the browser does outside the circuit doesn't make auto-pause wait.
    [TestMethod]
    [DataRow("anchor-blank")]
    [DataRow("anchor-download")]
    [DataRow("fetch-upload")]
    public async Task WorkOutsideCircuit_DoesNotDeferPause(string work)
    {
        await NavigateAsync("auto-pause/work", "#js-to-dotnet");
        var workLock = GetServerLock(work);
        await StartWorkAsync(work);
        await workLock.WaitUntilReachedAsync();

        await PauseAsync();
        await workLock.ReleaseAsync();
        await ShowAndResumeAsync();
    }

    // A navigation that forces a load of a download doesn't leave the page, and its circuit keeps working.
    [TestMethod]
    public async Task NavigationThatForcesLoad_ToDownload_KeepsCircuit()
    {
        await NavigateAsync("auto-pause/work", "#js-to-dotnet");
        var url = Page.Url;
        var download = GetServerLock("force-load");
        await Page.Locator("#force-load").ClickAsync();
        await download.WaitUntilReachedAsync();
        await download.ReleaseAsync();

        var call = GetServerLock("js-to-dotnet");
        await Page.Locator("#js-to-dotnet").ClickAsync();
        await call.WaitUntilReachedAsync();
        await call.ReleaseAsync();
        await Page.WaitForFunctionAsync("() => window.autoPauseLog.at(-1) === 'idle'");
        Assert.AreEqual(url, Page.Url);
    }

    [TestMethod]
    [DataRow("#native-input")]
    [DataRow("#native-textarea")]
    [DataRow("#content-editable")]
    [DataRow("#blazor-input-text")]
    [DataRow("#shadow-host #shadow-input")]
    public async Task EditedFocusedElement_DefersPause(string element)
    {
        await NavigateAsync("auto-pause/editing", "#native-input");
        await Page.Locator(element).FillAsync("abc");

        await HideAndRunPastDelayAsync();
        await AssertPauseWaitsAsync();
        await ShowWithoutPauseAsync();
    }

    // A same-origin frame's focused element counts too, also when the user clears its text. A known framework bug fails the
    // cleared row: auto-pause tracks the documents of the frames that exist when it starts, and finds new frames only when
    // the focus changes in the page's document. Rendering adds the frame later, so auto-pause has no copy of the text from
    // when the user focused it, and then treats only non-empty text as edited.
    [TestMethod]
    [DataRow("changed")]
    [DataRow("")]
    public async Task EditedFocusedElementInFrame_DefersPause(string text)
    {
        await NavigateAsync("auto-pause/editing", "#native-input");
        await Page.FrameLocator("#editable-iframe").Locator("#inner").FillAsync(text);

        await HideAndRunPastDelayAsync();
        await AssertPauseWaitsAsync();
        await ShowWithoutPauseAsync();
    }

    // An input with a value from the server is edited only when its value differs from it.
    [TestMethod]
    [DataRow("changed-value", true)]
    [DataRow("server-value", false)]
    public async Task FocusedInputWithServerValue_DefersPause_OnlyWhenChanged(string value, bool defers)
    {
        await NavigateAsync("auto-pause/editing", "#native-input");
        await Page.Locator("#server-default-input").FillAsync(value);

        await AssertDeferralAsync(defers);
    }

    // A focused element that isn't edited, or a date input, which the user edits with a picker, doesn't make auto-pause wait.
    [TestMethod]
    [DataRow("#focusable-button", null)]
    [DataRow("#content-editable", null)]
    [DataRow("#date", "2024-06-15")]
    public async Task FocusedElement_WithoutTextEdit_DoesNotDeferPause(string element, string? value)
    {
        await NavigateAsync("auto-pause/editing", "#native-input");
        if (value is null)
        {
            await Page.Locator(element).FocusAsync();
        }
        else
        {
            await Page.Locator(element).FillAsync(value);
        }

        await AssertDeferralAsync(defers: false);
    }

    // The values that the page persists come back when the circuit resumes. Nothing is focused, so the circuit pauses.
    [TestMethod]
    public async Task ResumedCircuit_RestoresControlValues()
    {
        await NavigateAsync("auto-pause/editing", "#native-input");
        await Page.Locator("#native-input").ChangeValueAsync("abc");
        await Page.Locator("#radio-a").CheckAsync();
        await Page.Locator("#checkbox").CheckAsync();
        await Page.Locator("#select").SelectOptionAsync("y");
        await Page.Locator("#range").FillAsync("75");
        await Page.Locator("#date").FillAsync("2024-01-15");
        await Page.Locator("#color").FillAsync("#ff0000");
        await Page.Locator("#persisted-upload").SetInputFilesAsync(new FilePayload { Name = "upload.txt", MimeType = "text/plain", Buffer = "x"u8.ToArray() });
        await Expect(Page.Locator("#persisted-upload-name")).ToHaveTextAsync("upload.txt");
        // Nothing focused is edited, so auto-pause doesn't wait.
        await Page.EvaluateAsync("() => document.activeElement.blur()");
        var previousRender = await Page.Locator("#editing-render").TextContentAsync();

        await PauseAsync();
        await ShowAndResumeAsync();

        await Expect(Page.Locator("#editing-render")).Not.ToHaveTextAsync(previousRender!);
        await Expect(Page.Locator("#native-input")).ToHaveValueAsync("abc");
        await Expect(Page.Locator("#radio-a")).ToBeCheckedAsync();
        await Expect(Page.Locator("#checkbox")).ToBeCheckedAsync();
        await Expect(Page.Locator("#select")).ToHaveValueAsync("y");
        await Expect(Page.Locator("#range")).ToHaveValueAsync("75");
        await Expect(Page.Locator("#date")).ToHaveValueAsync("2024-01-15");
        await Expect(Page.Locator("#color")).ToHaveValueAsync("#ff0000");
        await Expect(Page.Locator("#persisted-upload-name")).ToHaveTextAsync("upload.txt");
    }

    // Documents a use that isn't supported (see AutoPauseFileBind.razor): @bind on a file input with a persisted value. When
    // the circuit resumes, Blazor sets the input's value, and the browser rejects it.
    [TestMethod]
    public async Task Pause_BindWithPersistentStateOnFileInput_ThrowsInvalidStateError()
    {
        await NavigateAsync("auto-pause/file-bind", readyElement: null);
        await Page.Locator("#file-bind").SetInputFilesAsync(new FilePayload { Name = "upload.txt", MimeType = "text/plain", Buffer = "x"u8.ToArray() });
        await Expect(Page.Locator("#file-bind-value")).Not.ToBeEmptyAsync();

        await PauseAsync();
        await Page.SetVisibilityStateAsync(PageVisibilityState.Visible);

        await BrowserConsole.WaitForErrorAsync("There was an error applying batch");
        await BrowserConsole.WaitForErrorAsync("may only be programmatically set to the empty string");
        await ServerLog.WaitForErrorAsync("may only be programmatically set to the empty string");
    }

    [TestMethod]
    public async Task AudibleVideo_DefersPause()
    {
        await NavigateAsync("auto-pause/media", "#start-video");
        await Page.Locator("#start-video").ClickAsync();
        await Page.WaitForFunctionAsync("() => !document.getElementById('media-video').paused");

        await AssertDeferralAsync(defers: true);
    }

    [TestMethod]
    public async Task AudibleVideoInShadowRoot_DefersPause()
    {
        await NavigateAsync("auto-pause/media", "#start-video");
        await Page.Locator("#start-shadow-video").ClickAsync();
        await Page.WaitForFunctionAsync("() => autoPauseMedia.isPlayingInShadowRoot()");

        await AssertDeferralAsync(defers: true);
    }

    [TestMethod]
    public async Task MutedVideo_DoesNotDeferPause()
    {
        await NavigateAsync("auto-pause/media", "#start-video");
        await Page.Locator("#start-video").ClickAsync();
        await Page.WaitForFunctionAsync("() => !document.getElementById('media-video').paused");
        await Page.Locator("#mute-video").ClickAsync();

        await AssertDeferralAsync(defers: false);
    }

    [TestMethod]
    public async Task NoMedia_DoesNotDeferPause()
    {
        await NavigateAsync("auto-pause/media", "#start-video");

        await AssertDeferralAsync(defers: false);
    }

    // The video is paused, so only Picture-in-Picture makes auto-pause wait. Leaving it lets auto-pause pause.
    [TestMethod]
    public async Task PictureInPicture_DefersPause_UntilItCloses()
    {
        await NavigateAsync("auto-pause/media", "#start-video");
        await Page.Locator("#start-video").ClickAsync();
        await Page.WaitForFunctionAsync("() => document.getElementById('media-video').videoWidth > 0");
        await Page.Locator("#enter-pip").ClickAsync();
        await Page.WaitForFunctionAsync("() => document.pictureInPictureElement === document.getElementById('media-video')");
        await Page.Locator("#pause-video").ClickAsync();
        await Page.WaitForFunctionAsync("() => document.getElementById('media-video').paused");

        await HideAndRunPastDelayAsync();
        await AssertPauseWaitsAsync();

        await PauseAsync(() => Page.Locator("#exit-pip").ClickAsync());
        await ShowAndResumeAsync();
    }

    [TestMethod]
    public async Task WebLock_DefersPause_UntilReleased()
    {
        await NavigateAsync("auto-pause/media", "#start-video");
        await Page.Locator("#acquire-lock").ClickAsync();
        await Page.WaitForFunctionAsync("() => window.autoPauseLock === 'held'");

        await HideAndRunPastDelayAsync();
        await AssertPauseWaitsAsync();

        await PauseAsync(() => Page.Locator("#release-lock").ClickAsync());
        await ShowAndResumeAsync();
    }

    // The app's pausing handlers get a signal that aborts when the page becomes visible before the circuit pauses.
    [TestMethod]
    public async Task PausingHandlerSignal_Aborts_WhenPageBecomesVisible()
    {
        await NavigateAsync("circuit/disconnection", readyElement: null);
        await AddWaitingPausingHandlerAsync();

        await HideAndRunPastDelayAsync();
        await Page.WaitForFunctionAsync("() => window.pausingHandlerCalls.length === 1");
        Assert.IsFalse(await Page.EvaluateAsync<bool>("window.pausingHandlerCalls[0].abortedOnEntry"));

        await Page.SetVisibilityStateAsync(PageVisibilityState.Visible);
        await Page.WaitForFunctionAsync("() => window.pausingHandlerCalls[0].aborted");
        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
    }

    // A second pause from the server aborts the signal of the pausing handlers that the first one is waiting for.
    [TestMethod]
    public async Task PausingHandlerSignal_Aborts_WhenServerPausesAgain()
    {
        await NavigateAsync("circuit/server-pause", "#pause-from-server");
        await AddWaitingPausingHandlerAsync();

        await Page.Locator("#pause-from-server").ClickAsync();
        await Page.WaitForFunctionAsync("() => window.pausingHandlerCalls.length === 1");
        await Page.Locator("#pause-from-server").ClickAsync();

        await Page.WaitForFunctionAsync("() => window.pausingHandlerCalls[0].aborted");
        Assert.AreEqual("superseded by new pause request", await Page.EvaluateAsync<string>("String(window.pausingHandlerCalls[0].reason)"));
    }

    private async Task NavigateAsync(string scenario, string? readyElement)
    {
        // Fake timers, so that the test runs the page's time past the hidden delay instead of waiting for it.
        await Page.Clock.InstallAsync();
        await NavigateToScenarioAsync(scenario + AutoPauseQuery);
        if (readyElement is not null)
        {
            await Expect(Page.Locator($"{readyElement}[data-ready]")).ToBeAttachedAsync();
        }
    }

    private async Task StartWorkAsync(string work)
    {
        if (work == "inputfile-upload")
        {
            await Page.Locator("#inputfile-upload").SetInputFilesAsync(new FilePayload { Name = "upload.bin", MimeType = "application/octet-stream", Buffer = new byte[256 * 1024] });
        }
        else
        {
            await Page.Locator($"#{work}").ClickAsync();
        }
    }

    // Hides the page and runs its clock past auto-pause's hidden delay, so that auto-pause decides whether to pause.
    private async Task HideAndRunPastDelayAsync()
    {
        await Page.Clock.PauseAtAsync(DateTimeOffset.FromUnixTimeMilliseconds(await Page.EvaluateAsync<long>("Date.now()") + 100).UtcDateTime);
        await Page.SetVisibilityStateAsync(PageVisibilityState.Hidden);
        await Page.Clock.RunForAsync(1000);
        await Page.Clock.ResumeAsync();
    }

    // Auto-pause checks the page's Web Locks last, with navigator.locks.query(), before it waits for the circuit to be
    // idle and calls the pausing handlers. A query of the test returns after it, so then auto-pause either waits or has
    // called the handlers.
    private async Task AssertPauseWaitsAsync()
    {
        await Page.EvaluateAsync("async () => { await navigator.locks.query(); }");
        Assert.AreEqual(0, await Page.EvaluateAsync<int>("window.autoPauseEvents.length"), "Auto-pause started to pause the circuit.");
    }

    private async Task AssertDeferralAsync(bool defers)
    {
        if (defers)
        {
            await HideAndRunPastDelayAsync();
            await AssertPauseWaitsAsync();
            await ShowWithoutPauseAsync();
        }
        else
        {
            await PauseAsync();
            await ShowAndResumeAsync();
        }
    }

    // Waits until the circuit has paused, after hiding the page or another action that lets auto-pause pause.
    private async Task PauseAsync(Func<Task>? action = null)
    {
        await CircuitResumeExtensions.RunAndWaitForPauseAsync(BrowserConsole, ServerLog, action ?? HideAndRunPastDelayAsync);
        await Expect(Page.GetReconnectionUI()).ToBeVisibleAsync();
    }

    private async Task ShowAndResumeAsync()
    {
        await Page.RunAndWaitForCircuitResumeAsync(() => Page.SetVisibilityStateAsync(PageVisibilityState.Visible));
        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
    }

    // Becoming visible cancels the pause that auto-pause waited to start.
    private async Task ShowWithoutPauseAsync()
    {
        await Page.SetVisibilityStateAsync(PageVisibilityState.Visible);
        Assert.AreEqual(0, await Page.EvaluateAsync<int>("window.autoPauseEvents.length"));
        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
    }

    // A pausing handler that waits until its signal aborts, and records its calls in window.pausingHandlerCalls.
    private Task AddWaitingPausingHandlerAsync() => Page.EvaluateAsync("""
        () => {
            window.pausingHandlerCalls = [];
            window.autoPausePausingHandlers.push(signal => new Promise(resolve => {
                const call = { abortedOnEntry: signal.aborted, aborted: false, reason: undefined };
                window.pausingHandlerCalls.push(call);
                signal.addEventListener('abort', () => {
                    call.aborted = true;
                    call.reason = signal.reason;
                    resolve();
                });
            }));
        }
        """);
}
