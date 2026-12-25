// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Testing.Tests;

public class ServerStartOptionsTests
{
    [Fact]
    public void DefaultTimeout_Is60Seconds()
    {
        // Arrange & Act
        var options = new ServerStartOptions();

        // Assert
        Assert.Equal(60_000, options.ReadinessTimeoutMs);
    }

    [Fact]
    public void ConfigureServices_Generic_CapturesTypeAndMethod()
    {
        // Arrange
        var options = new ServerStartOptions();

        // Act
        options.ConfigureServices<ServerStartOptionsTests>("MyMethod");

        // Assert
        Assert.Equal(new(typeof(ServerStartOptionsTests).AssemblyQualifiedName!, "MyMethod"), Assert.Single(options.ServiceOverrides));
    }

    [Fact]
    public void ConfigureServices_NonGeneric_CapturesTypeAndMethod()
    {
        // Arrange
        var options = new ServerStartOptions();
        var type = typeof(string);

        // Act
        options.ConfigureServices(type, "Configure");

        // Assert
        Assert.Equal(new(type.AssemblyQualifiedName!, "Configure"), Assert.Single(options.ServiceOverrides));
    }

    [Fact]
    public void ConfigureServices_CalledTwice_AddsBothInOrder()
    {
        var options = new ServerStartOptions();

        options.ConfigureServices<string>("First");
        options.ConfigureServices<int>("Second");
        options.ConfigureServices<string>("First");

        Assert.Equal(
            [new(typeof(string).AssemblyQualifiedName!, "First"), new(typeof(int).AssemblyQualifiedName!, "Second")],
            options.ServiceOverrides);
    }

    [Fact]
    public void EnvironmentVariables_IsEmptyByDefault()
    {
        // Arrange & Act
        var options = new ServerStartOptions();

        // Assert
        Assert.Empty(options.EnvironmentVariables);
    }

    [Fact]
    public void EnvironmentVariables_CanAddMultiple()
    {
        // Arrange
        var options = new ServerStartOptions();

        // Act
        options.EnvironmentVariables["KEY1"] = "value1";
        options.EnvironmentVariables["KEY2"] = "value2";

        // Assert
        Assert.Equal(2, options.EnvironmentVariables.Count);
        Assert.Equal("value1", options.EnvironmentVariables["KEY1"]);
        Assert.Equal("value2", options.EnvironmentVariables["KEY2"]);
    }

    [Fact]
    public void ServiceOverrides_AreEmptyByDefault()
    {
        // Arrange & Act
        var options = new ServerStartOptions();

        // Assert
        Assert.Empty(options.ServiceOverrides);
    }

    [Fact]
    public void ReadinessTimeoutMs_CanBeCustomized()
    {
        // Arrange
        var options = new ServerStartOptions();

        // Act
        options.ReadinessTimeoutMs = 120_000;

        // Assert
        Assert.Equal(120_000, options.ReadinessTimeoutMs);
    }

    [Fact]
    public void Override_ReplacesValuesWithTheSameKeyAndAddsTheServiceOverridesAfterTheTargets()
    {
        var source = new ServerStartOptions { Dedicated = true, ReadinessTimeoutMs = 120_000 };
        source.EnvironmentVariables["KEY"] = "source";
        source.Configuration["Section:Key"] = "source";
        source.ConfigureServices<string>("Second");
        var target = new ServerStartOptions();
        target.EnvironmentVariables["KEY"] = "target";
        target.EnvironmentVariables["OTHER"] = "target";
        target.ConfigureServices<int>("First");

        target.Override(source);

        Assert.Equal(new Dictionary<string, string> { ["KEY"] = "source", ["OTHER"] = "target" }, target.EnvironmentVariables);
        Assert.Equal("source", target.Configuration["section:key"]);
        Assert.True(target.Dedicated);
        Assert.Equal(120_000, target.ReadinessTimeoutMs);
        Assert.Equal(
            [new(typeof(int).AssemblyQualifiedName!, "First"), new(typeof(string).AssemblyQualifiedName!, "Second")],
            target.ServiceOverrides);
        Assert.Single(source.ServiceOverrides);
    }
}
