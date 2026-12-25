// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Manages the lifecycle of a Playwright trace (and optionally video) for a single
/// browser context. On disposal the session asks the supplied
/// <see cref="ITestArtifactManager"/> whether to keep the artifacts, then either saves and
/// publishes them or discards them.
/// </summary>
/// <remarks>
/// <para>
/// This type is intentionally decoupled from any test framework: it does not read a
/// test outcome or attach files itself. The save decision and the handling of saved
/// artifacts are provided by <see cref="ITestArtifactManager"/>, which the test implements from its test framework
/// binding (<see cref="ITestFrameworkBinding"/>), so the library doesn't depend on a test framework's outcome and
/// attachment APIs.
/// </para>
/// <para>
/// <see cref="ITestArtifactManager.ShouldSaveArtifacts"/> is evaluated at disposal time,
/// after the test framework has finalized the test outcome.
/// </para>
/// </remarks>
internal sealed class TracingSession : IAsyncDisposable
{
    internal const string TraceModeVariable = "PLAYWRIGHT_TRACE";
    internal const string TraceSnapshotsVariable = "PLAYWRIGHT_TRACE_SNAPSHOTS";
    internal const string TraceFileName = "trace.zip";

    private readonly IBrowserContext _context;
    private readonly string _artifactDir;
    private readonly bool _recordVideo;
    private readonly ITestArtifactManager _artifactManager;
    private readonly TraceMode _traceMode;

    TracingSession(
        IBrowserContext context,
        string artifactDir,
        bool recordVideo,
        ITestArtifactManager artifactManager,
        TraceMode traceMode,
        DateTimeOffset startedAfter,
        DateTimeOffset startedBefore)
    {
        _context = context;
        _artifactDir = artifactDir;
        _recordVideo = recordVideo;
        _artifactManager = artifactManager;
        _traceMode = traceMode;
        StartedAfter = startedAfter;
        StartedBefore = startedBefore;
    }

    // When the trace started, on the test's clock: Playwright's clock, which the trace's times are on, can differ by the
    // resolution of the system's clock (about 16 ms on Windows).
    internal DateTimeOffset StartedAfter { get; }

    internal DateTimeOffset StartedBefore { get; }

    // Reads the run's trace mode from PLAYWRIGHT_TRACE, whose values are those of Playwright Test's trace option.
    internal static TraceMode GetTraceMode() => ParseTraceMode(Environment.GetEnvironmentVariable(TraceModeVariable));

    internal static TraceMode ParseTraceMode(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        null or "" or "retain-on-failure" => TraceMode.RetainOnFailure,
        "on" => TraceMode.On,
        "off" => TraceMode.Off,
        _ => throw new InvalidOperationException(
            $"The {TraceModeVariable} environment variable is '{value}'. It must be 'retain-on-failure' (the default), 'on' or 'off'."),
    };

    // Reads whether traces record DOM snapshots from PLAYWRIGHT_TRACE_SNAPSHOTS, like Playwright Test's trace.snapshots
    // option. Snapshots also record the body of every response the page loads, which costs time for a WebAssembly app's
    // framework files, so CI can turn them off.
    internal static bool GetTraceSnapshots() => ParseTraceSnapshots(Environment.GetEnvironmentVariable(TraceSnapshotsVariable));

    internal static bool ParseTraceSnapshots(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        null or "" or "on" => true,
        "off" => false,
        _ => throw new InvalidOperationException(
            $"The {TraceSnapshotsVariable} environment variable is '{value}'. It must be 'on' (the default) or 'off'."),
    };

    /// <summary>
    /// Starts tracing on the given browser context with screenshots and sources, and with DOM snapshots unless
    /// <paramref name="snapshots"/> is <see langword="false"/>.
    /// </summary>
    /// <param name="context">The browser context to trace.</param>
    /// <param name="artifactDir">The directory to store trace artifacts in.</param>
    /// <param name="recordVideo">Whether video recording is enabled.</param>
    /// <param name="artifactManager">Determines whether artifacts are retained and publishes retained files.</param>
    /// <param name="traceMode">Whether to trace the context, and when to keep the trace.</param>
    /// <param name="snapshots">Whether the trace records DOM snapshots and the network.</param>
    /// <returns>A <see cref="TracingSession"/> managing the trace lifecycle.</returns>
    internal static async Task<TracingSession> StartAsync(
        IBrowserContext context,
        string artifactDir,
        bool recordVideo,
        ITestArtifactManager artifactManager,
        TraceMode traceMode,
        bool snapshots = true)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(artifactDir);
        ArgumentNullException.ThrowIfNull(artifactManager);

        Directory.CreateDirectory(artifactDir);

        var startedAfter = DateTimeOffset.UtcNow;
        if (traceMode is not TraceMode.Off)
        {
            await context.Tracing.StartAsync(new()
            {
                Screenshots = true,
                Snapshots = snapshots,
                Sources = true
            }).ConfigureAwait(false);
        }

        return new TracingSession(context, artifactDir, recordVideo, artifactManager, traceMode, startedAfter, DateTimeOffset.UtcNow);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        var shouldSave = _artifactManager.ShouldSaveArtifacts();
        var savedFiles = new List<string>();

        // 1. Stop tracing — save to file or discard
        if (_traceMode is not TraceMode.Off)
        {
            var tracePath = Path.Combine(_artifactDir, TraceFileName);
            if (_traceMode is TraceMode.On || shouldSave)
            {
                await _context.Tracing.StopAsync(new() { Path = tracePath }).ConfigureAwait(false);
                savedFiles.Add(tracePath);
            }
            else
            {
                await _context.Tracing.StopAsync().ConfigureAwait(false); // discard
            }
        }

        // 2. Handle video: close context to flush video files, then keep or delete
        if (_recordVideo)
        {
            var pages = _context.Pages.ToList();
            await _context.CloseAsync().ConfigureAwait(false); // flushes video to disk

            foreach (var page in pages)
            {
                if (page.Video is null)
                {
                    continue;
                }

                if (shouldSave)
                {
                    try
                    {
                        var videoPath = await page.Video.PathAsync().ConfigureAwait(false);
                        if (!string.IsNullOrEmpty(videoPath))
                        {
                            savedFiles.Add(videoPath);
                        }
                    }
                    catch
                    {
                        // video file may not be available
                    }
                }
                else
                {
                    try { await page.Video.DeleteAsync().ConfigureAwait(false); }
                    catch { /* video file may not exist */ }
                }
            }
        }

        // 3. Report saved artifacts to the caller (attach + log happen in the adapter),
        //    or best-effort remove an empty directory.
        if (savedFiles.Count > 0)
        {
            _artifactManager.AddArtifacts(savedFiles);
        }
        else if (Directory.Exists(_artifactDir))
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(_artifactDir).Any())
                {
                    Directory.Delete(_artifactDir);
                }
            }
            catch { /* best effort cleanup */ }
        }
    }
}

// When the tests trace their browser contexts, and which traces they keep. The values of PLAYWRIGHT_TRACE match
// Playwright Test's trace option.
internal enum TraceMode
{
    // Traces every context and keeps the traces of the tests that fail.
    RetainOnFailure,

    // Traces every context and keeps every trace.
    On,

    // Doesn't trace.
    Off,
}