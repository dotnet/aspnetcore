// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// The end of a test: whether it failed, and the artifacts that it keeps, to which a test suite adds what it recorded
/// during the test, such as a log (see <see cref="UITest.OnTestCompletedAsync(TestCompletion)"/>).
/// </summary>
/// <remarks>
/// A test keeps artifacts when it failed, or when it passed with warnings (see
/// <see cref="UITest.ReportWarning(string, string?)"/>). Otherwise the members that add to them have no effect. The test
/// writes its <c>failure.json</c> and <c>timeline.txt</c> afterwards, so they include what the suite adds.
/// </remarks>
public sealed class TestCompletion
{
    private readonly UITest _test;

    internal TestCompletion(UITest test, bool failed, bool keepsArtifacts)
    {
        _test = test;
        Failed = failed;
        KeepsArtifacts = keepsArtifacts;
    }

    /// <summary>
    /// Gets whether the test failed, in its method or in its cleanup.
    /// </summary>
    public bool Failed { get; }

    /// <summary>
    /// Gets whether the test keeps its artifacts: whether it failed, or passed with warnings.
    /// </summary>
    public bool KeepsArtifacts { get; }

    /// <summary>
    /// Gets the details that <c>failure.json</c> lists, by name, such as the configuration that the test ran in, or how
    /// to run it again.
    /// </summary>
    public IDictionary<string, string> Details { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Writes a file to the test's artifact directory, which the test's result and its <c>failure.json</c> list. Has no
    /// effect when the test doesn't keep its artifacts.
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

        if (!KeepsArtifacts)
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, content, cancellationToken).ConfigureAwait(false);
        _test.AddArtifact(path, kind);
    }

    /// <summary>
    /// Adds an event to the test's timeline (<c>timeline.txt</c>), such as an entry of a log that the suite recorded. Has
    /// no effect when the test doesn't keep its artifacts.
    /// </summary>
    /// <param name="source">Where the event comes from, such as <c>console-1</c>.</param>
    /// <param name="text">What happened. The timeline shows its first line.</param>
    /// <param name="time">When it happened.</param>
    public void AddTimelineEvent(string source, string text, DateTimeOffset time)
    {
        ArgumentException.ThrowIfNullOrEmpty(source);
        ArgumentNullException.ThrowIfNull(text);
        if (KeepsArtifacts)
        {
            _test.AddTimelineEvent(source, text, time);
        }
    }
}