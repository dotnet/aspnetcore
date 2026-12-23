// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

// Retains and publishes the artifacts of the current test, such as its traces and the output of its servers.
internal interface ITestArtifactManager
{
    // Whether to keep the artifacts of the current test. Evaluated once the test's outcome is final.
    bool ShouldSaveArtifacts();

    // Allocates a directory for a group of artifacts of the current test. The directory isn't created.
    string CreateArtifactDirectory(string category);

    // Attaches the retained artifact files to the test's result.
    void AddArtifacts(IReadOnlyList<string> paths);
}

// The artifacts of a test that a test framework binding runs: kept when the test method or its cleanup failed, under
// the test's directory (see TestArtifactDirectory), and attached to the test's result.
internal sealed class TestArtifacts(UITest test) : ITestArtifactManager
{
    public bool ShouldSaveArtifacts()
        => test.CleanupFailed || test.Binding.Outcome is not (TestOutcome.Passed or TestOutcome.Skipped);

    public string CreateArtifactDirectory(string category)
        => Path.Combine(TestArtifactDirectory.GetPath(test.Binding.TestMethod.Name), category, Guid.NewGuid().ToString("N"));

    public void AddArtifacts(IReadOnlyList<string> paths)
    {
        foreach (var path in paths)
        {
            test.Binding.AddResultFile(path);
        }
    }
}
