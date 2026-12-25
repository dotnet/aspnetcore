// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

// Retains and publishes the artifacts of the current test, such as its traces and the output of its apps.
internal interface ITestArtifactManager
{
    // Whether to keep the artifacts of the current test. Evaluated once the test's outcome is final.
    bool ShouldSaveArtifacts();

    // The directory of the current test's artifacts. It isn't created.
    string TestDirectory { get; }

    // Allocates a subdirectory of TestDirectory for a group of artifacts, numbered by name in the order of the calls:
    // context-1, context-2, and so on. The directory isn't created.
    string CreateArtifactDirectory(string name);

    // Attaches the retained artifact files to the test's result.
    void AddArtifacts(IReadOnlyList<string> paths);
}

// The artifacts of a test that a test framework binding runs: kept when the test method or its cleanup failed, in a
// directory of the test case (see GetTestDirectoryName) under the artifact root (see TestArtifactDirectory), and
// attached to the test's result.
internal sealed class TestArtifacts(UITest test) : ITestArtifactManager
{
    private readonly object _lock = new();
    private readonly Dictionary<string, int> _directoryCounts = new(StringComparer.Ordinal);
    private readonly List<string> _artifacts = new();
    private readonly Dictionary<string, string> _kinds = new(StringComparer.Ordinal);
    private string? _testDirectory;

    public string TestDirectory => _testDirectory ??= TestArtifactDirectory.GetPath(GetTestDirectoryName(
        test.GetType(), test.Binding.TestMethod, test.Binding.TestDisplayName, test.Binding.TestArguments, test.Binding.TestAttempt));

    public bool ShouldSaveArtifacts()
        => test.CleanupFailed || test.Binding.Outcome is not (TestOutcome.Passed or TestOutcome.Skipped);

    public string CreateArtifactDirectory(string name)
    {
        int number;
        lock (_lock)
        {
            _directoryCounts.TryGetValue(name, out number);
            _directoryCounts[name] = ++number;
        }

        return Path.Combine(TestDirectory, string.Create(CultureInfo.InvariantCulture, $"{name}-{number}"));
    }

    public void AddArtifacts(IReadOnlyList<string> paths)
    {
        lock (_lock)
        {
            _artifacts.AddRange(paths);
        }

        foreach (var path in paths)
        {
            test.Binding.AddResultFile(path);
        }
    }

    // Adds a file of the test, with what it contains for the readers of failure.json, if the test says.
    public void AddArtifact(string path, string? kind)
    {
        if (kind is not null)
        {
            lock (_lock)
            {
                _kinds[path] = kind;
            }
        }

        AddArtifacts([path]);
    }

    // The files that the test has kept so far.
    public IReadOnlyList<string> GetArtifacts()
    {
        lock (_lock)
        {
            return _artifacts.ToArray();
        }
    }

    // The kinds that the test gave its files, by path.
    public IReadOnlyDictionary<string, string> GetArtifactKinds()
    {
        lock (_lock)
        {
            return new Dictionary<string, string>(_kinds, StringComparer.Ordinal);
        }
    }

    // Removes what an earlier run of the same test case left in the directory of this attempt, so that it only contains
    // this run's artifacts. The first attempt also removes the directories of the earlier run's retries; the test
    // framework's retries in this run keep the artifacts of each attempt, in directories of their own.
    public void RemoveEarlierArtifacts()
    {
        if (Directory.Exists(TestDirectory))
        {
            TryDelete(TestDirectory);
        }

        if (test.Binding.TestAttempt <= 1 && Path.GetDirectoryName(TestDirectory) is { } root && Directory.Exists(root))
        {
            var retryPrefix = Path.GetFileName(TestDirectory) + ".attempt-";
            foreach (var retry in Directory.EnumerateDirectories(root, retryPrefix + "*"))
            {
                if (int.TryParse(Path.GetFileName(retry).AsSpan(retryPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out _))
                {
                    TryDelete(retry);
                }
            }
        }
    }

    // Removes the test's directory if it doesn't contain any artifact, such as after a test that passed.
    public void RemoveIfEmpty()
    {
        if (Directory.Exists(TestDirectory) && !Directory.EnumerateFiles(TestDirectory, "*", SearchOption.AllDirectories).Any())
        {
            TryDelete(TestDirectory);
        }
    }

    // The directory of a test case: the test class's full name, without the test assembly's name when it starts with it,
    // and the method's name. A data row adds a hash of its arguments, and a retry the number of its attempt.
    internal static string GetTestDirectoryName(Type testClass, MethodInfo method, string displayName, IReadOnlyList<object?> arguments, int attempt)
    {
        var className = testClass.IsGenericType ? testClass.Name : testClass.FullName ?? testClass.Name;
        if (testClass.Assembly.GetName().Name is { } assemblyName && className.StartsWith(assemblyName + ".", StringComparison.Ordinal))
        {
            className = className[(assemblyName.Length + 1)..];
        }

        var name = $"{className}.{method.Name}";
        if (arguments.Count > 0)
        {
            var row = displayName + "\n" + string.Join("\n", arguments.Select(FormatArgument));
            name += "-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(row)))[..8];
        }

        return attempt > 1 ? string.Create(CultureInfo.InvariantCulture, $"{name}.attempt-{attempt}") : name;
    }

    internal static string FormatArgument(object? argument) => argument switch
    {
        null => "null",
        string text => text,
        IEnumerable items => "[" + string.Join(", ", items.Cast<object?>().Select(FormatArgument)) + "]",
        _ => Convert.ToString(argument, CultureInfo.InvariantCulture) ?? string.Empty,
    };

    private static void TryDelete(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // A file is open, for example in the trace viewer. The test overwrites what it saves again.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
