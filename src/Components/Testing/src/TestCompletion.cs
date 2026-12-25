// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// The end of a test: whether it failed, and the artifacts of a failed test, to which a test suite adds what it recorded
/// during the test, such as a log (see <see cref="UITest.OnTestCompletedAsync(TestCompletion)"/>).
/// </summary>
/// <remarks>
/// Only a failed test keeps artifacts, so the members that add to them have no effect when the test passed. The test
/// writes its <c>failure.json</c> and <c>timeline.txt</c> afterwards, so they include what the suite adds.
/// </remarks>
public sealed class TestCompletion
{
    private readonly UITest _test;

    internal TestCompletion(UITest test, bool failed)
    {
        _test = test;
        Failed = failed;
    }

    /// <summary>
    /// Gets whether the test failed, in its method or in its cleanup, so that it keeps its artifacts.
    /// </summary>
    public bool Failed { get; }

    /// <summary>
    /// Gets the details that <c>failure.json</c> lists, by name, such as the configuration that the test ran in, or how
    /// to run it again.
    /// </summary>
    public IDictionary<string, string> Details { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Writes a file to the test's artifact directory, which the test's result and its <c>failure.json</c> list. Has no
    /// effect when the test passed.
    /// </summary>
    /// <param name="name">The path of the file in the test's artifact directory, such as <c>console-1.txt</c>.</param>
    /// <param name="content">The text of the file.</param>
    /// <param name="kind">What the file contains, such as <c>server-log</c>, for the readers of <c>failure.json</c>.</param>
    /// <param name="cancellationToken">Stops writing the file.</param>
    /// <returns>A task that completes when the file is written.</returns>
    public async Task WriteFileAsync(string name, string content, string? kind = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(content);

        var directory = Path.GetFullPath(_test.ArtifactDirectory);
        var path = Path.GetFullPath(Path.Combine(directory, name));
        var relativePath = Path.GetRelativePath(directory, path);
        if (Path.IsPathRooted(relativePath) || relativePath == "." || relativePath.StartsWith("..", StringComparison.Ordinal))
        {
            throw new ArgumentException($"'{name}' isn't a file in the test's artifact directory.", nameof(name));
        }

        if (!Failed)
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, content, cancellationToken).ConfigureAwait(false);
        _test.AddArtifact(path, kind);
    }

    /// <summary>
    /// Adds an event to the test's timeline (<c>timeline.txt</c>), such as an entry of a log that the suite recorded. Has
    /// no effect when the test passed.
    /// </summary>
    /// <param name="source">Where the event comes from, such as <c>console-1</c>.</param>
    /// <param name="text">What happened. The timeline shows its first line.</param>
    /// <param name="time">When it happened.</param>
    public void AddTimelineEvent(string source, string text, DateTimeOffset time)
    {
        ArgumentException.ThrowIfNullOrEmpty(source);
        ArgumentNullException.ThrowIfNull(text);
        if (Failed)
        {
            _test.AddTimelineEvent(source, text, time);
        }
    }
}
