// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Components.TestServer.RazorComponents;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure.ServerFixtures;
using Microsoft.AspNetCore.E2ETesting;
using OpenQA.Selenium;
using TestServer;
using Xunit.Abstractions;

namespace Microsoft.AspNetCore.Components.E2ETest.ServerExecutionTests;

public class AutoPauseEnhancedNavigationTests : AutoPauseTestBase<App>
{
    public AutoPauseEnhancedNavigationTests(
        BrowserFixture browserFixture,
        BasicTestAppServerSiteFixture<RazorComponentEndpointsStartup<App>> serverFixture,
        ITestOutputHelper output)
        : base(browserFixture, serverFixture, output)
    {
        serverFixture.AdditionalArguments.AddRange("--DisableReconnectionCache", "true");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AutoPause_StartsWhenInteractiveServerStartsAfterEnhancedNavigation(bool streaming)
    {
        Navigate("/subdir/persistent-state/auto-pause-enhanced-navigation-landing");
        var htmlElement = Browser.Exists(By.TagName("html"));

        var linkId = streaming ? "navigate-to-streaming-auto-pause" : "navigate-to-auto-pause";
        Browser.Exists(By.Id(linkId)).Click();
        Browser.Exists(By.Id("increment-persistent-counter-count"));
        Browser.False(() => htmlElement.IsStale());

        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        Browser.Exists(By.Id("increment-non-persisted-counter")).Click();
        Browser.Equal("6", () => Browser.Exists(By.Id("non-persisted-counter")).Text);

        SetVisibility("hidden");
        WaitForPausedUI();

        SetVisibility("visible");
        WaitForResumedUI();

        Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        Browser.Equal("0", () => Browser.Exists(By.Id("non-persisted-counter")).Text);
        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("2", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
    }

    [Fact]
    public void AutoPause_DoesNotResumeDisposedCircuitAfterEnhancedNavigation()
    {
        Navigate("/subdir/persistent-state/server-pause?auto-pause=true&auto-pause-delay-ms=200&circuit-inactivity-timeout-ms=5000");
        var htmlElement = Browser.Exists(By.TagName("html"));
        Browser.NotEqual("", () => Browser.Exists(By.Id("circuit-id")).Text);
        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);

        // Chrome drains its browser log when read, isolating errors from this navigation.
        Browser.GetBrowserLogs(LogLevel.Severe);
        var js = (IJavaScriptExecutor)Browser;
        js.ExecuteScript("""
            window.resumeAttempts = 0;
            window.visibilityChanges = [];
            const resumeCircuit = Blazor.resumeCircuit;
            Blazor.resumeCircuit = (...args) => {
                window.resumeAttempts++;
                return resumeCircuit(...args);
            };
            document.addEventListener('visibilitychange', () => window.visibilityChanges.push(document.visibilityState));
            """);

        Browser.Exists(By.Id("navigate-to-static-auto-pause")).Click();
        Browser.Equal("static", () => Browser.Exists(By.Id("execution-mode")).Text);
        Browser.False(() => htmlElement.IsStale());

        WithHiddenTab(hiddenJs =>
        {
            Browser.Equal("block", () => hiddenJs.ExecuteScript(
                "return window.testWindow.getComputedStyle(window.testWindow.document.getElementById('components-reconnect-modal')).display;"));
            Browser.True(() => (bool)hiddenJs.ExecuteScript(
                "return window.testWindow.performance.getEntriesByType('resource').some(entry => entry.name.includes('/_blazor/disconnect'));"),
                TimeSpan.FromSeconds(30));
        });

        Browser.True(() => (bool)js.ExecuteScript("return window.visibilityChanges.at(-1) === 'visible';"));
        Browser.Equal("static", () => Browser.Exists(By.Id("execution-mode")).Text);
        WaitForResumedUI();
        Assert.Equal(0L, js.ExecuteScript("return window.resumeAttempts;"));
        Assert.DoesNotContain(Browser.GetBrowserLogs(LogLevel.Severe),
            entry => entry.Message.Contains("The circuit associated with this dispatcher is no longer available", StringComparison.Ordinal));

        Browser.Exists(By.Id("navigate-to-auto-pause")).Click();
        Browser.NotEqual("", () => Browser.Exists(By.Id("circuit-id")).Text);
        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        Browser.False(() => htmlElement.IsStale());

        WithHiddenTab(hiddenJs => Browser.Equal("block", () => hiddenJs.ExecuteScript(
            "return window.testWindow.getComputedStyle(window.testWindow.document.getElementById('components-reconnect-modal')).display;")));
        WaitForResumedUI();
        Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("2", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PausedCircuitDisposal_DoesNotReportConnectionUp(bool delegateToDefaultHandler)
    {
        Navigate("/subdir/persistent-state/server-pause?suppress-autostart");
        var htmlElement = Browser.Exists(By.TagName("html"));
        var js = (IJavaScriptExecutor)Browser;
        js.ExecuteScript("""
            window.retirement = { connected: true, paused: false, up: 0, closed: 0 };
            const delegateToDefaultHandler = arguments[0];
            const handler = {
                onConnectionDown: (...args) => {
                    retirement.connected = false;
                    retirement.paused = true;
                    if (delegateToDefaultHandler) {
                        Blazor.defaultReconnectionHandler.onConnectionDown(...args);
                    } else {
                        let modal = document.getElementById('components-reconnect-modal');
                        if (!modal) {
                            modal = document.createElement('div');
                            modal.id = 'components-reconnect-modal';
                            document.body.appendChild(modal);
                        }
                        modal.style.display = 'block';
                    }
                },
                onConnectionUp: () => {
                    retirement.connected = true;
                    retirement.up++;
                    if (delegateToDefaultHandler) {
                        Blazor.defaultReconnectionHandler.onConnectionUp();
                    } else {
                        document.getElementById('components-reconnect-modal').style.display = 'none';
                    }
                }
            };
            Blazor.start({
                ssr: { circuitInactivityTimeoutMs: 2000 },
                circuit: {
                    reconnectionHandler: handler,
                    circuitHandlers: [{
                        onCircuitClosed: () => {
                            retirement.closed++;
                            retirement.paused = false;
                            if (!delegateToDefaultHandler) {
                                document.getElementById('components-reconnect-modal').style.display = 'none';
                            }
                        }
                    }]
                }
            });
            """, delegateToDefaultHandler);
        Browser.NotEqual("", () => Browser.Exists(By.Id("circuit-id")).Text);
        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        Browser.GetBrowserLogs(LogLevel.Severe);

        Assert.True((bool)js.ExecuteAsyncScript("""
            const callback = arguments[arguments.length - 1];
            Blazor.pauseCircuit().then(callback);
            """));
        WaitForPausedUI();
        Assert.True((bool)js.ExecuteAsyncScript("""
            const callback = arguments[arguments.length - 1];
            Blazor.resumeCircuit().then(callback);
            """));
        WaitForResumedUI();
        Assert.Equal(1L, js.ExecuteScript("return retirement.up;"));
        Assert.True((bool)js.ExecuteScript("return retirement.connected;"));
        Assert.False((bool)js.ExecuteScript("return retirement.paused;"));
        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("2", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        js.ExecuteScript("retirement.up = 0; retirement.closed = 0;");

        Browser.Exists(By.Id("navigate-to-static-auto-pause")).Click();
        Browser.Equal("static", () => Browser.Exists(By.Id("execution-mode")).Text);
        Assert.True((bool)js.ExecuteAsyncScript("""
            const callback = arguments[arguments.length - 1];
            Blazor.pauseCircuit().then(callback);
            """));
        WaitForPausedUI();
        Browser.Equal(1L, () => js.ExecuteScript("return retirement.closed;"));

        Assert.Equal(0L, js.ExecuteScript("return retirement.up;"));
        Assert.False((bool)js.ExecuteScript("return retirement.connected;"));
        Assert.False((bool)js.ExecuteScript("return retirement.paused;"));
        WaitForResumedUI();
        Browser.False(() => htmlElement.IsStale());
        Assert.Empty(Browser.GetBrowserLogs(LogLevel.Severe));
    }

    [Fact]
    public void AutoPause_PausesReplacementAfterAbortedPauseDeferralCompletes()
    {
        Navigate("/subdir/persistent-state/server-pause?auto-pause=true&auto-pause-delay-ms=200&suppress-autostart");
        var htmlElement = Browser.Exists(By.TagName("html"));
        var js = (IJavaScriptExecutor)Browser;
        js.ExecuteScript("""
            const gate = Promise.withResolvers();
            window.pauseDeferral = { entered: false, aborted: false, settled: false, disposed: false, release: gate.resolve };
            Blazor._internal.circuitEvents.addEventListener('disposed', () => pauseDeferral.disposed = true, { once: true });
            Blazor.start({
                ssr: { circuitInactivityTimeoutMs: 200 },
                circuit: {
                    circuitHandlers: [{
                        onCircuitPausing: async signal => {
                            if (!pauseDeferral.entered) {
                                pauseDeferral.entered = true;
                                signal.addEventListener('abort', () => pauseDeferral.aborted = true, { once: true });
                                await gate.promise;
                                pauseDeferral.settled = true;
                            }
                        }
                    }]
                }
            });
            """);
        Browser.NotEqual("", () => Browser.Exists(By.Id("circuit-id")).Text);
        var originalCircuitId = Browser.Exists(By.Id("circuit-id")).Text;
        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        Browser.GetBrowserLogs(LogLevel.Severe);

        WithHiddenTab(hiddenJs =>
        {
            Browser.True(() => (bool)hiddenJs.ExecuteScript("return window.testWindow.pauseDeferral.entered;"));
            hiddenJs.ExecuteScript("window.testWindow.document.getElementById('navigate-to-static-auto-pause').click();");
            Browser.True(() => (bool)hiddenJs.ExecuteScript("return window.testWindow.pauseDeferral.disposed;"));
            hiddenJs.ExecuteScript("window.testWindow.document.getElementById('navigate-to-auto-pause').click();");
            Browser.True(() => (bool)hiddenJs.ExecuteScript("""
                const id = window.testWindow.document.getElementById('circuit-id')?.textContent;
                return !!id && id !== arguments[0];
                """, originalCircuitId));
        });

        Browser.False(() => htmlElement.IsStale());
        Assert.True((bool)js.ExecuteScript("return pauseDeferral.aborted && !pauseDeferral.settled;"));
        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);

        WithHiddenTab(hiddenJs =>
        {
            hiddenJs.ExecuteScript("window.testWindow.pauseDeferral.release();");
            Browser.True(() => (bool)hiddenJs.ExecuteScript("return window.testWindow.pauseDeferral.settled;"));
            Browser.True(() => (bool)hiddenJs.ExecuteScript("""
                const modal = window.testWindow.document.getElementById('components-reconnect-modal');
                return !!modal && window.testWindow.getComputedStyle(modal).display === 'block';
                """));
        });

        WaitForResumedUI();
        Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("2", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        Assert.Empty(Browser.GetBrowserLogs(LogLevel.Severe));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CircuitReplacement_RemainsInteractiveAfterOldResumeTransportCloses(bool completeHandshake)
    {
        Navigate("/subdir/persistent-state/server-pause?suppress-autostart");
        var htmlElement = Browser.Exists(By.TagName("html"));
        var js = (IJavaScriptExecutor)Browser;
        js.ExecuteScript("""
            const completeHandshake = arguments[0];
            const gate = Promise.withResolvers();
            window.transportProbe = { negotiations: 0, connections: 0, entered: false, disposed: false, opened: 0, closed: false, stopped: false, resumeRequests: 0, release: gate.resolve };
            const originalFetch = window.fetch;
            window.fetch = async (...args) => {
                if (!completeHandshake && String(args[0]).includes('/_blazor/negotiate') && ++transportProbe.negotiations === 2) {
                    transportProbe.entered = true;
                    await gate.promise;
                }
                return originalFetch(...args);
            };
            Blazor._internal.circuitEvents.addEventListener('disposed', () => transportProbe.disposed = true, { once: true });
            Blazor.start({
                ssr: { circuitInactivityTimeoutMs: 5000 },
                circuit: {
                    circuitHandlers: [{ onCircuitOpened: () => transportProbe.opened++ }],
                    configureSignalR: builder => {
                        const build = builder.build.bind(builder);
                        builder.build = () => {
                            const connection = build();
                            if (++transportProbe.connections === 2) {
                                const invoke = connection.invoke.bind(connection);
                                connection.invoke = (method, ...args) => {
                                    if (method === 'ResumeCircuit') {
                                        transportProbe.resumeRequests++;
                                    }
                                    return invoke(method, ...args);
                                };
                                if (completeHandshake) {
                                    const start = connection.start.bind(connection);
                                    connection.start = async () => {
                                        // Hold Blazor's observation of startup only after the real hub handshake.
                                        await start();
                                        transportProbe.entered = true;
                                        await gate.promise;
                                    };
                                }
                                const stop = connection.stop.bind(connection);
                                connection.stop = async () => {
                                    if (completeHandshake) {
                                        await gate.promise;
                                    }
                                    await stop();
                                    transportProbe.stopped = true;
                                };
                                connection.onclose(() => transportProbe.closed = true);
                            }
                            return connection;
                        };
                    }
                }
            });
            """, completeHandshake);
        Browser.NotEqual("", () => Browser.Exists(By.Id("circuit-id")).Text);
        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        Browser.GetBrowserLogs(LogLevel.Severe);

        Browser.Exists(By.Id("navigate-to-static-auto-pause")).Click();
        Browser.Equal("static", () => Browser.Exists(By.Id("execution-mode")).Text);
        Assert.True((bool)js.ExecuteAsyncScript("""
            const callback = arguments[arguments.length - 1];
            Blazor.pauseCircuit().then(callback);
            """));
        js.ExecuteScript("""
            Blazor.resumeCircuit().then(result => {
                transportProbe.resumeResult = result;
                if (!result) {
                    location.reload();
                }
            });
            """);
        Browser.True(() => (bool)js.ExecuteScript("return transportProbe.entered;"));
        Browser.True(() => (bool)js.ExecuteScript("return transportProbe.disposed;"));
        Browser.Exists(By.Id("navigate-to-auto-pause")).Click();
        Browser.Exists(By.Id("increment-persistent-counter-count"));

        try
        {
            Browser.Equal(2L, () => js.ExecuteScript("return transportProbe.opened;"));
            Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
            Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        }
        finally
        {
            js.ExecuteScript("transportProbe.release();");
        }

        Browser.True(() => (bool)js.ExecuteScript("return transportProbe.stopped;"));
        Browser.True(() => (bool)js.ExecuteScript("return transportProbe.resumeResult === true;"));
        Assert.Equal(0L, js.ExecuteScript("return transportProbe.resumeRequests;"));
        Assert.Equal(completeHandshake, (bool)js.ExecuteScript("return transportProbe.closed;"));
        Browser.NotEqual("", () => Browser.Exists(By.Id("circuit-id")).Text);
        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("2", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        Browser.False(() => htmlElement.IsStale());
        Assert.Empty(Browser.GetBrowserLogs(LogLevel.Severe));
    }

    [Fact]
    public void CircuitReplacement_ContinuesWhenActivityListenerThrowsDuringRetirement()
    {
        Navigate("/subdir/persistent-state/auto-pause-jsinterop?suppress-autostart");
        var htmlElement = Browser.Exists(By.TagName("html"));
        var js = (IJavaScriptExecutor)Browser;
        js.ExecuteScript("""
            window.retirementProbe = { busy: false, armed: false, threw: false, stopped: false, closed: false, disconnectStatus: 0 };
            const originalFetch = window.fetch;
            window.fetch = (...args) => {
                const request = originalFetch(...args);
                if (String(args[0]).includes('/autopause-test/js-gate/')) {
                    retirementProbe.gateEntered = true;
                }
                if (args[0] === '_blazor/disconnect') {
                    return request.then(response => {
                        retirementProbe.disconnectStatus = response.status;
                        return response;
                    });
                }
                return request;
            };
            const listener = event => {
                retirementProbe.busy = event.busy;
                if (!event.busy && retirementProbe.armed) {
                    retirementProbe.threw = true;
                    Blazor.removeEventListener('circuitactivitychanged', listener);
                    throw new Error('retirement activity listener failed');
                }
            };
            Blazor.start({
                ssr: { circuitInactivityTimeoutMs: 200 },
                circuit: {
                    circuitHandlers: [{ onCircuitClosed: () => retirementProbe.closed = true }],
                    configureSignalR: builder => {
                        const build = builder.build.bind(builder);
                        builder.build = () => {
                            const connection = build();
                            const stop = connection.stop.bind(connection);
                            connection.stop = () => {
                                retirementProbe.stopped = true;
                                return stop();
                            };
                            return connection;
                        };
                    }
                }
            });
            Blazor.addEventListener('circuitactivitychanged', listener);
            """);
        Browser.Exists(By.Id("render-mode-interactive"));
        var token = Browser.Exists(By.Id("dotnet-to-js-button")).GetAttribute("data-token");
        Browser.GetBrowserLogs(LogLevel.Severe);

        try
        {
            Browser.Exists(By.Id("dotnet-to-js-button")).Click();
            Browser.True(() => (bool)js.ExecuteScript("return retirementProbe.gateEntered && retirementProbe.busy;"));
            js.ExecuteScript("""
                retirementProbe.armed = true;
                Blazor.navigateTo('persistent-state/auto-pause-enhanced-navigation-landing');
                """);
            Browser.Equal("static", () => Browser.Exists(By.Id("execution-mode")).Text);
            Browser.True(() => (bool)js.ExecuteScript("return retirementProbe.threw && retirementProbe.stopped && retirementProbe.closed;"));
            Browser.Equal(200L, () => js.ExecuteScript("return retirementProbe.disconnectStatus;"));
            Assert.Contains(Browser.GetBrowserLogs(LogLevel.Severe),
                entry => entry.Message.Contains("Failed to notify circuit activity listeners during retirement: Error: retirement activity listener failed", StringComparison.Ordinal));

            Browser.Exists(By.Id("navigate-to-auto-pause")).Click();
            Browser.NotEqual("", () => Browser.Exists(By.Id("circuit-id")).Text);
            Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
            Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
            Browser.False(() => htmlElement.IsStale());
        }
        finally
        {
            Assert.True((bool)js.ExecuteAsyncScript("""
                const callback = arguments[arguments.length - 1];
                fetch(`/subdir/autopause-test/release/${arguments[0]}`, { method: 'POST' })
                    .then(response => callback(response.ok), () => callback(false));
                """, token));
        }
    }

    [Fact]
    public void CircuitReplacement_DisconnectsResumedCircuitWhenCompletionArrivesAfterRetirement()
    {
        Navigate("/subdir/persistent-state/server-pause?suppress-autostart");
        var js = (IJavaScriptExecutor)Browser;
        js.ExecuteScript("""
            window.resumeProbe = { connections: 0, disposed: false, stopped: false, held: false, disconnects: [] };
            const originalFetch = window.fetch;
            window.fetch = (...args) => {
                const request = originalFetch(...args);
                if (args[0] === '_blazor/disconnect' && args[1]?.body instanceof FormData) {
                    const id = args[1].body.get('circuitId');
                    return request.then(response => {
                        resumeProbe.disconnects.push({ id, status: response.status });
                        return response;
                    });
                }
                return request;
            };
            Blazor._internal.circuitEvents.addEventListener('disposed', () => resumeProbe.disposed = true, { once: true });
            Blazor.start({
                ssr: { circuitInactivityTimeoutMs: 5000 },
                circuit: {
                    configureSignalR: builder => {
                        builder.withUrl('_blazor', { transport: 1 });
                        const build = builder.build.bind(builder);
                        builder.build = () => {
                            const connection = build();
                            if (++resumeProbe.connections === 1) {
                                const savedState = Promise.withResolvers();
                                const on = connection.on.bind(connection);
                                connection.on = (method, handler) => {
                                    if (method === 'JS.SavePersistedState') {
                                        on(method, (...args) => {
                                            const result = handler(...args);
                                            if (result === true) {
                                                resumeProbe.stateSaved = true;
                                                savedState.resolve();
                                            }
                                            return result;
                                        });
                                    } else {
                                        on(method, handler);
                                    }
                                };
                                const invoke = connection.invoke.bind(connection);
                                connection.invoke = async (method, ...args) => {
                                    const result = await invoke(method, ...args);
                                    if (method === 'PauseCircuit' && result) {
                                        await savedState.promise;
                                    }
                                    return result;
                                };
                            } else if (resumeProbe.connections === 2) {
                                const start = connection.start.bind(connection);
                                connection.start = async () => {
                                    await start();
                                    const socket = connection.connection.transport._webSocket;
                                    const receive = socket.onmessage;
                                    let heldMessage;
                                    let released = false;
                                    socket.onmessage = event => {
                                        if (!released && resumeProbe.invocationId !== undefined) {
                                            const completion = connection._protocol.parseMessages(event.data, connection._logger)
                                                .find(message => message.type === 3 && message.invocationId === resumeProbe.invocationId);
                                            if (completion) {
                                                resumeProbe.circuitId = completion.result;
                                                heldMessage = event;
                                                resumeProbe.held = true;
                                                return;
                                            }
                                        }
                                        receive.call(socket, event);
                                    };
                                    resumeProbe.release = () => {
                                        released = true;
                                        socket.onmessage.call(socket, heldMessage);
                                    };
                                };
                                const invoke = connection.invoke.bind(connection);
                                connection.invoke = (method, ...args) => {
                                    if (method === 'ResumeCircuit') {
                                        resumeProbe.invocationId = String(connection._invocationId);
                                    }
                                    return invoke(method, ...args);
                                };
                                const stop = connection.stop.bind(connection);
                                connection.stop = () => {
                                    resumeProbe.stopped = true;
                                    return stop();
                                };
                            }
                            return connection;
                        };
                    }
                }
            });
            """);
        Browser.NotEqual("", () => Browser.Exists(By.Id("circuit-id")).Text);
        Browser.Exists(By.Id("navigate-to-static-auto-pause")).Click();
        Browser.Equal("static", () => Browser.Exists(By.Id("execution-mode")).Text);
        Assert.True((bool)js.ExecuteAsyncScript("""
            const callback = arguments[arguments.length - 1];
            Blazor.pauseCircuit().then(callback);
            """));
        Assert.True((bool)js.ExecuteScript("return resumeProbe.stateSaved;"));
        js.ExecuteScript("Blazor.resumeCircuit();");
        Browser.True(() => (bool)js.ExecuteScript("return resumeProbe.held && !!resumeProbe.circuitId;"));
        Browser.True(() => (bool)js.ExecuteScript("return resumeProbe.disposed;"));

        try
        {
            Assert.False((bool)js.ExecuteScript("return resumeProbe.stopped;"));
            Browser.Exists(By.Id("navigate-to-auto-pause")).Click();
            Browser.NotEqual("", () => Browser.Exists(By.Id("circuit-id")).Text);
            Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
            Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        }
        finally
        {
            js.ExecuteScript("resumeProbe.release();");
        }

        Browser.True(() => (bool)js.ExecuteScript("""
            return resumeProbe.disconnects.some(request => request.id === resumeProbe.circuitId && request.status === 200);
            """));
        Browser.True(() => (bool)js.ExecuteScript("return resumeProbe.stopped;"));
        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("2", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
    }

    [Fact]
    public void CircuitReplacement_DoesNotWaitForLongPollingDelete()
    {
        Navigate("/subdir/persistent-state/server-pause?suppress-autostart");
        var htmlElement = Browser.Exists(By.TagName("html"));
        var js = (IJavaScriptExecutor)Browser;
        js.ExecuteScript("""
            const gate = Promise.withResolvers();
            window.transportProbe = { connections: 0, entered: false, closed: false, stopped: false, release: gate.resolve };
            const originalFetch = window.fetch;
            window.fetch = async (...args) => {
                if (!transportProbe.entered && args[1]?.method === 'DELETE' && String(args[0]).includes('/_blazor')) {
                    transportProbe.entered = true;
                    await gate.promise;
                }
                return originalFetch(...args);
            };
            Blazor.start({
                ssr: { circuitInactivityTimeoutMs: 5000 },
                circuit: {
                    configureSignalR: builder => {
                        // HttpTransportType.LongPolling is 4.
                        builder.withUrl('_blazor', { transport: 4 });
                        const build = builder.build.bind(builder);
                        builder.build = () => {
                            const connection = build();
                            if (++transportProbe.connections === 1) {
                                const stop = connection.stop.bind(connection);
                                connection.stop = async () => {
                                    await stop();
                                    transportProbe.stopped = true;
                                };
                                connection.onclose(() => transportProbe.closed = true);
                            }
                            return connection;
                        };
                    }
                }
            });
            """);
        Browser.NotEqual("", () => Browser.Exists(By.Id("circuit-id")).Text);
        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        Browser.GetBrowserLogs(LogLevel.Severe);

        Browser.Exists(By.Id("navigate-to-static-auto-pause")).Click();
        Browser.Equal("static", () => Browser.Exists(By.Id("execution-mode")).Text);
        Browser.True(() => (bool)js.ExecuteScript("return transportProbe.entered;"));
        try
        {
            Browser.Exists(By.Id("navigate-to-auto-pause")).Click();
            Browser.NotEqual("", () => Browser.Exists(By.Id("circuit-id")).Text);
            Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
            Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
            Assert.False((bool)js.ExecuteScript("return transportProbe.closed || transportProbe.stopped;"));
        }
        finally
        {
            js.ExecuteScript("transportProbe.release();");
        }

        Browser.True(() => (bool)js.ExecuteScript("return transportProbe.stopped && transportProbe.closed;"));
        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("2", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        Browser.False(() => htmlElement.IsStale());
        Assert.Empty(Browser.GetBrowserLogs(LogLevel.Severe));
    }

    private void WithHiddenTab(Action<IJavaScriptExecutor> action)
    {
        var originalWindow = Browser.CurrentWindowHandle;
        var existingWindows = Browser.WindowHandles;
        // WebDriver cannot evaluate an unselected tab, so let the cover tab observe its opener.
        ((IJavaScriptExecutor)Browser).ExecuteScript("""
            const button = document.createElement('button');
            button.id = 'hide-auto-pause-tab';
            button.textContent = 'Hide tab';
            button.addEventListener('click', () => {
                button.remove();
                window.open('about:blank', '_blank').testWindow = window;
            });
            document.body.appendChild(button);
            """);
        Browser.Exists(By.Id("hide-auto-pause-tab")).Click();
        var coverWindow = Browser.WindowHandles.Except(existingWindows).Single();
        Browser.SwitchTo().Window(coverWindow);
        try
        {
            var js = (IJavaScriptExecutor)Browser;
            Browser.True(() => (string)js.ExecuteScript("return window.testWindow.document.visibilityState;") == "hidden",
                TimeSpan.FromSeconds(30));
            action(js);
        }
        finally
        {
            Browser.Close();
            Browser.SwitchTo().Window(originalWindow);
        }
    }

}
