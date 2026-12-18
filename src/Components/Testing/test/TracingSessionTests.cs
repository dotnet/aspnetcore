// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Playwright;
using Moq;

namespace Microsoft.AspNetCore.Components.Testing.Tests;

public class TracingSessionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "TracingSessionTests", Guid.NewGuid().ToString("N"));
    private readonly Mock<ITracing> _tracing = new();
    private readonly Mock<IBrowserContext> _context = new();
    private readonly FakeArtifactManager _artifactManager = new();

    public TracingSessionTests()
    {
        _context.SetupGet(context => context.Tracing).Returns(_tracing.Object);
        _tracing.Setup(tracing => tracing.StartAsync(It.IsAny<TracingStartOptions>())).Returns(Task.CompletedTask);
        _tracing.Setup(tracing => tracing.StopAsync(It.IsAny<TracingStopOptions>())).Returns(Task.CompletedTask);
    }

    [Theory]
    [InlineData(null, nameof(TraceMode.RetainOnFailure))]
    [InlineData("", nameof(TraceMode.RetainOnFailure))]
    [InlineData("retain-on-failure", nameof(TraceMode.RetainOnFailure))]
    [InlineData("on", nameof(TraceMode.On))]
    [InlineData(" ON ", nameof(TraceMode.On))]
    [InlineData("off", nameof(TraceMode.Off))]
    public void ParseTraceMode_AcceptsPlaywrightTestValues(string value, string expected)
    {
        Assert.Equal(expected, TracingSession.ParseTraceMode(value).ToString());
    }

    [Fact]
    public void ParseTraceMode_RejectsOtherValues()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => TracingSession.ParseTraceMode("retain-on-first-failure"));

        Assert.Contains("PLAYWRIGHT_TRACE", exception.Message);
        Assert.Contains("'retain-on-first-failure'", exception.Message);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("on", true)]
    [InlineData(" OFF ", false)]
    public void ParseTraceSnapshots_AcceptsOnAndOff(string value, bool expected)
    {
        Assert.Equal(expected, TracingSession.ParseTraceSnapshots(value));
    }

    [Fact]
    public void ParseTraceSnapshots_RejectsOtherValues()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => TracingSession.ParseTraceSnapshots("false"));

        Assert.Contains("PLAYWRIGHT_TRACE_SNAPSHOTS", exception.Message);
        Assert.Contains("'false'", exception.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TracesWithScreenshotsAndSources_AndSnapshotsWhenEnabled(bool snapshots)
    {
        await using (await TracingSession.StartAsync(_context.Object, _directory, recordVideo: false, _artifactManager, TraceMode.RetainOnFailure, snapshots))
        {
        }

        _tracing.Verify(tracing => tracing.StartAsync(It.Is<TracingStartOptions>(options =>
            options.Screenshots == true && options.Sources == true && options.Snapshots == snapshots)), Times.Once());
    }

    [Theory]
    [InlineData("retain-on-failure", false, false)]
    [InlineData("retain-on-failure", true, true)]
    [InlineData("on", false, true)]
    [InlineData("on", true, true)]
    public async Task KeepsTheTraceAccordingToTheModeAndOutcome(string traceSetting, bool testFailed, bool expectKept)
    {
        var mode = TracingSession.ParseTraceMode(traceSetting);
        _artifactManager.ShouldSave = testFailed;

        await using (await TracingSession.StartAsync(_context.Object, _directory, recordVideo: false, _artifactManager, mode))
        {
            _tracing.Verify(tracing => tracing.StartAsync(It.IsAny<TracingStartOptions>()), Times.Once());
        }

        var tracePath = Path.Combine(_directory, "trace.zip");
        if (expectKept)
        {
            _tracing.Verify(tracing => tracing.StopAsync(It.Is<TracingStopOptions>(options => options != null && options.Path == tracePath)), Times.Once());
            Assert.Equal([tracePath], Assert.Single(_artifactManager.Added));
        }
        else
        {
            _tracing.Verify(tracing => tracing.StopAsync(It.Is<TracingStopOptions>(options => options == null || options.Path == null)), Times.Once());
            Assert.Empty(_artifactManager.Added);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Off_DoesNotTrace(bool testFailed)
    {
        _artifactManager.ShouldSave = testFailed;

        await using (await TracingSession.StartAsync(_context.Object, _directory, recordVideo: false, _artifactManager, TraceMode.Off))
        {
        }

        _tracing.Verify(tracing => tracing.StartAsync(It.IsAny<TracingStartOptions>()), Times.Never());
        _tracing.Verify(tracing => tracing.StopAsync(It.IsAny<TracingStopOptions>()), Times.Never());
        Assert.Empty(_artifactManager.Added);
        Assert.False(Directory.Exists(_directory));
    }

    private sealed class FakeArtifactManager : ITestArtifactManager
    {
        public bool ShouldSave { get; set; }

        public List<IReadOnlyList<string>> Added { get; } = [];

        public bool ShouldSaveArtifacts() => ShouldSave;

        public string TestDirectory => throw new NotSupportedException();

        public string CreateArtifactDirectory(string name) => throw new NotSupportedException();

        public void AddArtifacts(IReadOnlyList<string> paths) => Added.Add(paths);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
