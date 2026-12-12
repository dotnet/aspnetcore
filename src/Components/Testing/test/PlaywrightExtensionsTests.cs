// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.Testing.Tests;

public class PlaywrightExtensionsTests
{
    [Fact]
    public void WithArtifacts_WithoutEnvVar_DoesNotSetRecordVideoDir()
    {
        // Arrange
        var options = new BrowserNewContextOptions();

        // Act — PLAYWRIGHT_RECORD_VIDEO is not set in test env
        var result = options.WithArtifacts("/some/dir");

        // Assert
        Assert.Same(options, result);
        Assert.Null(options.RecordVideoDir);
    }

    [Fact]
    public void WithArtifacts_NullDir_DoesNotSetRecordVideoDir()
    {
        // Arrange
        var options = new BrowserNewContextOptions();

        // Act
        var result = options.WithArtifacts(null);

        // Assert
        Assert.Same(options, result);
        Assert.Null(options.RecordVideoDir);
    }
}
