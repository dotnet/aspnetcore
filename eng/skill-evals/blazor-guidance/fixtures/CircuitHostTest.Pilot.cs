// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace Microsoft.AspNetCore.Components.Server.Circuits;

public partial class CircuitHostTest
{
    [Fact]
    public async Task Pilot_ActivationLogsOriginalException()
    {
        var sink = new TestSink();
        using var loggerFactory = new TestLoggerFactory(sink, enabled: true);
        var host = TestCircuitHost.Create(loggerFactory: loggerFactory);
        await host.InitializeAsync(CreateStore(), default, CancellationToken.None);
        var failure = CapturePilotFailure(host);

        await AddComponentAsync<PilotComponentWithMissingService>(host, 1);

        var args = Assert.Single(failure);
        Assert.False(args.IsTerminating);
        var exception = Assert.IsType<InvalidOperationException>(args.ExceptionObject);
        Assert.Contains($"There is no registered service of type '{typeof(PilotMissingService).FullName}'.", exception.Message);
        var error = Assert.Single(sink.Writes, item => item.LogLevel == LogLevel.Error);
        Assert.Same(exception, error.Exception);
    }

    [Fact]
    public async Task Pilot_CircuitHandlerLogsOnlyOneError()
    {
        var sink = new TestSink();
        using var loggerFactory = new TestLoggerFactory(sink, enabled: true);
        var expected = new InvalidOperationException("circuit handler test failure");
        var handler = new Mock<CircuitHandler>(MockBehavior.Strict);
        SetupMockInboundActivityHandler(handler);
        handler.Setup(item => item.OnCircuitOpenedAsync(It.IsAny<Circuit>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(expected);
        var host = TestCircuitHost.Create(
            handlers: [handler.Object],
            descriptors: [new ComponentDescriptor()],
            loggerFactory: loggerFactory);
        var failure = CapturePilotFailure(host);

        await host.InitializeAsync(CreateStore(), default, CancellationToken.None);

        Assert.False(Assert.Single(failure).IsTerminating);
        var error = Assert.Single(sink.Writes, item => item.LogLevel == LogLevel.Error);
        Assert.Equal("CircuitHandlerFailed", error.EventId.Name);
        Assert.Same(expected, error.Exception);
    }

    [Fact]
    public async Task Pilot_InitialRootLimitRejectsWithoutError()
    {
        var sink = new TestSink();
        using var loggerFactory = new TestLoggerFactory(sink, enabled: true);
        var options = new CircuitOptions();
        options.RootComponents.MaxJSRootComponents = 1;
        var host = TestCircuitHost.Create(loggerFactory: loggerFactory, options: options);
        await host.InitializeAsync(CreateStore(), default, CancellationToken.None);
        var failure = CapturePilotFailure(host);
        var type = typeof(PilotSimpleComponent);
        var operations = new RootComponentOperation[]
        {
            new()
            {
                Type = RootComponentOperationType.Add,
                SsrComponentId = 1,
                Marker = CreateMarker(type, "first"),
                Descriptor = new(type, WebRootComponentParameters.Empty),
            },
            new()
            {
                Type = RootComponentOperationType.Add,
                SsrComponentId = 2,
                Marker = CreateMarker(type, "second"),
                Descriptor = new(type, WebRootComponentParameters.Empty),
            },
        };

        await host.UpdateRootComponents(new() { BatchId = 1, Operations = operations }, null, false, CancellationToken.None);

        var args = Assert.Single(failure);
        Assert.False(args.IsTerminating);
        var exception = Assert.IsType<InvalidOperationException>(args.ExceptionObject);
        Assert.Equal("Exceeded the maximum number of allowed server interactive root components.", exception.Message);
        Assert.Single(host.Renderer.GetOrCreateWebRootComponentManager().GetRootComponents());
        Assert.DoesNotContain(sink.Writes, item => item.LogLevel >= LogLevel.Error);
    }

    private static List<UnhandledExceptionEventArgs> CapturePilotFailure(CircuitHost host)
    {
        var failures = new List<UnhandledExceptionEventArgs>();
        host.UnhandledException += (_, args) => failures.Add(args);
        return failures;
    }

    private sealed class PilotSimpleComponent : ComponentBase;

    private sealed class PilotComponentWithMissingService : ComponentBase
    {
        [Inject]
        public PilotMissingService Service { get; set; } = default!;
    }

    private sealed class PilotMissingService;
}
